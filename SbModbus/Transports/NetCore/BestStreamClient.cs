using System.Net;
using System.Net.Sockets;
using SbModbus.Transports.NetCore.Events;
using CommunityToolkit.Diagnostics;
using Microsoft.Extensions.Logging;

using SbModbus.Compatibility;

namespace SbModbus.Transports.NetCore;

/// <summary>流式客户端基类：TCP/UDS 共享连接、发送、接收与断开逻辑。</summary>
internal abstract class BestStreamClient : IAsyncDisposable, IDisposable
{
  private readonly SemaphoreSlim _connectLock = new(1, 1);
  private readonly Lock _disposeGate = new();
  private readonly ILogger _logger;
  private readonly TcpClientOptions _options;
  private readonly IReceiveSink _sink;
  private readonly ITimeSource _timeSource;
  private Task? _disposeTask;

  private StreamSessionCore? _core;
  private int _disposed;
  private int _state = (int)ConnectionState.Disconnected;

  /// <summary>初始化基类（Options 构造期校验并按值使用）。</summary>
  protected BestStreamClient(TcpClientOptions options, IReceiveSink sink, string source)
  {
    Guard.IsNotNull(options);
    Guard.IsNotNull(sink);

    _options = options;
    _sink = sink;
    Source = source;
    _logger = options.Logger ?? NetLogger.Instance;
    _timeSource = options.TimeSource ?? SystemTimeSource.Instance;
  }

  /// <summary>日志来源标识。</summary>
  protected string Source { get; }

  /// <summary>当前配置。</summary>
  protected TcpClientOptions Options => _options;

  /// <summary>日志实例。</summary>
  protected ILogger Logger => _logger;

  /// <summary>时间源。</summary>
  protected ITimeSource TimeSource => _timeSource;

  /// <summary>用于日志/错误信息的端点描述。</summary>
  protected abstract string Target { get; }

  /// <summary>远端终结点（连接成功后确定）。</summary>
  internal IPEndPoint? RemoteEndPoint { get; set; }

  /// <summary>本地终结点。</summary>
  internal IPEndPoint? LocalEndPoint => _core?.Socket.LocalEndPoint as IPEndPoint;

  /// <summary>连接状态。</summary>
  internal ConnectionState State => (ConnectionState)Volatile.Read(ref _state);

  /// <summary>是否已连接。</summary>
  internal bool IsConnected =>
    Volatile.Read(ref _state) == (int)ConnectionState.Connected && (_core?.IsConnected ?? false);

  /// <summary>连接建立事件。</summary>
  internal event EventHandler? OnConnected;

  /// <summary>连接断开事件。</summary>
  internal event EventHandler<DisconnectedEventArgs>? OnDisconnected;

  /// <summary>连接状态变更事件。</summary>
  internal event EventHandler<ConnectionStateChangedEventArgs>? OnStateChanged;

  /// <summary>连接远端；失败抛异常（原因同时记录日志）。</summary>
  internal async Task ConnectAsync(CancellationToken ct = default)
  {
    if (Volatile.Read(ref _disposed) != 0)
    {
      throw new ObjectDisposedException(GetType().Name);
    }

    await _connectLock.WaitAsync(ct).ConfigureAwait(false);
    try
    {
      if (IsConnected)
      {
        return;
      }

      await AwaitPreviousCleanupAsync().ConfigureAwait(false);
      SetState(ConnectionState.Connecting);

      Socket? socket = null;
      CancellationTokenSource? timeoutCts = null;
      try
      {
        var connectToken = ct;
        if (_options.ConnectTimeoutMs > 0)
        {
          timeoutCts = ct.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(ct)
            : new CancellationTokenSource();
          timeoutCts.CancelAfter(_options.ConnectTimeoutMs);
          connectToken = timeoutCts.Token;
        }

        var candidate = CreateSocket();
        socket = await ConnectSocketAsync(candidate, connectToken).ConfigureAwait(false);
        if (!ReferenceEquals(candidate, socket))
        {
          candidate.Dispose();
        }
      }
      catch (OperationCanceledException) when (!ct.IsCancellationRequested &&
                                               timeoutCts is { IsCancellationRequested: true })
      {
        socket?.Dispose();
        SetState(ConnectionState.Disconnected);
        throw new TimeoutException(
          $"Connection to {Target} timed out after {_options.ConnectTimeoutMs}ms");
      }
      catch
      {
        socket?.Dispose();
        SetState(ConnectionState.Disconnected);
        throw;
      }
      finally
      {
        timeoutCts?.Dispose();
      }

      var core = new StreamSessionCore(
        _sink,
        new StreamConnection(socket, _timeSource.GetTimestampMs(), _logger),
        _logger,
        _timeSource,
        Target,
        _options.BufferSize,
        _options.WriteTimeoutMs,
        _options.IdleTimeoutMs);

      core.OnConnected += OnCoreConnected;
      core.OnDisconnected += OnCoreDisconnected;
      _core = core;
      core.BeginReceive();
    }
    finally
    {
      _connectLock.Release();
    }
  }

  /// <summary>断开连接（幂等）。</summary>
  internal async Task DisconnectAsync()
  {
    var core = _core;
    if (core is null)
    {
      SetState(ConnectionState.Disconnected);
      return;
    }

    if (IsConnected)
    {
      SetState(ConnectionState.Disconnecting);
    }

    await core.DisconnectAsync(DisconnectReason.Normal, null).ConfigureAwait(false);
  }

  /// <summary>重连（先断开再连接）。</summary>
  internal async Task ReconnectAsync(CancellationToken ct = default)
  {
    await DisconnectAsync().ConfigureAwait(false);
    await ConnectAsync(ct).ConfigureAwait(false);
  }

  /// <summary>发送数据。</summary>
  internal ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
  {
    var core = _core ?? throw new InvalidOperationException("Not connected");
    return core.SendAsync(data, ct);
  }

  /// <inheritdoc />
  public ValueTask DisposeAsync()
  {
    var task = BeginDispose();
    return new ValueTask(task);
  }

  /// <inheritdoc />
  public void Dispose()
  {
    TaskObservation.Observe(BeginDispose(), _logger, "Client dispose");
    GC.SuppressFinalize(this);
  }

  private Task BeginDispose()
  {
    var existing = Volatile.Read(ref _disposeTask);
    if (existing is not null)
    {
      return existing;
    }

    using (_disposeGate.EnterScope())
    {
      return _disposeTask ??= DisposeCoreAsync();
    }
  }

  private async Task DisposeCoreAsync()
  {
    Interlocked.Exchange(ref _disposed, 1);

    var core = _core;
    _core = null;
    if (core is not null)
    {
      core.OnConnected -= OnCoreConnected;
      core.OnDisconnected -= OnCoreDisconnected;
      await core.DisposeAsync().ConfigureAwait(false);
    }

    SetState(ConnectionState.Disconnected);
  }

  /// <summary>创建 socket。</summary>
  protected abstract Socket CreateSocket();

  /// <summary>连接 socket；返回实际使用的 socket（DNS 多地址回退时可换用新 socket）。失败时自行释放自己创建的 socket。</summary>
  protected abstract ValueTask<Socket> ConnectSocketAsync(Socket socket, CancellationToken ct);

  /// <summary>连接成功后的回调（如记录实际远端）。</summary>
  protected virtual void AfterConnected()
  {
  }

  private async Task AwaitPreviousCleanupAsync()
  {
    var previous = _core;
    if (previous is null)
    {
      return;
    }

    var cleanup = previous.RequestDisconnectAsync(DisconnectReason.Normal, null);
    if (!cleanup.IsCompleted)
    {
      await cleanup.ConfigureAwait(false);
    }
  }

  private void OnCoreConnected(object? sender, EventArgs e)
  {
    AfterConnected();
    SetState(ConnectionState.Connected);
    _logger.ZLogDebug($"Connected to {Target}");
    EventHelper.Fire(OnConnected, this);
  }

  private void OnCoreDisconnected(object? sender, DisconnectedEventArgs e)
  {
    _logger.ZLogDebug($"Disconnected from {Target}: {e.Reason}");
    SetState(ConnectionState.Disconnected);
    EventHelper.Fire(OnDisconnected, this, e);
  }

  private void SetState(ConnectionState value)
  {
    var old = (ConnectionState)Interlocked.Exchange(ref _state, (int)value);
    if (old != value)
    {
      EventHelper.Fire(OnStateChanged, this, new ConnectionStateChangedEventArgs(old, value));
    }
  }
}
