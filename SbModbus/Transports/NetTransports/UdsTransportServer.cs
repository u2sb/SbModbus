using System.Threading.Channels;
using SbModbus.Protocol.Modbus;

namespace SbModbus.Transports.NetTransports;

/// <summary>
///   Unix Domain Socket 传输服务器 — 组合内建的 UDS 会话服务器，为每个客户端连接创建会话，并按站号路由 Modbus 帧。
/// </summary>
/// <remarks>
///   socket 文件在启动前清理残留、停止后删除；路径长度受平台限制（Linux 约 108 字节）。
///   netstandard2.0 不支持 Unix Domain Socket，启动时抛 <see cref="PlatformNotSupportedException" />。
/// </remarks>
public class UdsTransportServer : IModbusTransportServer
{
  private readonly ModbusSessionServer _server;

  /// <summary>
  ///   创建 UDS 传输服务器。
  /// </summary>
  /// <param name="socketPath">UDS 套接字文件路径。</param>
  /// <param name="options">服务器配置；为 null 时使用默认值。</param>
  public UdsTransportServer(string socketPath, TcpSessionServerOptions? options = null)
  {
    _server = new ModbusSessionServer(
      () => new UdsSessionServer(socketPath, options),
      Protocol.Modbus.FrameParser.TryParseTcp);
  }

  /// <inheritdoc />
  public bool IsListening => _server.IsListening;

  /// <inheritdoc />
  public int SessionCount => _server.SessionCount;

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
