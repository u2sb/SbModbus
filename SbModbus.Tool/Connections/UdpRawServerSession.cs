using System.Net;

using Microsoft.Extensions.Logging;

using SbModbus.Tool.Configuration;
using SbModbus.Tool.Frames;
using SbModbus.TcpStream;
using SbModbus.Transports;

namespace SbModbus.Tool.Connections;

/// <summary>原始字节服务端通道（UDP）：按对端端点维护会话。</summary>
/// <remarks>
///   监听与会话维护由 <see cref="UdpSessionServer" /> 负责；每个远端端点是一个 <see cref="ITransport" /> 会话：
///   发送走会话的 <c>WriteAsync</c> 定向到该端点，接收按数据报由会话的接收事件旁路发布为 RX 帧。
/// </remarks>
internal sealed class UdpRawServerSession : IRawSession, IAsyncDisposable
{
  private readonly UdpSessionServer _server;

  private readonly FrameBus _frames;

  private readonly ushort _channelKey;

  private readonly ILogger _logger;

  private readonly List<SessionEntry> _clients = [];

  private readonly List<RawSessionInfo> _infos = [];

  private readonly Lock _sync = new();

  /// <summary>创建 UDP 服务端会话。</summary>
  /// <param name="channelId">通道标识。</param>
  /// <param name="channelKey">帧通道键。</param>
  /// <param name="config">服务端端点配置。</param>
  /// <param name="frames">报文总线。</param>
  /// <param name="logger">日志。</param>
  public UdpRawServerSession(Guid channelId, ushort channelKey, ServerTransportConfig config, FrameBus frames,
    ILogger logger)
  {
    ChannelId = channelId;
    _channelKey = channelKey;
    _frames = frames;
    _logger = logger;

    _server = new UdpSessionServer(IPAddress.Parse(config.BindAddress), (ushort)config.Port);
    _server.OnSessionConnected += OnSessionConnected;
    _server.OnSessionDisconnected += OnSessionDisconnected;
  }

  /// <inheritdoc />
  public Guid ChannelId { get; }

  /// <inheritdoc />
  public bool IsOpen => _server.IsListening;

  /// <summary>实际绑定终结点；未启动或已停止时为 <see langword="null" />（端口 0 启动后返回内核分配的端口）。</summary>
  public IPEndPoint? LocalEndPoint => _server.LocalEndPoint;

  /// <inheritdoc />
  public IReadOnlyList<RawSessionInfo> Sessions
  {
    get
    {
      lock (_sync)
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
      _logger.LogWarning(ex, "停止 UDP 服务端失败。");
    }

    lock (_sync)
    {
      foreach (var entry in _clients)
      {
        entry.Listener.Dispose();
      }

      _clients.Clear();
    }

    _server.Dispose();
  }

  /// <summary>按广播/目标会话/唯一会话规则挑选发送目标。</summary>
  /// <returns>目标会话数组。</returns>
  private ITransport[] SelectTargets()
  {
    lock (_sync)
    {
      if (Broadcast)
      {
        return _clients.Select(entry => (ITransport)entry.Session).ToArray();
      }

      if (TargetSessionId is { } target)
      {
        return _clients.Where(entry => entry.Session.SessionId == target)
          .Select(entry => (ITransport)entry.Session)
          .ToArray();
      }

      return _clients.Count switch
      {
        0 => [],
        1 => [.. _clients.Select(entry => (ITransport)entry.Session)],
        _ => throw new InvalidOperationException("存在多个会话，请选择目标会话或开启广播。")
      };
    }
  }

  /// <summary>新会话创建（首次收到远端数据）：挂接收帧监听并登记会话信息。</summary>
  /// <param name="transport">会话传输。</param>
  private void OnSessionConnected(ITransport transport)
  {
    if (transport is not UdpSessionTransport session)
    {
      return;
    }

    var listener = new TransportFrameListener(_frames, _channelKey);
    listener.Attach(session);

    lock (_sync)
    {
      _clients.Add(new SessionEntry(session, listener));
      _infos.Add(new RawSessionInfo(session.SessionId, session.RemoteEndPoint.ToString(), DateTimeOffset.Now));
    }

    _logger.LogInformation("UDP 会话已创建：{Session}（{Remote}）", session.SessionId, session.RemoteEndPoint);
  }

  /// <summary>会话移除（空闲淘汰或服务端停止）：摘除监听并移除会话信息。</summary>
  /// <param name="transport">会话传输。</param>
  private void OnSessionDisconnected(ITransport transport)
  {
    if (transport is not UdpSessionTransport session)
    {
      return;
    }

    lock (_sync)
    {
      var index = _clients.FindIndex(entry => entry.Session.SessionId == session.SessionId);
      if (index >= 0)
      {
        _clients[index].Listener.Dispose();
        _clients.RemoveAt(index);
      }

      _infos.RemoveAll(info => info.Id == session.SessionId);
    }

    _logger.LogInformation("UDP 会话已移除：{Session}", session.SessionId);
  }

  /// <summary>一个远端端点会话及其接收监听器。</summary>
  /// <param name="Session">会话传输。</param>
  /// <param name="Listener">接收帧监听器。</param>
  private sealed record SessionEntry(UdpSessionTransport Session, TransportFrameListener Listener);
}
