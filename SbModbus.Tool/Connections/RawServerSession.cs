using System.Collections.Concurrent;
using System.Net;

using Microsoft.Extensions.Logging;

using SbModbus.Tool.Configuration;
using SbModbus.Tool.Frames;
using SbModbus.TcpStream;
using SbModbus.Transports;

namespace SbModbus.Tool.Connections;

/// <summary>原始字节服务端通道：监听 TCP，接受多个会话，支持广播与指定会话发送。</summary>
/// <remarks>
///   监听与会话生命周期由 <see cref="TcpSessionServer" /> 管理；每个会话是一个 <see cref="ITransport" />：
///   发送走会话的 <c>WriteAsync</c>，接收由会话的接收事件旁路发布为 RX 帧，不打开主动读取器。
/// </remarks>
internal sealed class RawServerSession : IRawSession, IAsyncDisposable
{
  private readonly TcpSessionServer _server;

  private readonly FrameBus _frames;

  private readonly ushort _channelKey;

  private readonly ILogger _logger;

  private readonly ConcurrentDictionary<Guid, SessionEntry> _clients = new();

  private readonly List<RawSessionInfo> _infos = [];

  private readonly Lock _infoLock = new();

  /// <summary>创建服务端会话。</summary>
  /// <param name="channelId">通道标识。</param>
  /// <param name="channelKey">帧通道键。</param>
  /// <param name="config">服务端端点配置。</param>
  /// <param name="frames">报文总线。</param>
  /// <param name="logger">日志。</param>
  public RawServerSession(Guid channelId, ushort channelKey, ServerTransportConfig config, FrameBus frames,
    ILogger logger)
  {
    ChannelId = channelId;
    _channelKey = channelKey;
    _frames = frames;
    _logger = logger;

    _server = new TcpSessionServer(IPAddress.Parse(config.BindAddress), (ushort)config.Port);
    _server.OnSessionConnected += OnSessionConnected;
    _server.OnSessionDisconnected += OnSessionDisconnected;
  }

  /// <inheritdoc />
  public Guid ChannelId { get; }

  /// <inheritdoc />
  public bool IsOpen => _server.IsListening;

  /// <summary>实际监听终结点；未启动或已停止时为 <see langword="null" />（端口 0 启动后返回内核分配的端口）。</summary>
  public IPEndPoint? ListenEndPoint => _server.ListenEndPoint;

  /// <inheritdoc />
  public IReadOnlyList<RawSessionInfo> Sessions
  {
    get
    {
      lock (_infoLock)
      {
        return _infos.ToArray();
      }
    }
  }

  /// <inheritdoc />
  public Guid? TargetSessionId { get; set; }

  /// <inheritdoc />
  public bool Broadcast { get; set; }

  /// <summary>开始监听。</summary>
  /// <param name="ct">取消令牌。</param>
  /// <returns>启动任务。</returns>
  public Task StartAsync(CancellationToken ct = default) => _server.StartAsync(ct).AsTask();

  /// <inheritdoc />
  public async ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
  {
    var targets = SelectTargets();

    if (targets.Length == 0)
    {
      throw new InvalidOperationException("没有可用的会话。");
    }

    foreach (var client in targets)
    {
      using var locked = await client.LockAsync(ct).ConfigureAwait(false);
      await locked.WriteAsync(data, ct).ConfigureAwait(false);
    }
  }

  /// <inheritdoc />
  public async ValueTask DisposeAsync()
  {
    _server.OnSessionConnected -= OnSessionConnected;
    _server.OnSessionDisconnected -= OnSessionDisconnected;

    try
    {
      await _server.StopAsync().ConfigureAwait(false);
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "停止原始服务端失败。");
    }

    foreach (var entry in _clients.Values)
    {
      entry.Listener.Dispose();
    }

    _clients.Clear();
    _server.Dispose();
  }

  /// <summary>按广播/目标会话/唯一会话规则挑选发送目标。</summary>
  /// <returns>目标会话数组。</returns>
  private ITransport[] SelectTargets()
  {
    var clients = _clients.Values.ToArray();

    if (Broadcast)
    {
      return Array.ConvertAll(clients, entry => entry.Session);
    }

    if (TargetSessionId is { } target)
    {
      return clients.Where(entry => entry.Session.SessionId == target)
        .Select(entry => (ITransport)entry.Session)
        .ToArray();
    }

    return clients.Length switch
    {
      0 => [],
      1 => [clients[0].Session],
      _ => throw new InvalidOperationException("存在多个会话，请选择目标会话或开启广播。")
    };
  }

  /// <summary>新会话接入：挂接收帧监听并登记会话信息。</summary>
  /// <param name="transport">会话传输。</param>
  private void OnSessionConnected(ITransport transport)
  {
    if (transport is not TcpSessionTransport session)
    {
      return;
    }

    var listener = new TransportFrameListener(_frames, _channelKey);
    listener.Attach(session);
    _clients[session.SessionId] = new SessionEntry(session, listener);

    lock (_infoLock)
    {
      _infos.Add(new RawSessionInfo(
        session.SessionId,
        session.RemoteEndPoint?.ToString() ?? "unknown",
        DateTimeOffset.Now));
    }

    _logger.LogInformation("服务端会话已连接：{Session}（{Remote}）", session.SessionId, session.RemoteEndPoint);
  }

  /// <summary>会话断开：摘除监听并移除会话信息。</summary>
  /// <param name="transport">会话传输。</param>
  private void OnSessionDisconnected(ITransport transport)
  {
    if (transport is not TcpSessionTransport session)
    {
      return;
    }

    if (_clients.TryRemove(session.SessionId, out var entry))
    {
      entry.Listener.Dispose();
    }

    lock (_infoLock)
    {
      _infos.RemoveAll(info => info.Id == session.SessionId);
    }

    _logger.LogInformation("服务端会话已断开：{Session}", session.SessionId);
  }

  /// <summary>一个已接入的会话及其接收监听器。</summary>
  /// <param name="Session">会话传输。</param>
  /// <param name="Listener">接收帧监听器。</param>
  private sealed record SessionEntry(TcpSessionTransport Session, TransportFrameListener Listener);
}
