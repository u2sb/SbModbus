using System.IO.Ports;
using System.Net;

using SbModbus.PipeStream;
using SbModbus.SerialPortStream;
using SbModbus.TcpStream;
using SbModbus.Tool.Connections;
using SbModbus.Transports;

namespace SbModbus.Tool.Tests.Connections;

/// <summary>TransportFactory 按配置类型创建传输实例的测试。</summary>
public sealed class TransportFactoryTests
{
  /// <summary>串口配置创建串口传输，参数与超时一致，且不打开端口。</summary>
  [Fact]
  public void Create_WithSerialPortConfig_BuildsSerialPortTransport()
  {
    var config = new SerialPortConfig
    {
      Name = "com",
      PortName = "COM3",
      BaudRate = 115200,
      Parity = Parity.Even,
      DataBits = 7,
      StopBits = StopBits.Two,
      Handshake = Handshake.RequestToSend,
      ReadTimeout = 1234,
      WriteTimeout = 5678
    };

    var transport = TransportFactory.Create(config);

    var serial = Assert.IsType<SerialPortTransport>(transport);
    Assert.Equal("COM3", serial.PortName);
    Assert.Equal(115200, serial.BaudRate);
    Assert.Equal(Parity.Even, serial.Parity);
    Assert.Equal(7, serial.DataBits);
    Assert.Equal(StopBits.Two, serial.StopBits);
    Assert.Equal(Handshake.RequestToSend, serial.Handshake);
    Assert.Equal("com", transport.Name);
    Assert.Equal(1234, transport.ReadTimeout);
    Assert.Equal(5678, transport.WriteTimeout);
    Assert.False(transport.IsConnected);

    transport.Dispose();
  }

  /// <summary>TCP 配置创建 TCP 客户端传输，远端地址与端口一致（不连接）。</summary>
  [Fact]
  public void Create_WithTcpConfig_BuildsTcpClientTransport()
  {
    var config = new TcpConfig
    {
      Host = "127.0.0.1",
      Port = 1502,
      ReadTimeout = 2000,
      WriteTimeout = 2000
    };

    var transport = TransportFactory.Create(config);

    var tcp = Assert.IsType<TcpClientTransport>(transport);
    Assert.Equal(IPAddress.Loopback, tcp.RemoteAddress);
    Assert.Equal((ushort)1502, tcp.RemotePort);
    Assert.False(transport.IsConnected);

    transport.Dispose();
  }

  /// <summary>UDP 配置创建 UDP 客户端传输，远端地址与端口一致（不连接）。</summary>
  [Fact]
  public void Create_WithUdpConfig_BuildsUdpClientTransport()
  {
    var config = new UdpConfig { Host = "127.0.0.1", Port = 1900 };

    var transport = TransportFactory.Create(config);

    var udp = Assert.IsType<UdpClientTransport>(transport);
    Assert.Equal(IPAddress.Loopback, udp.RemoteAddress);
    Assert.Equal((ushort)1900, udp.RemotePort);
    Assert.False(transport.IsConnected);

    transport.Dispose();
  }

  /// <summary>UDS 配置创建 UDS 客户端传输，套接字路径一致。</summary>
  [Fact]
  public void Create_WithUdsConfig_BuildsUdsClientTransport()
  {
    var config = new UdsConfig { SocketPath = "/tmp/sbmodbus.sock" };

    var transport = TransportFactory.Create(config);

    var uds = Assert.IsType<UdsClientTransport>(transport);
    Assert.Equal("/tmp/sbmodbus.sock", uds.SocketPath);
    Assert.False(transport.IsConnected);

    transport.Dispose();
  }

  /// <summary>命名管道配置创建管道客户端传输，管道名与服务端名一致。</summary>
  [Fact]
  public void Create_WithNamedPipeConfig_BuildsNamedPipeClientTransport()
  {
    var config = new NamedPipeConfig
    {
      PipeName = "sbmodbus-pipe",
      ServerName = "localhost",
      ConnectTimeoutMs = 1500,
      BufferSize = 8192
    };

    var transport = TransportFactory.Create(config);

    var pipe = Assert.IsType<NamedPipeClientTransport>(transport);
    Assert.Equal("sbmodbus-pipe", pipe.PipeName);
    Assert.Equal("localhost", pipe.ServerName);
    Assert.Equal(1500, pipe.ConnectTimeoutMs);
    Assert.Equal(8192, pipe.BufferSize);
    Assert.False(transport.IsConnected);

    transport.Dispose();
  }

  /// <summary>未知的配置类型抛 NotSupportedException。</summary>
  [Fact]
  public void Create_WithUnknownConfigType_ThrowsNotSupported()
  {
    var config = new UnknownTransportConfig();

    Assert.Throws<NotSupportedException>(() => TransportFactory.Create(config));
  }

  /// <summary>TCP 主机为空或端口为 0 抛异常，配置在建连前被挡下。</summary>
  [Theory]
  [InlineData("")]
  [InlineData("  ")]
  public void Create_WithInvalidTcpHost_ThrowsArgument(string host)
  {
    var config = new TcpConfig { Host = host, Port = 1502 };

    Assert.Throws<ArgumentException>(() => TransportFactory.Create(config));
  }

  /// <summary>测试专用的未支持配置类型。</summary>
  private sealed record UnknownTransportConfig : TransportConfig;
}
