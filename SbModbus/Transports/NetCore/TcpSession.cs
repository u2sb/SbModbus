using System.Net;
using System.Net.Sockets;
using SbModbus.Transports.NetCore.Events;
using SbModbus.Transports.NetCore.Extensions;
using CommunityToolkit.Diagnostics;
using Microsoft.Extensions.Logging;

using SbModbus.Compatibility;

namespace SbModbus.Transports.NetCore;

/// <summary>TCP/UDS 服务端会话：接受后的 socket 与其接收循环。</summary>
internal sealed class TcpSession : IAsyncDisposable, IDisposable
{
  private readonly Lock _disposeGate = new();
  private readonly ILogger _logger;
  private readonly TcpServerOptions _options;
  private readonly Socket _socket;
  private readonly ITimeSource _timeSource;

  private StreamSessionCore? _core;
  private Task? _disposeTask;
  private int _disposed;

  /// <summary>创建会话；构造时不开始接收，由服务器在完成订阅装配后调用 <see cref="BeginReceive" />。</summary>
  internal TcpSession(Socket socket, TcpServerOptions options)
  {
    Guard.IsNotNull(socket);
    Guard.IsNotNull(options);

    _socket = socket;
    _options = options;
    _logger = options.Logger ?? NetLogger.Instance;
    _timeSource = options.TimeSource ?? SystemTimeSource.Instance;

    SessionId = Guid.NewGuid();
    RemoteEndPoint = socket.RemoteEndPoint as IPEndPoint;

    if (socket.AddressFamily != AddressFamily.Unix)
    {
      socket.NoDelay = options.NoDelay;
      if (options.KeepAlive)
      {
        socket.ConfigureKeepAlive(options.KeepAliveInterval, options.KeepAliveTime, options.KeepAliveProbes);
      }
    }

  }

  /// <summary>会话标识。</summary>
  internal Guid SessionId { get; }

  /// <summary>远端终结点（UDS 会话为 null）。</summary>
  internal IPEndPoint? RemoteEndPoint { get; }

  /// <summary>是否已连接。</summary>
  internal bool IsConnected => _core?.IsConnected ?? false;

  /// <summary>最近一次收到数据的时间戳（单调毫秒）。</summary>
  internal long LastActivityMs => _core?.LastActivityMs ?? 0;

  /// <summary>会话断开事件（清理完成后触发一次）。</summary>
  internal event EventHandler<DisconnectedEventArgs>? OnDisconnected;

  /// <summary>绑定接收目标（由传输包装在 OnClientConnected 内调用）。</summary>
  internal void BindSink(IReceiveSink sink)
  {
    Guard.IsNotNull(sink);
    if (Volatile.Read(ref _disposed) != 0)
    {
      return;
    }

    if (_core is not null)
    {
      throw new InvalidOperationException("Session receive sink is already bound.");
    }

    var core = new StreamSessionCore(
      sink,
      new StreamConnection(_socket, _timeSource.GetTimestampMs(), _logger),
      _logger,
      _timeSource,
      $"TcpSession[{SessionId}]",
      _options.BufferSize,
      _options.WriteTimeoutMs,
      _options.IdleTimeoutMs);

    core.OnDisconnected += OnCoreDisconnected;
    _core = core;
  }

  /// <summary>开始接收（绑定 sink 后调用）。</summary>
  internal void BeginReceive()
  {
    var core = _core ?? throw new InvalidOperationException(
      "Session has no receive sink; subscribe OnClientConnected and bind the transport first.");
    core.BeginReceive();
  }

  /// <summary>发送数据。</summary>
  internal ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
  {
    var core = _core ?? throw new InvalidOperationException("Session has no receive sink bound.");
    return core.SendAsync(data, ct);
  }

  /// <summary>断开会话。</summary>
  internal async Task DisconnectAsync()
  {
    var core = _core;
    if (core is null)
    {
      await DisposeAsync().ConfigureAwait(false);
      return;
    }

    await core.DisconnectAsync(DisconnectReason.Normal, null).ConfigureAwait(false);
  }

  /// <inheritdoc />
  public ValueTask DisposeAsync() => new(BeginDispose());

  /// <inheritdoc />
  public void Dispose()
  {
    TaskObservation.Observe(BeginDispose(), _logger, "Session dispose");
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
      core.OnDisconnected -= OnCoreDisconnected;
      await core.DisposeAsync().ConfigureAwait(false);
      return;
    }

    try
    {
      _socket.Dispose();
    }
    catch (Exception ex)
    {
      _logger.ZLogDebug($"Session socket dispose failed: {ex.Message}");
    }
  }

  private void OnCoreDisconnected(object? sender, DisconnectedEventArgs e) =>
    EventHelper.Fire(OnDisconnected, this, e);
}
