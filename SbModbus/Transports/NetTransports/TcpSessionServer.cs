using System.Net;
using SbModbus.Transports.NetCore;

using SbModbus.Compatibility;

namespace SbModbus.Transports.NetTransports;

/// <summary>
///   TCP 会话服务器 — 只管理监听和会话生命周期，不做任何协议解析。
/// </summary>
/// <remarks>
///   会话以 <see cref="TcpSessionTransport" /> 暴露；应用通过 <see cref="OnSessionConnected" /> 拿到会话后
///   用 <c>OpenReader</c> 主动读取原始字节。需要 Modbus 帧解析与站号路由时改用 <c>SbModbus</c> 的
///   <c>TcpTransportServer</c>（它在同一条会话生命周期之上增加帧路由）。
/// </remarks>
public sealed class TcpSessionServer : IDisposable
{
  private readonly TcpSessionServerCore _core;

  /// <summary>创建 TCP 会话服务器。</summary>
  /// <param name="address">监听地址。</param>
  /// <param name="port">监听端口。</param>
  /// <param name="options">服务器配置；为 null 时使用默认值。</param>
  public TcpSessionServer(IPAddress address, ushort port, TcpSessionServerOptions? options = null)
  {
    _core = new TcpSessionServerCore(address, port, options ?? new TcpSessionServerOptions());
  }

  /// <summary>创建监听所有地址（<see cref="IPAddress.Any" />）的 TCP 会话服务器。</summary>
  /// <param name="port">监听端口。</param>
  /// <param name="options">服务器配置；为 null 时使用默认值。</param>
  public TcpSessionServer(ushort port, TcpSessionServerOptions? options = null)
    : this(IPAddress.Any, port, options)
  {
  }

  /// <summary>是否正在监听。</summary>
  public bool IsListening => _core.IsListening;

  /// <summary>实际监听终结点（未启动或已停止时为 null；端口 0 启动后返回内核分配的端口）。</summary>
  public IPEndPoint? ListenEndPoint => _core.ListenEndPoint;

  /// <summary>当前活跃会话数。</summary>
  public int SessionCount => _core.SessionCount;

  /// <summary>新会话连接事件。</summary>
  public event Action<ITransport>? OnSessionConnected
  {
    add => _core.OnSessionConnected += value;
    remove => _core.OnSessionConnected -= value;
  }

  /// <summary>会话断开事件。</summary>
  public event Action<ITransport>? OnSessionDisconnected
  {
    add => _core.OnSessionDisconnected += value;
    remove => _core.OnSessionDisconnected -= value;
  }

  /// <summary>启动监听；绑定失败抛异常。</summary>
  /// <param name="ct">取消令牌：仅用于启动前检查。</param>
  public ValueTask StartAsync(CancellationToken ct = default) => _core.StartAsync(ct);

  /// <summary>停止监听并断开所有会话。</summary>
  /// <param name="ct">取消令牌。</param>
  public ValueTask StopAsync(CancellationToken ct = default) => _core.StopAsync(ct);

  /// <inheritdoc />
  public void Dispose() => _core.Dispose();
}

/// <summary>公开 TCP 会话服务器的内部组合实现。</summary>
internal sealed class TcpSessionServerCore : SessionTransportServer<BestTcpServer, TcpSession>
{
  private readonly IPAddress _address;
  private readonly TcpSessionServerOptions _options;
  private readonly ushort _port;
  private readonly TcpServerOptions _serverOptions;
  private EventHandler<TcpSession>? _connectedHandler;
  private EventHandler<TcpSession>? _disconnectedHandler;

  internal TcpSessionServerCore(IPAddress address, ushort port, TcpSessionServerOptions options)
  {
    options.Validate();
    _address = address;
    _port = port;
    _options = options;
    _serverOptions = new TcpServerOptions
    {
      Backlog = options.Backlog,
      MaxSessions = options.MaxSessions,
      MaxSessionsPerRemote = options.MaxSessionsPerRemote,
      BufferSize = options.BufferSize,
      NoDelay = options.NoDelay,
      KeepAlive = options.KeepAlive,
      KeepAliveTime = options.KeepAliveTime,
      KeepAliveInterval = options.KeepAliveInterval,
      KeepAliveProbes = options.KeepAliveProbes,
      WriteTimeoutMs = options.WriteTimeoutMs,
      IdleTimeoutMs = options.IdleTimeoutMs
    };
  }

  /// <summary>实际监听终结点。</summary>
  internal IPEndPoint? ListenEndPoint => Server?.ListenEndPoint;

  /// <inheritdoc />
  protected override BestTcpServer CreateServerCore() =>
    new(new IPEndPoint(_address, _port), _serverOptions);

  /// <inheritdoc />
  protected override void AttachSessionEvents(BestTcpServer server)
  {
    _connectedHandler = (_, session) => OnSessionCreated(session);
    _disconnectedHandler = (_, session) => OnSessionRemoved(session);

    server.OnClientConnected += _connectedHandler;
    server.OnClientDisconnected += _disconnectedHandler;
  }

  /// <inheritdoc />
  protected override void DetachSessionEvents(BestTcpServer server)
  {
    if (_connectedHandler is not null)
    {
      server.OnClientConnected -= _connectedHandler;
      _connectedHandler = null;
    }

    if (_disconnectedHandler is not null)
    {
      server.OnClientDisconnected -= _disconnectedHandler;
      _disconnectedHandler = null;
    }
  }

  /// <inheritdoc />
  protected override ValueTask StartServerCoreAsync(BestTcpServer server, CancellationToken ct) =>
    new(server.StartAsync(ct));

  /// <inheritdoc />
  protected override ValueTask StopServerCoreAsync(BestTcpServer server) => new(server.StopAsync());

  /// <inheritdoc />
  protected override Guid GetSessionId(TcpSession session) => session.SessionId;

  /// <inheritdoc />
  protected override string DescribeSession(TcpSession session) =>
    session.RemoteEndPoint?.ToString() ?? "(uds)";

  /// <inheritdoc />
  protected override BaseTransport CreateSessionTransportCore(BestTcpServer server, TcpSession session) =>
    new TcpSessionTransport(session, _options.ReceiveCapacity);
}
