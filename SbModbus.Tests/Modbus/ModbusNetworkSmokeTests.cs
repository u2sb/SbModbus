using System.Net.Sockets;

namespace SbModbus.Tests;

/// <summary>Modbus 真实 loopback 冒烟（Kind=Network，仅 2 个测试）。</summary>
/// <remarks>保留的最小真实 socket 覆盖：真实 TcpClientTransport 与真实 TCP loopback 对端，验证 Modbus TCP / RTU 客户端的基本收发。对端统一用 <see cref="LoopbackServerFixture" />，集合 <c>NetworkSerial</c> 串行执行。</remarks>
[Collection(NetworkSerialCollection.Name)]
[Trait("Kind", "Network")]
[Trait("IO", "Socket")]
public sealed class ModbusNetworkSmokeTests
{
  /// <summary>真实 loopback 冒烟：Modbus TCP 客户端经真实 socket 读保持寄存器。</summary>
  [NetworkFact]
  public async Task Tcp_真实Loopback_读保持寄存器_冒烟()
  {
    await using var loopback = await LoopbackServerFixture.StartAsync();
    // 对端脚本的超时边界（5s）：确保后台 accept/read 也不会无限等待。
    using var serverCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

    var serverTask = Task.Run(async () =>
    {
      using var peer = await loopback.AcceptClientAsync(ct: serverCts.Token);
      var stream = peer.GetStream();

      // 读 MBAP 头（tid2 + proto2 + length2，length 含 unitId）与 PDU
      var header = new byte[6];
      await ReadExactlyAsync(stream, header, serverCts.Token);
      var pduLength = (header[4] << 8) | header[5];
      var pdu = new byte[pduLength];
      await ReadExactlyAsync(stream, pdu, serverCts.Token);

      // 正常响应：读 1 个保持寄存器 = 0x1234（11 字节）
      var response = new byte[11];
      response[0] = header[0]; // 回显 TID 两个字节
      response[1] = header[1];
      response[4] = 0x00;
      response[5] = 0x05; // MBAP 长度 = unit + FC + byteCount + data(2)
      response[6] = pdu[0]; // 回显 unit
      response[7] = 0x03; // FC03
      response[8] = 0x02; // byteCount
      response[9] = 0x12;
      response[10] = 0x34;
      await stream.WriteAsync(response, serverCts.Token);
    });

    var transport = new TcpClientTransport
    {
      RemoteAddress = IPAddress.Loopback,
      RemotePort = (ushort)loopback.Port,
      ReadTimeout = 2000,
      WriteTimeout = 2000
    };
    transport.Init();

    try
    {
      await TestWait.WaitAsync(transport.ConnectAsync().AsTask());
      using var client = new ModbusTcpClient(transport) { RetryCount = 1, ReadTimeout = 2000, WriteTimeout = 2000 };

      var result = await TestWait.WaitAsync(client.ReadHoldingRegistersAsync(1, 0, 1).AsTask());

      Assert.Equal(2, result.Length);
      Assert.Equal((byte)0x12, result.Span[0]);
      Assert.Equal((byte)0x34, result.Span[1]);
    }
    finally
    {
      transport.Dispose();
      serverCts.Cancel();
      await ObserveQuietlyAsync(serverTask);
    }
  }

  /// <summary>真实 loopback 冒烟：Modbus RTU-over-TCP 客户端经真实 socket 读保持寄存器。</summary>
  [NetworkFact]
  public async Task Rtu_真实Loopback_读保持寄存器_冒烟()
  {
    await using var loopback = await LoopbackServerFixture.StartAsync();
    // 对端脚本的超时边界（5s）：确保后台 accept/read 也不会无限等待。
    using var serverCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

    var serverTask = Task.Run(async () =>
    {
      using var peer = await loopback.AcceptClientAsync(ct: serverCts.Token);
      var stream = peer.GetStream();

      // RTU 读保持寄存器请求固定 8 字节：unit + FC03 + addr2 + qty2 + CRC2
      var request = new byte[8];
      await ReadExactlyAsync(stream, request, serverCts.Token);

      // 正常响应：unit + FC03 + byteCount(2) + 0x1234 + CRC16（黄金帧夹具）
      var response = GoldenFrames.ModbusRtuReadHoldingRegistersResponse(1, 0x1234);
      await stream.WriteAsync(response, serverCts.Token);
    });

    var transport = new TcpClientTransport
    {
      RemoteAddress = IPAddress.Loopback,
      RemotePort = (ushort)loopback.Port,
      ReadTimeout = 2000,
      WriteTimeout = 2000
    };
    transport.Init();

    try
    {
      await TestWait.WaitAsync(transport.ConnectAsync().AsTask());
      using var client = new ModbusRtuClient(transport) { RetryCount = 1, ReadTimeout = 2000, WriteTimeout = 2000 };

      var result = await TestWait.WaitAsync(client.ReadHoldingRegistersAsync(1, 0, 1).AsTask());

      Assert.Equal(2, result.Length);
      Assert.Equal((byte)0x12, result.Span[0]);
      Assert.Equal((byte)0x34, result.Span[1]);
    }
    finally
    {
      transport.Dispose();
      serverCts.Cancel();
      await ObserveQuietlyAsync(serverTask);
    }
  }

  /// <summary>从流读取恰好 <paramref name="buffer" /> 长度（调用方提供有界取消）。</summary>
  private static async Task ReadExactlyAsync(NetworkStream stream, byte[] buffer, CancellationToken ct)
  {
    var read = 0;
    while (read < buffer.Length)
    {
      var n = await stream.ReadAsync(buffer.AsMemory(read), ct);
      if (n == 0)
      {
        throw new EndOfStreamException("对端在帧完整接收前关闭了连接。");
      }

      read += n;
    }
  }

  /// <summary>等待对端脚本退出：主校验已有界，此处清理同样有界，不掩盖失败。</summary>
  private static async Task ObserveQuietlyAsync(Task task)
  {
    try
    {
      await TestWait.WaitAsync(task);
    }
    catch (Exception)
    {
      // 对端脚本提前退出或取消不影响主校验（主校验已用 TestWait 有界完成）
    }
  }
}
