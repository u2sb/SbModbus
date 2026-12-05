using System.Threading.Channels;

namespace SbModbus.Tests;

/// <summary>
///   Unix Domain Socket 传输测试（<see cref="UdsClientTransport" /> + 内建 UDS 会话服务器 / <see cref="UdsTransportServer" />）。
///   覆盖：连接后收发往返、套接字不存在时返回 false，以及经 <see cref="TransportServer" /> 的 Modbus 帧路由。
/// </summary>
/// <remarks>仅在 Unix 平台执行：Windows 的 AF_UNIX 收发时序不稳，往返用例偶发超时。</remarks>
[Collection(NetworkSerialCollection.Name)]
[Trait(TestTraits.Kind, TestTraits.Kinds.Network)]
[Trait(TestTraits.IoKind, TestTraits.Ios.Socket)]
public class UdsTransportTests
{
  public UdsTransportTests()
  {
    if (OperatingSystem.IsWindows())
    {
      Assert.Skip("UDS 仅在 Unix 平台验证：Windows 的 AF_UNIX 接收时序不稳，收发往返偶发超时。");
    }
  }

  // 短路径：Unix 域套接字路径上限 108 字符（深 TEMP/artifacts 隔离路径会超限）
  private static string NewSocketPath() => TransportTestSupport.NewShortSocketPath();

  [NetworkFact]
  public async Task UdsClientTransport_ConnectAsync_SendReceive_RoundTrip()
  {
    var path = NewSocketPath();
    using var server = new UdsSessionServer(path);
    var received = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
    server.OnSessionConnected += session =>
      session.OnDataReceived += (_, e) => received.TrySetResult(TransportTestSupport.Flatten(e.Data));
    await server.StartAsync(CancellationToken.None);

    var transport = new UdsClientTransport { SocketPath = path };
    transport.Init();

    try
    {
      Assert.True(await transport.ConnectAsync());
      Assert.True(transport.IsConnected);
      Assert.Equal($"UDS:{path}", transport.GetTransportInfo());

      await transport.WriteAsync(new byte[] { 0x01, 0x02, 0x03 });

      var data = await received.Task.WaitAsync(TimeSpan.FromSeconds(3));
      Assert.Equal(new byte[] { 0x01, 0x02, 0x03 }, data);
    }
    finally
    {
      transport.Dispose();
    }
  }

  [NetworkFact]
  public async Task UdsClientTransport_ConnectAsync_MissingSocket_ReturnsFalse()
  {
    var transport = new UdsClientTransport
    {
      SocketPath = NewSocketPath() // 无监听者
    };
    transport.Init();

    try
    {
      Assert.False(await transport.ConnectAsync());
      Assert.False(transport.IsConnected);
    }
    finally
    {
      transport.Dispose();
    }
  }

  [NetworkFact]
  public async Task UdsTransportServer_RegisteredStation_ReceivesFrame()
  {
    var path = NewSocketPath();
    using var server = new UdsTransportServer(path);
    var channel = Channel.CreateUnbounded<ModbusFrameMessage>();
    server.RegisterStation(1, channel.Writer);

    await server.StartAsync(CancellationToken.None);
    Assert.True(server.IsListening);

    var client = new UdsClientTransport { SocketPath = path };
    client.Init();

    try
    {
      Assert.True(await client.ConnectAsync());

      // 客户端发一帧合法的读保持寄存器请求（MBAP + PDU）
      byte[] frame = [0x00, 0x01, 0x00, 0x00, 0x00, 0x06, 0x01, 0x03, 0x00, 0x00, 0x00, 0x01];
      await client.WriteAsync(frame);

      using var cts = new CancellationTokenSource(3000);
      var message = await channel.Reader.ReadAsync(cts.Token);

      Assert.Equal(1, message.UnitId);
      Assert.Equal(ModbusFunctionCode.ReadHoldingRegisters, message.FunctionCode);
      Assert.Equal(1, server.SessionCount);
    }
    finally
    {
      client.Dispose();
    }
  }

  [NetworkFact]
  public async Task TransportServer_WithUdsClient_RegisteredStation_ReceivesFrame()
  {
    var path = NewSocketPath();
    using var server = new UdsSessionServer(path);
    ITransport? session = null;
    server.OnSessionConnected += s => session = s;
    await server.StartAsync(CancellationToken.None);

    using var transportServer = new TransportServer(
      new UdsClientTransport { SocketPath = path },
      FrameParser.TryParseTcp);
    var channel = Channel.CreateUnbounded<ModbusFrameMessage>();
    transportServer.RegisterStation(1, channel.Writer);

    transportServer.Start();
    Assert.True(transportServer.IsListening);

    // 有界等待会话建立（TestWait 条件轮询）
    await TestWait.WaitUntilAsync(() => session is not null);

    // 服务端发一帧合法的读保持寄存器请求（MBAP + PDU）
    byte[] frame = [0x00, 0x01, 0x00, 0x00, 0x00, 0x06, 0x01, 0x03, 0x00, 0x00, 0x00, 0x01];
    using (var locked = await session!.LockAsync())
    {
      await locked.WriteAsync(frame);
    }

    using var cts = new CancellationTokenSource(3000);
    var message = await channel.Reader.ReadAsync(cts.Token);

    Assert.Equal(1, message.UnitId);
    Assert.Equal(ModbusFunctionCode.ReadHoldingRegisters, message.FunctionCode);
  }
}
