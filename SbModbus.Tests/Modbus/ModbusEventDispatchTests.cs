using SbModbus.Protocol.Modbus.ModbusClient;

namespace SbModbus.Tests;

/// <summary>Modbus RTU/TCP 交换循环的事件在传输锁之外按序派发（Sent 先于 Received，仍在 API 返回前完成；慢处理器不持锁）。</summary>
/// <remarks>脚本化传输（in-process），不依赖真实 socket 或串口。</remarks>
[Trait("Kind", "Protocol")]
public class ModbusEventDispatchTests
{
  /// <summary>FC01 读线圈响应帧（RTU）：unit + fc + byteCount + data + CRC16。</summary>
  private static byte[] RtuCoilsResponse(byte unit = 1, byte data = 0xFF)
  {
    var frame = new byte[] { unit, 0x01, 0x01, data };
    var crc = ModbusCrc16.CalculateCrc16(frame);
    return [.. frame, (byte)(crc & 0xFF), (byte)(crc >> 8)];
  }

  /// <summary>FC01 读线圈响应帧（TCP）：回显请求 TID + MBAP + fc + byteCount + data。</summary>
  private static byte[] TcpCoilsResponse(byte[] request, byte unit = 1, byte data = 0xFF)
  {
    // MBAP: tid(2) + protocolId(2) + length(2) + unit(1) + fc(1) + byteCount(1) + data(1)
    return [request[0], request[1], 0x00, 0x00, 0x00, 0x04, unit, 0x01, 0x01, data];
  }

  /// <summary>RTU：命令帧事件先于响应帧事件，且两者都在 API 返回前完成。</summary>
  [Fact]
  public async Task Rtu_事件顺序_命令先于响应且返回前完成()
  {
    var transport = new ScriptedTransport { BinaryReplyFactory = _ => RtuCoilsResponse() };
    using var client = new ModbusRtuClient(transport) { RetryCount = 1, ReadTimeout = 2000, WriteTimeout = 2000 };

    var events = new List<string>();
    client.OnFrameSent += (_, _) => events.Add("sent");
    client.OnFrameReceived += (_, _) => events.Add("recv");

    var data = await client.ReadCoilsAsync(1, 0, 8);

    // 8 个线圈全 ON：Length=8（点数量），逐位为 true。
    CoilBitAssert.Equal(data, true, true, true, true, true, true, true, true);
    Assert.Equal(["sent", "recv"], events);
  }

  /// <summary>TCP：命令帧事件先于响应帧事件，且两者都在 API 返回前完成。</summary>
  [Fact]
  public async Task Tcp_事件顺序_命令先于响应且返回前完成()
  {
    var transport = new ScriptedTransport { BinaryReplyFactory = request => TcpCoilsResponse(request) };
    using var client = new ModbusTcpClient(transport) { RetryCount = 1, ReadTimeout = 2000, WriteTimeout = 2000 };

    var events = new List<string>();
    client.OnFrameSent += (_, _) => events.Add("sent");
    client.OnFrameReceived += (_, _) => events.Add("recv");

    var data = await client.ReadCoilsAsync(1, 0, 8);

    // 8 个线圈全 ON：Length=8（点数量），逐位为 true。
    CoilBitAssert.Equal(data, true, true, true, true, true, true, true, true);
    Assert.Equal(["sent", "recv"], events);
  }

  /// <summary>RTU：慢异步事件处理器不持有传输锁——首个命令的处理器阻塞时，第二个命令仍可完成。</summary>
  [Fact]
  public async Task Rtu_慢异步处理器_不持有传输锁()
  {
    var transport = new ScriptedTransport { BinaryReplyFactory = _ => RtuCoilsResponse() };
    using var client = new ModbusRtuClient(transport) { RetryCount = 1, ReadTimeout = 2000, WriteTimeout = 2000 };

    using var handlerEntered = new ManualResetEventSlim();
    using var releaseHandler = new ManualResetEventSlim();
    var receivedCount = 0;

    client.OnFrameReceivedAsync += async (_, _, _) =>
    {
      // 只让第一个命令的处理器阻塞
      if (Interlocked.Increment(ref receivedCount) == 1)
      {
        handlerEntered.Set();
        await Task.Run(() => releaseHandler.Wait(TimeSpan.FromSeconds(5))).ConfigureAwait(false);
      }
    };

    var first = client.ReadCoilsAsync(1, 0, 8).AsTask();
    Assert.True(handlerEntered.Wait(TimeSpan.FromSeconds(2)));

    // 第一个命令的处理器仍阻塞：事件在传输锁之外派发，第二个命令应能正常完成
    var second = await client.ReadCoilsAsync(1, 0, 8).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
    Assert.Equal(8, second.Length);
    Assert.True(second.Get(0));

    releaseHandler.Set();
    Assert.Equal(8, (await first.WaitAsync(TimeSpan.FromSeconds(2))).Length);
  }
}
