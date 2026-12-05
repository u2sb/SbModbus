using System.Net;
using System.Threading.Channels;
using SbModbus.Protocol.Modbus;

namespace SbModbus.Transports.NetTransports;

/// <summary>
///   TCP 传输服务器 — 组合公开的 <see cref="TcpSessionServer" /> 管理监听和会话生命周期，并按站号路由 Modbus 帧。
/// </summary>
/// <remarks>
///   每个会话由服务器自己的主动读取循环消费（Peek/Advance）；
///   只使用原始 TCP 会话、不需要 Modbus 帧路由时直接用 <see cref="TcpSessionServer" />。
/// </remarks>
public class TcpTransportServer : IModbusTransportServer
{
  private readonly ModbusSessionServer _server;

  /// <summary>
  ///   创建 TCP 传输服务器。
  /// </summary>
  /// <param name="address">监听地址。</param>
  /// <param name="port">监听端口。</param>
  /// <param name="options">服务器配置；为 null 时使用默认值。</param>
  public TcpTransportServer(IPAddress address, ushort port, TcpSessionServerOptions? options = null)
  {
    _server = new ModbusSessionServer(
      () => new TcpSessionServerFacade(new TcpSessionServer(address, port, options)),
      Protocol.Modbus.FrameParser.TryParseTcp);
  }

  /// <summary>
  ///   创建监听所有地址（<see cref="IPAddress.Any" />）的 TCP 传输服务器。
  /// </summary>
  /// <param name="port">监听端口。</param>
  /// <param name="options">服务器配置；为 null 时使用默认值。</param>
  public TcpTransportServer(ushort port, TcpSessionServerOptions? options = null)
    : this(IPAddress.Any, port, options)
  {
  }

  /// <inheritdoc />
  public bool IsListening => _server.IsListening;

  /// <inheritdoc />
  public int SessionCount => _server.SessionCount;

  /// <summary>实际监听端点；未启动 / 已停止为 <see langword="null" />（端口 0 时可直接取得内核分配的端口）。</summary>
  public IPEndPoint? LocalEndPoint => _server.LocalEndPoint;

  /// <inheritdoc />
  public TryParseFrameDelegate FrameParser
  {
    set => _server.FrameParser = value;
  }

  /// <inheritdoc />
  public void RegisterStation(byte stationId, ChannelWriter<ModbusFrameMessage> writer) =>
    _server.RegisterStation(stationId, writer);

  /// <inheritdoc />
  public void UnregisterStation(byte stationId) => _server.UnregisterStation(stationId);

  /// <inheritdoc />
  public event Action<ITransport>? OnSessionConnected
  {
    add => _server.OnSessionConnected += value;
    remove => _server.OnSessionConnected -= value;
  }

  /// <inheritdoc />
  public event Action<ITransport>? OnSessionDisconnected
  {
    add => _server.OnSessionDisconnected += value;
    remove => _server.OnSessionDisconnected -= value;
  }

  /// <inheritdoc />
  public ValueTask StartAsync(CancellationToken ct = default) => _server.StartAsync(ct);

  /// <inheritdoc />
  public ValueTask StopAsync(CancellationToken ct = default) => _server.StopAsync(ct);

  /// <inheritdoc />
  public void Dispose() => _server.Dispose();
}
