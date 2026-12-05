namespace SbModbus.Tests;

/// <summary>Modbus RTU 交换循环接入 internal <c>BusExchangeEngine</c> 后公共行为保持测试。</summary>
/// <remarks>覆盖：黄金请求帧字节不变；异常响应帧（5B）动态缩短后按异常码抛 <see cref="ModbusException" />；CRC 可重试开关下每次尝试各派发一次 Sent、成功后派发 Received。脚本化传输（in-process），不依赖真实 socket 或串口。</remarks>
[Trait("Kind", "Protocol")]
public sealed class ModbusRtuEngineMigrationTests
{
  /// <summary>构造 RTU 异常响应帧（5 字节：地址 + FC|0x80 + 异常码 + CRC16 小端）。</summary>
  private static byte[] RtuExceptionFrame(byte unitId, ModbusFunctionCode functionCode, ModbusExceptionCode code)
  {
    byte[] payload = [unitId, (byte)((byte)functionCode | 0x80), (byte)code];
    var crc = ModbusCrc16.CalculateCrc16(payload);

    return [..payload, (byte)crc, (byte)(crc >> 8)];
  }

  /// <summary>引擎路径仍按旧规则构造 RTU 请求帧（与黄金帧一致），并解析正常响应。</summary>
  [Fact]
  public async Task Rtu_引擎路径_请求帧字节与响应解析保持()
  {
    var transport = new ScriptedTransport
    {
      BinaryReplyFactory = _ => GoldenFrames.ModbusRtuReadHoldingRegistersResponse(1, 0x1234)
    };
    using var client = new ModbusRtuClient(transport)
    {
      RetryCount = 1,
      ReadTimeout = 500,
      WriteTimeout = 1000
    };

    var data = await client.ReadHoldingRegistersAsync(1, 0, 1);

    Assert.Equal(new byte[] { 0x12, 0x34 }, data.ToArray());
    Assert.Single(transport.WrittenBytes);
    Assert.Equal(
      Convert.ToHexString(GoldenFrames.ModbusRtuReadHoldingRegisters(1, 0, 1)),
      Convert.ToHexString(transport.WrittenBytes[0]));
  }

  /// <summary>异常响应帧（期望 7B、实际 5B）由引擎动态缩短，按异常码抛 <see cref="ModbusException" />。</summary>
  [Fact]
  public async Task Rtu_异常响应帧_动态缩短并抛ModbusException()
  {
    var transport = new ScriptedTransport
    {
      BinaryReplyFactory = _ =>
        RtuExceptionFrame(1, ModbusFunctionCode.ReadHoldingRegisters, ModbusExceptionCode.IllegalDataAddress)
    };
    using var client = new ModbusRtuClient(transport)
    {
      RetryCount = 1,
      ReadTimeout = 500,
      WriteTimeout = 1000
    };

    var ex = await Assert.ThrowsAsync<ModbusException>(() => client.ReadHoldingRegistersAsync(1, 0, 1).AsTask());

    Assert.Equal(ModbusExceptionCode.IllegalDataAddress, ex.ExceptionCode);
    Assert.Equal(1, transport.WriteCount);
  }

  /// <summary>CRC 失败可重试：每次成功写出各派发一次 Sent（锁外、按序），成功后派发 Received。</summary>
  [Fact]
  public async Task Rtu_CRC重试_每次尝试派发Sent_成功后派发Received()
  {
    var good = GoldenFrames.ModbusRtuReadHoldingRegistersResponse(1, 0x1234);
    var bad = (byte[])good.Clone();
    bad[^1] ^= 0xFF; // 破坏 CRC 高字节
    var writes = 0;

    var transport = new ScriptedTransport
    {
      BinaryReplyFactory = _ => Interlocked.Increment(ref writes) == 1 ? bad : good
    };
    using var client = new ModbusRtuClient(transport)
    {
      RetryCount = 2,
      RetryOnCrcError = true,
      ReadTimeout = 500,
      WriteTimeout = 1000
    };

    var events = new List<string>();
    client.OnFrameSent += (_, _) => events.Add("sent");
    client.OnFrameReceived += (_, _) => events.Add("recv");

    var data = await client.ReadHoldingRegistersAsync(1, 0, 1);

    Assert.Equal(new byte[] { 0x12, 0x34 }, data.ToArray());
    Assert.Equal(["sent", "sent", "recv"], events);
    Assert.Equal(2, transport.WriteCount);
  }
}
