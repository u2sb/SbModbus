using SbModbus.Transports.SerialPortTransports;

namespace SbModbus.Tests;

/// <summary>
///   <see cref="TransportServer{TTransport}" /> 强类型转发测试：
///   类型化 <see cref="TransportServer{TTransport}.Transport" />、超时属性去重转发，以及三个包装类的属性转发一致性。
/// </summary>
[Trait(TestTraits.Kind, TestTraits.Kinds.Transport)]
[Trait(TestTraits.IoKind, TestTraits.Ios.Memory)]
public class TransportServerGenericTests
{
  [Fact]
  public void TransportServerOfT_ExposesTypedTransport()
  {
    var transport = new TcpClientTransport { RemoteAddress = IPAddress.Loopback, RemotePort = 1 };
    using var server = new TransportServer<TcpClientTransport>(transport);

    Assert.Same(transport, server.Transport);
    Assert.Same(transport, ((TransportServer)server).Transport);
  }

  [Fact]
  public void TransportServerOfT_Timeouts_ForwardToTransport()
  {
    var transport = new TcpClientTransport { RemoteAddress = IPAddress.Loopback, RemotePort = 1 };
    using var server = new TransportServer<TcpClientTransport>(transport);

    server.ReadTimeout = 1234;
    server.WriteTimeout = 5678;

    Assert.Equal(1234, transport.ReadTimeout);
    Assert.Equal(5678, transport.WriteTimeout);
  }

  [Fact]
  public void TcpClientTransportServer_Properties_ForwardToTransport()
  {
    using var server = new TcpClientTransportServer();

    server.RemoteAddress = IPAddress.Loopback;
    server.RemotePort = 1502;
    server.ReadTimeout = 300;

    Assert.Equal(IPAddress.Loopback, server.Transport.RemoteAddress);
    Assert.Equal(1502, server.Transport.RemotePort);
    Assert.Equal(300, server.Transport.ReadTimeout);
  }

  [Fact]
  public void UdpClientTransportServer_Properties_ForwardToTransport()
  {
    using var server = new UdpClientTransportServer();

    server.RemoteAddress = IPAddress.Loopback;
    server.RemotePort = 1503;

    Assert.Equal(IPAddress.Loopback, server.Transport.RemoteAddress);
    Assert.Equal(1503, server.Transport.RemotePort);
    // 超时属性由 TransportServer<TTransport> 统一转发（基类默认 2000ms）
    Assert.Equal(2000, server.ReadTimeout);
  }

  [Fact]
  public void SerialPortTransportServer_Properties_ForwardToTransport()
  {
    using var server = new SerialPortTransportServer();

    server.PortName = "COM42";
    server.BaudRate = 19200;
    server.WriteTimeout = 500;

    Assert.Equal("COM42", server.Transport.PortName);
    Assert.Equal(19200, server.Transport.BaudRate);
    Assert.Equal(500, server.Transport.WriteTimeout);
  }
}
