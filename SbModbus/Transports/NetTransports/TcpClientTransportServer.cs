using System.Net;

using SbModbus.Compatibility;

namespace SbModbus.Transports.NetTransports;

/// <summary>
///   TCP 客户端传输服务器 — 继承 <see cref="TransportServer{TTransport}" />，预设 TCP 帧解析。
/// </summary>
public class TcpClientTransportServer : TransportServer<TcpClientTransport>
{
  /// <summary>
  ///   创建 TCP 客户端传输服务器
  /// </summary>
  public TcpClientTransportServer()
    : base(new TcpClientTransport(), Protocol.Modbus.FrameParser.TryParseTcp)
  {
  }

  /// <inheritdoc cref="TcpClientTransport.RemoteAddress" />
  public IPAddress? RemoteAddress
  {
    get => Transport.RemoteAddress;
    set => Transport.RemoteAddress = value;
  }

  /// <inheritdoc cref="TcpClientTransport.RemotePort" />
  public ushort RemotePort
  {
    get => Transport.RemotePort;
    set => Transport.RemotePort = value;
  }
}
