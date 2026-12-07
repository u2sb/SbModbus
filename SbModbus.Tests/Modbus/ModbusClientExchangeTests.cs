using SbModbus.Protocol.Modbus.ModbusClient;
using SbModbus.Transports;

namespace SbModbus.Tests;

/// <summary>客户端交换行为：RetryCount 的尝试次数语义，以及共享传输时读超时对等锁的约束。</summary>
[Trait("Kind", "Protocol")]
public class ModbusClientExchangeTests
{
  /// <summary>FC03 读 1 个保持寄存器（值 0x1234）的应答帧，回显请求 TID 与单元标识。</summary>
  private static byte[] HoldingRegistersResponse(byte[] request) =>
    [request[0], request[1], 0x00, 0x00, 0x00, 0x05, request[6], 0x03, 0x02, 0x12, 0x34];

  /// <summary>RetryCount = 0 表示不重试（仍要发一次），不能一个字节都不发就抛异常。</summary>
  [Fact]
  public async Task RetryCountZero_SendsOnceInsteadOfSkipping()
  {
    var transport = new ScriptedTransport { BinaryReplyFactory = HoldingRegistersResponse };
    using var client = new ModbusTcpClient(transport) { RetryCount = 0, ReadTimeout = 500, WriteTimeout = 500 };

    var data = await client.ReadHoldingRegistersAsync(1, 0, 1).AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    Assert.Equal(new byte[] { 0x12, 0x34 }, data.ToArray());
    Assert.Equal(1, transport.WriteCount);
  }

  /// <summary>共享传输被其他使用者占锁时，ReadTimeout 也必须约束等待传输锁的时间，并以上述超时消息结束。</summary>
  [Fact]
  public async Task ReadTimeout_CoversWaitingForTransportLock()
  {
    var transport = new ScriptedTransport { BinaryReplyFactory = HoldingRegistersResponse };
    ITransport accessor = transport;
    using var holdCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    using var held = await accessor.LockAsync(holdCts.Token);

    using var client = new ModbusTcpClient(transport) { RetryCount = 1, ReadTimeout = 100, WriteTimeout = 500 };

    var ex = await Assert.ThrowsAsync<ModbusException>(
      () => client.ReadHoldingRegistersAsync(1, 0, 1).AsTask().WaitAsync(TimeSpan.FromSeconds(3)));

    Assert.Contains("transport lock", ex.Message, StringComparison.OrdinalIgnoreCase);
    Assert.Equal(0, transport.WriteCount);
  }
}
