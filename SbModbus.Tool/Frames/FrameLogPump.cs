using System.Collections.Concurrent;
using System.IO;
using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SbModbus.Tool.Configuration;
using ZLogger;
using ZLogger.Formatters;

namespace SbModbus.Tool.Frames;

/// <summary>帧日志落盘：按连接分文件的 ZLogger 工厂（每通道一个文件 logger，工厂缓存，单消费者写入）。</summary>
/// <remarks>
///   写文件由 ZLogger 完成：每个通道一份工厂 + 滚动文件，文件名由 <see cref="FrameHistoryStore" /> 生成
///   <c>{净化通道名}-{连接标识}-{yyyyMMdd}-{index:D3}.log</c>；每行只有消息体：
///   <c>yyyy-MM-dd HH:mm:ss.fff\t通道\tTX|RX\t长度\tHEX</c>（空前缀，文件可被历史读取直接解析）。
///   遵守 <see cref="FrameOptions.LogToFile" />；启动时按保留天数清理旧文件；工厂随宿主释放。
/// </remarks>
public sealed class FrameLogPump : IHostedService, IAsyncDisposable
{
  private readonly FrameBus _bus;

  private readonly FrameOptions _options;

  private readonly FrameChannelNames _channelNames;

  private readonly FrameHistoryStore _historyStore;

  private readonly ILogger<FrameLogPump> _logger;

  private readonly ConcurrentDictionary<string, ChannelWriter> _writers = new(StringComparer.Ordinal);

  private readonly byte[] _payload = new byte[4096];

  private readonly int _rollingSizeKb;

  private FrameSubscription? _subscription;

  private CancellationTokenSource? _cts;

  private Task? _loop;

  /// <summary>释放标记：宿主停机会先调 StopAsync 再调 DisposeAsync，重复释放要无副作用。</summary>
  private int _disposed;

  /// <summary>创建帧日志出口。</summary>
  /// <param name="bus">报文总线。</param>
  /// <param name="options">报文配置。</param>
  /// <param name="channelNames">通道名映射。</param>
  /// <param name="historyStore">历史帧存储（提供目录与文件名规则）。</param>
  /// <param name="logger">日志。</param>
  public FrameLogPump(FrameBus bus, FrameOptions options, FrameChannelNames channelNames,
    FrameHistoryStore historyStore, ILogger<FrameLogPump> logger)
  {
    _bus = bus;
    _options = options;
    _channelNames = channelNames;
    _historyStore = historyStore;
    _logger = logger;
    _rollingSizeKb = Math.Max(8, options.FileMaxMB) * 1024;
  }

  /// <inheritdoc />
  public Task StartAsync(CancellationToken cancellationToken)
  {
    if (!_options.LogToFile)
    {
      _logger.LogInformation("帧日志写盘已关闭（frames.logToFile=false）。");
      return Task.CompletedTask;
    }

    try
    {
      Directory.CreateDirectory(_historyStore.RootDirectory);
      var removed = _historyStore.CleanupOldFiles();
      if (removed > 0)
      {
        _logger.LogInformation("已清理 {Count} 个过期帧日志文件（保留 {Days} 天）。", removed, _historyStore.RetentionDays);
      }
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
      _logger.LogWarning(ex, "帧日志目录初始化失败：{Directory}", _historyStore.RootDirectory);
    }

    var cts = new CancellationTokenSource();
    var subscription = _bus.Subscribe("frames-log", 16384);
    _cts = cts;
    _subscription = subscription;
    _loop = Task.Run(() => RunAsync(subscription.Reader, cts.Token), CancellationToken.None);
    _logger.LogInformation("帧日志写盘已启动：{Directory}", _historyStore.RootDirectory);
    return Task.CompletedTask;
  }

  /// <inheritdoc />
  public async Task StopAsync(CancellationToken cancellationToken)
  {
    // 先摘引用再释放：重复调用不会再去取消已释放的令牌源。
    var cts = Interlocked.Exchange(ref _cts, null);
    var subscription = Interlocked.Exchange(ref _subscription, null);
    var loop = Interlocked.Exchange(ref _loop, null);

    try
    {
      cts?.Cancel();
    }
    catch (ObjectDisposedException)
    {
      // 已释放的令牌源无需再取消。
    }

    subscription?.Dispose();

    if (loop is not null)
    {
      try
      {
        await loop.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
      }
      catch (Exception)
      {
        // 排空超时或已取消：日志工厂随宿主释放，不阻断退出。
      }
    }

    cts?.Dispose();
  }

  /// <inheritdoc />
  public async ValueTask DisposeAsync()
  {
    // 宿主停机会先调 StopAsync 再调 DisposeAsync，这里保证重复释放无副作用。
    if (Interlocked.Exchange(ref _disposed, 1) != 0)
    {
      return;
    }

    await StopAsync(CancellationToken.None).ConfigureAwait(false);

    foreach (var writer in _writers.Values)
    {
      try
      {
        writer.Factory.Dispose();
      }
      catch (Exception)
      {
        // 释放路径忽略异常：不阻断退出。
      }
    }

    _writers.Clear();
  }

  private async Task RunAsync(ChannelReader<FrameRecord> reader, CancellationToken ct)
  {
    var arena = _bus.Arena;

    await foreach (var record in reader.ReadAllAsync(ct).ConfigureAwait(false))
    {
      if (_writers.Count > 4096)
      {
        // 防御：通道数异常增长时不再建新文件，避免句柄泄漏。
        continue;
      }

      if (!arena.TryCopy(record.PayloadEnd, record.Length, _payload))
      {
        continue;
      }

      var prefix = _channelNames.ResolveFilePrefix(record.ChannelKey);
      var writer = _writers.GetOrAdd(prefix, CreateWriter);

      var time = FrameTimestamp.ToLocal(record.TimestampTicks).LocalDateTime;
      var channel = SanitizeField(_channelNames.Resolve(record.ChannelKey));
      var direction = DirectionText(record.Direction);
      var hex = FrameHistoryRow.FormatHex(_payload.AsSpan(0, record.Length));

      writer.Logger.Line($"{time:yyyy-MM-dd HH:mm:ss.fff}\t{channel}\t{direction}\t{record.Length}\t{hex}");
    }
  }

  /// <summary>为通道创建独立日志工厂（首次出现该通道时调用）。</summary>
  private ChannelWriter CreateWriter(string prefix)
  {
    var factory = LoggerFactory.Create(builder =>
    {
      builder.ClearProviders();
      builder.SetMinimumLevel(LogLevel.Information);
      builder.AddZLoggerRollingFile(options =>
      {
        options.FilePathSelector = (offset, index) => Path.Combine(_historyStore.RootDirectory,
          FrameHistoryStore.BuildFileName(prefix, offset.LocalDateTime, index));
        options.RollingSizeKB = _rollingSizeKb;
        options.UsePlainTextFormatter(EmptyPrefixFormatter);
      });
    });

    return new ChannelWriter(factory, factory.CreateLogger("Frames"));
  }

  /// <summary>空前缀：文件行只保留消息体，便于历史读取按 TAB 解析。</summary>
  private static readonly Action<PlainTextZLoggerFormatter> EmptyPrefixFormatter = formatter =>
    formatter.SetPrefixFormatter($"", (in _, in _) => { });

  private static string DirectionText(FrameDirection direction) => direction switch
  {
    FrameDirection.Tx => "TX",
    FrameDirection.Rx => "RX",
    _ => "INFO"
  };

  /// <summary>去掉字段内的制表符与换行，保证一行一帧可解析。</summary>
  private static string SanitizeField(string value) =>
    value.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

  /// <summary>通道写句柄：工厂 + 该通道的文件 logger。</summary>
  private sealed record ChannelWriter(ILoggerFactory Factory, ILogger Logger);
}
