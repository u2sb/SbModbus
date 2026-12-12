using System.Threading.Channels;

using Microsoft.Extensions.Logging;

using SbModbus.Tool.Frames;

namespace SbModbus.Tool.Bridges;

/// <summary>一条桥接的运行期：两个端点的双向队列转发与桥接帧发布。</summary>
public sealed class BridgeRuntime : IAsyncDisposable
{
  private const int QueueCapacity = 1024;

  private readonly BridgeProfile _profile;

  private readonly IBridgeEndpoint _endpointA;

  private readonly IBridgeEndpoint _endpointB;

  private readonly FrameBus _frames;

  private readonly ushort _frameKey;

  private readonly ILogger _logger;

  private readonly Channel<byte[]> _toB = CreateQueue();

  private readonly Channel<byte[]> _toA = CreateQueue();

  private readonly CancellationTokenSource _cts = new();

  private Task? _pumpToB;

  private Task? _pumpToA;

  private volatile BridgeState _state = BridgeState.Stopped;

  private string? _message;

  private long _bytesAToB;

  private long _bytesBToA;

  private long _dropped;

  private int _cleaned;

  private int _disposed;

  /// <summary>创建运行期。</summary>
  /// <param name="profile">桥接定义。</param>
  /// <param name="endpointA">端点 A。</param>
  /// <param name="endpointB">端点 B。</param>
  /// <param name="frames">报文总线。</param>
  /// <param name="frameKey">桥接帧键。</param>
  /// <param name="logger">日志。</param>
  public BridgeRuntime(
    BridgeProfile profile,
    IBridgeEndpoint endpointA,
    IBridgeEndpoint endpointB,
    FrameBus frames,
    ushort frameKey,
    ILogger logger)
  {
    _profile = profile;
    _endpointA = endpointA;
    _endpointB = endpointB;
    _frames = frames;
    _frameKey = frameKey;
    _logger = logger;
  }

  /// <summary>桥接定义标识。</summary>
  public Guid ProfileId => _profile.Id;

  /// <summary>端点 A 标识。</summary>
  public Guid EndpointAId => _endpointA.ProfileId;

  /// <summary>端点 B 标识。</summary>
  public Guid EndpointBId => _endpointB.ProfileId;

  /// <summary>桥接帧通道键。</summary>
  public ushort FrameKey => _frameKey;

  /// <summary>当前状态。</summary>
  public BridgeState State => _state;

  /// <summary>最近一次状态说明。</summary>
  public string? Message => _message;

  /// <summary>A→B 已转发字节数。</summary>
  public long BytesAToB => Interlocked.Read(ref _bytesAToB);

  /// <summary>B→A 已转发字节数。</summary>
  public long BytesBToA => Interlocked.Read(ref _bytesBToA);

  /// <summary>没有出口或队列满时丢弃的块数。</summary>
  public long Dropped => Interlocked.Read(ref _dropped);

  /// <summary>端点 A 会话。</summary>
  public IReadOnlyList<BridgeSessionInfo> SessionsA => _endpointA.Sessions;

  /// <summary>端点 B 会话。</summary>
  public IReadOnlyList<BridgeSessionInfo> SessionsB => _endpointB.Sessions;

  /// <summary>状态或计数变化。</summary>
  public event EventHandler? Changed;

  /// <summary>启动桥接。</summary>
  /// <param name="ct">取消令牌。</param>
  /// <returns>成功返回 <see langword="true" />；失败时状态为故障。</returns>
  public async Task<bool> StartAsync(CancellationToken ct)
  {
    if (_state is BridgeState.Running or BridgeState.Starting)
    {
      return true;
    }

    SetState(BridgeState.Starting, null);

    _endpointA.DataReceived += OnEndpointADataReceived;
    _endpointB.DataReceived += OnEndpointBDataReceived;
    _endpointA.Faulted += OnEndpointFaulted;
    _endpointB.Faulted += OnEndpointFaulted;

    try
    {
      await _endpointA.StartAsync(ct).ConfigureAwait(false);
      await _endpointB.StartAsync(ct).ConfigureAwait(false);

      _pumpToB = Task.Run(() => PumpAsync(_toB.Reader, _endpointB, true, _cts.Token));
      _pumpToA = Task.Run(() => PumpAsync(_toA.Reader, _endpointA, false, _cts.Token));
      SetState(BridgeState.Running, null);
      return true;
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "启动桥接失败：{Bridge}", _profile.Name);
      await CleanupAsync().ConfigureAwait(false);
      SetState(BridgeState.Faulted, ex.Message);
      return false;
    }
  }

  /// <summary>停止桥接并释放端点。</summary>
  /// <param name="ct">取消令牌。</param>
  /// <returns>停止任务。</returns>
  public async Task StopAsync(CancellationToken ct = default)
  {
    await CleanupAsync().ConfigureAwait(false);
    SetState(BridgeState.Stopped, null);
  }

  /// <inheritdoc />
  public async ValueTask DisposeAsync()
  {
    if (Interlocked.Exchange(ref _disposed, 1) != 0)
    {
      return;
    }

    await CleanupAsync().ConfigureAwait(false);
    _cts.Dispose();
  }

  private void OnEndpointADataReceived(object? sender, BridgeDataEventArgs e) =>
    RecordAndForward(e.Data, FrameDirection.Tx, _endpointB, _toB.Writer);

  private void OnEndpointBDataReceived(object? sender, BridgeDataEventArgs e) =>
    RecordAndForward(e.Data, FrameDirection.Rx, _endpointA, _toA.Writer);

  private void RecordAndForward(
    byte[] data,
    FrameDirection direction,
    IBridgeEndpoint target,
    ChannelWriter<byte[]> writer)
  {
    // 先记录：即使对端没有出口，监视页和帧日志也要留下这次接收。
    _frames.Publish(data, direction, _frameKey);

    if (_state is not BridgeState.Running || !target.HasTargets || !writer.TryWrite(data))
    {
      Interlocked.Increment(ref _dropped);
      RaiseChanged();
    }
  }

  private async Task PumpAsync(ChannelReader<byte[]> reader, IBridgeEndpoint target, bool aToB, CancellationToken ct)
  {
    try
    {
      await foreach (var chunk in reader.ReadAllAsync(ct).ConfigureAwait(false))
      {
        try
        {
          await target.SendAsync(chunk, ct).ConfigureAwait(false);
          if (aToB)
          {
            Interlocked.Add(ref _bytesAToB, chunk.Length);
          }
          else
          {
            Interlocked.Add(ref _bytesBToA, chunk.Length);
          }
        }
        catch (OperationCanceledException)
        {
          throw;
        }
        catch (Exception ex)
        {
          _logger.LogDebug(ex, "桥接转发失败：{Bridge}", _profile.Name);
          Interlocked.Increment(ref _dropped);
        }
      }
    }
    catch (OperationCanceledException)
    {
      // 正常停止。
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "桥接转发泵异常：{Bridge}", _profile.Name);
      Fault("转发任务异常：" + ex.Message);
    }
  }

  private void OnEndpointFaulted(object? sender, string message)
  {
    if (_state is not BridgeState.Running)
    {
      return;
    }

    Fault(message);
  }

  private void Fault(string message)
  {
    if (_state is BridgeState.Faulted or BridgeState.Stopped)
    {
      return;
    }

    SetState(BridgeState.Faulted, message);
    _ = Task.Run(async () =>
    {
      await CleanupAsync().ConfigureAwait(false);
    });
  }

  private async Task CleanupAsync()
  {
    if (Interlocked.Exchange(ref _cleaned, 1) != 0)
    {
      return;
    }

    _endpointA.DataReceived -= OnEndpointADataReceived;
    _endpointB.DataReceived -= OnEndpointBDataReceived;
    _endpointA.Faulted -= OnEndpointFaulted;
    _endpointB.Faulted -= OnEndpointFaulted;

    _cts.Cancel();
    _toA.Writer.TryComplete();
    _toB.Writer.TryComplete();

    try
    {
      await _endpointA.DisposeAsync().ConfigureAwait(false);
    }
    catch (Exception ex)
    {
      _logger.LogDebug(ex, "释放桥接端点 A 失败：{Bridge}", _profile.Name);
    }

    try
    {
      await _endpointB.DisposeAsync().ConfigureAwait(false);
    }
    catch (Exception ex)
    {
      _logger.LogDebug(ex, "释放桥接端点 B 失败：{Bridge}", _profile.Name);
    }

    await WaitPumpAsync(_pumpToA).ConfigureAwait(false);
    await WaitPumpAsync(_pumpToB).ConfigureAwait(false);
  }

  private async Task WaitPumpAsync(Task? pump)
  {
    if (pump is null)
    {
      return;
    }

    try
    {
      await pump.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
    }
    catch (Exception ex)
    {
      _logger.LogDebug(ex, "等待桥接转发任务结束失败：{Bridge}", _profile.Name);
    }
  }

  private void SetState(BridgeState state, string? message)
  {
    _state = state;
    _message = message;
    RaiseChanged();
  }

  private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

  private static Channel<byte[]> CreateQueue() =>
    Channel.CreateBounded<byte[]>(new BoundedChannelOptions(QueueCapacity)
    {
      FullMode = BoundedChannelFullMode.DropWrite,
      SingleReader = true,
      SingleWriter = false
    });
}
