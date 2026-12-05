using System.Net.Sockets;
using System.Threading.Channels;

namespace SbModbus.Tests;

/// <summary>统一接收模型：接收常开，无需自动或手动接收配置。TCP 服务器默认选项即可路由；TCP 客户端未设选项且无事件订阅时，字节仍进入环形缓冲供 <c>ReadAsync</c> 消费。</summary>
[Collection(NetworkSerialCollection.Name)]
[Trait(TestTraits.Kind, TestTraits.Kinds.Network)]
[Trait(TestTraits.IoKind, TestTraits.Ios.Socket)]
public class ReceiveAlwaysOnTests
{
  [NetworkFact]
  public async Task TcpTransportServer_RoutesFrames_WithDefaultOptions()
  {
    using var server = new TcpTransportServer(0);
    var channel = Channel.CreateUnbounded<ModbusFrameMessage>();
    server.RegisterStation(1, channel.Writer);
    await server.StartAsync();

    using var client = new TcpClient();
    await client.ConnectAsync(IPAddress.Loopback, server.LocalEndPoint!.Port);

    // 合法 MBAP 读保持寄存器请求
    byte[] frame = [0x00, 0x01, 0x00, 0x00, 0x00, 0x06, 0x01, 0x03, 0x00, 0x00, 0x00, 0x01];
    await client.GetStream().WriteAsync(frame);

    using var cts = new CancellationTokenSource(3000);
    var message = await channel.Reader.ReadAsync(cts.Token);

    Assert.Equal(1, message.UnitId);
    Assert.Equal(ModbusFunctionCode.ReadHoldingRegisters, message.FunctionCode);
  }

  [NetworkFact]
  public async Task TcpClientTransport_BuffersBytes_WithoutConsumer()
  {
    // 回环夹具绑定端口 0 并持有 listener；客户端传输连接后，对端发送 3 字节
    await using var fixture = await LoopbackServerFixture.StartAsync();

    var transport = new TcpClientTransport
    {
      RemoteAddress = IPAddress.Loopback,
      RemotePort = (ushort)fixture.Port
    };
    transport.Init();

    try
    {
      Assert.True(await transport.ConnectAsync());

      using var peer = await fixture.AcceptClientAsync();
      await peer.GetStream().WriteAsync(new byte[] { 0xAA, 0xBB, 0xCC });

      var buffer = new byte[8];
      var n = await transport.ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(3));

      Assert.Equal(3, n);
      Assert.Equal(new byte[] { 0xAA, 0xBB, 0xCC }, buffer[..n]);
    }
    finally
    {
      transport.Dispose();
    }
  }
}

/// <summary>
///   TCP 客户端选项的可选性结构守护（纯内存构造，不建立连接）。
/// </summary>
[Trait(TestTraits.Kind, TestTraits.Kinds.Unit)]
public class TcpClientTransportOptionsTests
{
  [Fact]
  public void TcpClientTransport_OptionsAreOptional()
  {
    // 结构守护：客户端选项是内部构造的，未设置也应是未连接状态（接收常开，无需额外开关）
    var transport = new TcpClientTransport { RemoteAddress = IPAddress.Loopback, RemotePort = 1 };
    transport.Init();

    try
    {
      Assert.False(transport.IsConnected);
      Assert.Equal(TransportState.Disconnected, transport.State);
    }
    finally
    {
      transport.Dispose();
    }
  }
}
