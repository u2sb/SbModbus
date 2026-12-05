using System.Net;

using SbModbus.Compatibility;

namespace SbModbus.Transports.NetTransports;

/// <summary>
///   UDP 客户端传输服务器 — 继承 <see cref="TransportServer{TTransport}" />，预设 TCP 帧解析。
/// </summary>
public class UdpClientTransportServer : TransportServer<UdpClientTransport>
{
  /// <summary>
  ///   创建 UDP 客户端传输服务器
  /// </summary>
  public UdpClientTransportServer()
    : base(new UdpClientTransport(), Protocol.Modbus.FrameParser.TryParseTcp)
  {
  }

  /// <inheritdoc cref="UdpClientTransport.RemoteAddress" />
  public IPAddress? RemoteAddress
  {
    get => Transport.RemoteAddress;
    set => Transport.RemoteAddress = value;
  }

  /// <inheritdoc cref="UdpClientTransport.RemotePort" />
  public ushort RemotePort
  {
    get => Transport.RemotePort;
    set => Transport.RemotePort = value;
  }
}
