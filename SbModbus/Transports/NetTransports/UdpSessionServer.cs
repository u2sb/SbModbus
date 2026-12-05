using System.Net;
using SbModbus.Transports.NetCore;

using SbModbus.Compatibility;

namespace SbModbus.Transports.NetTransports;

/// <summary>
///   UDP 会话服务器 — 按远端端点维护会话，不做任何协议解析。
/// </summary>
/// <remarks>
///   每个数据报以一次事件交付给 <see cref="UdpSessionTransport" />；报文边界只存在于事件中，
///   接收环本身是连续字节流。需要边界的协议应在事件回调内同步处理或复制。
/// </remarks>
public sealed class UdpSessionServer : IDisposable
{
  private readonly UdpSessionServerCore _core;

  /// <summary>创建 UDP 会话服务器。</summary>
  /// <param name="address">监听地址。</param>
  /// <param name="port">监听端口。</param>
  /// <param name="options">服务器配置；为 null 时使用默认值。</param>
  public UdpSessionServer(IPAddress address, ushort port, UdpSessionServerOptions? options = null)
  {
    _core = new UdpSessionServerCore(address, port, options ?? new UdpSessionServerOptions());
  }

  /// <summary>创建监听所有地址（<see cref="IPAddress.Any" />）的 UDP 会话服务器。</summary>
  /// <param name="port">监听端口。</param>
  /// <param name="options">服务器配置；为 null 时使用默认值。</param>
  public UdpSessionServer(ushort port, UdpSessionServerOptions? options = null)
    : this(IPAddress.Any, port, options)
  {
  }

  /// <summary>是否正在监听。</summary>
  public bool IsListening => _core.IsListening;

  /// <summary>实际绑定终结点（未启动或已停止时为 null；端口 0 启动后返回内核分配的端口）。</summary>
  public IPEndPoint? LocalEndPoint => _core.LocalEndPoint;

  /// <summary>当前活跃会话数。</summary>
  public int SessionCount => _core.SessionCount;

  /// <summary>新会话创建事件（首次收到远端数据时）。</summary>
  public event Action<ITransport>? OnSessionConnected
  {
    add => _core.OnSessionConnected += value;
    remove => _core.OnSessionConnected -= value;
  }

  /// <summary>会话移除事件（空闲淘汰或服务端停止）。</summary>
  public event Action<ITransport>? OnSessionDisconnected
  {
    add => _core.OnSessionDisconnected += value;
    remove => _core.OnSessionDisconnected -= value;
  }

  /// <summary>启动监听；绑定失败抛异常。</summary>
  /// <param name="ct">取消令牌：仅用于启动前检查。</param>
  public ValueTask StartAsync(CancellationToken ct = default) => _core.StartAsync(ct);

  /// <summary>停止监听并移除所有会话。</summary>
  /// <param name="ct">取消令牌。</param>
  public ValueTask StopAsync(CancellationToken ct = default) => _core.StopAsync(ct);

  /// <inheritdoc />
  public void Dispose() => _core.Dispose();
}

/// <summary>公开 UDP 会话服务器的内部组合实现。</summary>
internal sealed class UdpSessionServerCore : SessionTransportServer<BestUdpServer, UdpSession>
{
  private readonly IPAddress _address;
  private readonly UdpSessionServerOptions _options;
  private readonly ushort _port;
  private readonly UdpServerOptions _serverOptions;
  private EventHandler<UdpSession>? _createdHandler;
  private EventHandler<UdpSession>? _removedHandler;

  internal UdpSessionServerCore(IPAddress address, ushort port, UdpSessionServerOptions options)
  {
    options.Validate();
    _address = address;
    _port = port;
    _options = options;
    _serverOptions = new UdpServerOptions
    {
      BufferSize = options.BufferSize,
      ReceiveBufferSize = options.ReceiveBufferSize,
      WriteTimeoutMs = options.WriteTimeoutMs,
      MaxSessions = options.MaxSessions,
      MaxSessionsPerRemote = options.MaxSessionsPerRemote,
      SessionIdleTimeoutMs = options.SessionIdleTimeoutMs
    };
  }

  /// <summary>实际绑定终结点。</summary>
  internal IPEndPoint? LocalEndPoint => Server?.LocalEndPoint;

  /// <inheritdoc />
  protected override BestUdpServer CreateServerCore() =>
    new(new IPEndPoint(_address, _port), _serverOptions);

  /// <inheritdoc />
  protected override void AttachSessionEvents(BestUdpServer server)
  {
    _createdHandler = (_, session) => OnSessionCreated(session);
    _removedHandler = (_, session) => OnSessionRemoved(session);

    server.OnSessionCreated += _createdHandler;
    server.OnSessionRemoved += _removedHandler;
  }

  /// <inheritdoc />
  protected override void DetachSessionEvents(BestUdpServer server)
  {
    if (_createdHandler is not null)
    {
      server.OnSessionCreated -= _createdHandler;
      _createdHandler = null;
    }

    if (_removedHandler is not null)
    {
      server.OnSessionRemoved -= _removedHandler;
      _removedHandler = null;
    }
  }

  /// <inheritdoc />
  protected override ValueTask StartServerCoreAsync(BestUdpServer server, CancellationToken ct) =>
    new(server.StartAsync(ct));

  /// <inheritdoc />
  protected override ValueTask StopServerCoreAsync(BestUdpServer server) => new(server.StopAsync());

  /// <inheritdoc />
  protected override Guid GetSessionId(UdpSession session) => session.SessionId;

  /// <inheritdoc />
  protected override string DescribeSession(UdpSession session) => session.RemoteEndPoint.ToString();

  /// <inheritdoc />
  protected override BaseTransport CreateSessionTransportCore(BestUdpServer server, UdpSession session) =>
    new UdpSessionTransport(session, server, Math.Max(_options.ReceiveCapacity, _options.BufferSize));
}
