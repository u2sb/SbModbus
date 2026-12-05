namespace SbModbus.Transports.NetTransports;

/// <summary>会话服务器门面：统一公开 TCP/UDP/UDS 会话服务器的启停、会话事件与计数。</summary>
internal interface ISessionServerFacade : IDisposable
{
  /// <summary>是否正在监听。</summary>
  bool IsListening { get; }

  /// <summary>当前活跃会话数。</summary>
  int SessionCount { get; }

  /// <summary>实际监听端点；未启动 / 已停止为 <see langword="null" />。</summary>
  System.Net.IPEndPoint? LocalEndPoint { get; }

  /// <summary>新会话建立事件。</summary>
  event Action<ITransport>? OnSessionConnected;

  /// <summary>会话断开事件。</summary>
  event Action<ITransport>? OnSessionDisconnected;

  /// <summary>启动监听。</summary>
  ValueTask StartAsync(CancellationToken ct);

  /// <summary>停止监听并移除所有会话。</summary>
  ValueTask StopAsync(CancellationToken ct);
}

/// <summary>TCP 会话服务器门面。</summary>
internal sealed class TcpSessionServerFacade(TcpSessionServer server) : ISessionServerFacade
{
  /// <inheritdoc />
  public bool IsListening => server.IsListening;

  /// <inheritdoc />
  public int SessionCount => server.SessionCount;

  /// <inheritdoc />
  public System.Net.IPEndPoint? LocalEndPoint => server.ListenEndPoint;

  /// <inheritdoc />
  public event Action<ITransport>? OnSessionConnected
  {
    add => server.OnSessionConnected += value;
    remove => server.OnSessionConnected -= value;
  }

  /// <inheritdoc />
  public event Action<ITransport>? OnSessionDisconnected
  {
    add => server.OnSessionDisconnected += value;
    remove => server.OnSessionDisconnected -= value;
  }

  /// <inheritdoc />
  public ValueTask StartAsync(CancellationToken ct) => server.StartAsync(ct);

  /// <inheritdoc />
  public ValueTask StopAsync(CancellationToken ct) => server.StopAsync(ct);

  /// <inheritdoc />
  public void Dispose() => server.Dispose();
}

/// <summary>UDP 会话服务器门面。</summary>
internal sealed class UdpSessionServerFacade(UdpSessionServer server) : ISessionServerFacade
{
  /// <inheritdoc />
  public bool IsListening => server.IsListening;

  /// <inheritdoc />
  public int SessionCount => server.SessionCount;

  /// <inheritdoc />
  public System.Net.IPEndPoint? LocalEndPoint => server.LocalEndPoint;

  /// <inheritdoc />
  public event Action<ITransport>? OnSessionConnected
  {
    add => server.OnSessionConnected += value;
    remove => server.OnSessionConnected -= value;
  }

  /// <inheritdoc />
  public event Action<ITransport>? OnSessionDisconnected
  {
    add => server.OnSessionDisconnected += value;
    remove => server.OnSessionDisconnected -= value;
  }

  /// <inheritdoc />
  public ValueTask StartAsync(CancellationToken ct) => server.StartAsync(ct);

  /// <inheritdoc />
  public ValueTask StopAsync(CancellationToken ct) => server.StopAsync(ct);

  /// <inheritdoc />
  public void Dispose() => server.Dispose();
}
