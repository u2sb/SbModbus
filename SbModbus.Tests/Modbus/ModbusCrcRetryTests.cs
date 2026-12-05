using SbModbus.Protocol.Modbus.ModbusClient;
using SbModbus.Transports.Utils.Checks;

namespace SbModbus.Tests;

/// <summary>RTU CRC 校验失败的可重试语义。</summary>
/// <remarks><c>RetryOnCrcError</c> 默认关闭（校验失败立即抛出）；开启后在 <c>RetryCount</c> 内自动重发。脚本化传输 <see cref="ScriptedTransport" />（in-process），不依赖真实串口或 socket。</remarks>
[Trait("Kind", "Protocol")]
public class ModbusCrcRetryTests
{
  /// <summary>
  ///   脚本化 RTU 传输：第 n 次 WriteAsync 时投喂预设的响应帧（模拟设备回复）。
  /// </summary>
  private sealed class ScriptedRtuTransport : BaseTransport
  {
    private readonly Func<int, byte[]?> _feedOnWrite;
    private int _writeCount;

    public ScriptedRtuTransport(Func<int, byte[]?> feedOnWrite) => _feedOnWrite = feedOnWrite;

    public int WriteCount => Volatile.Read(ref _writeCount);

    public override bool IsConnected => true;

    public override void Init()
    {
    }

    protected override ValueTask<bool> ConnectCoreAsync(CancellationToken ct) => ValueTask.FromResult(true);

    protected override ValueTask DisconnectCoreAsync(CancellationToken ct) => ValueTask.CompletedTask;

    protected override ValueTask<bool> ReconnectCoreAsync(CancellationToken ct) => ValueTask.FromResult(true);

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
    {
      var n = Interlocked.Increment(ref _writeCount);
      var response = _feedOnWrite(n);
      if (response is not null)
      {
        ReceiveData(response);
      }

      return ValueTask.CompletedTask;
    }
  }

  /// <summary>构造 RTU 读保持寄存器（unit=1, addr=0, 1 个寄存器）的响应帧，payload = 0x1234。</summary>
  private static byte[] BuildRegisterResponse(bool corruptCrc)
  {
    // 从站(1) + 功能码(03) + 字节数(2) + 数据(12 34) + CRC(2)
    var frame = new byte[] { 0x01, 0x03, 0x02, 0x12, 0x34, 0x00, 0x00 };
    var crc = ModbusCrc16.CalculateCrc16(frame.AsSpan(0, 5));
    frame[5] = (byte)crc;
    frame[6] = (byte)(crc >> 8);

    if (corruptCrc)
    {
      frame[6] ^= 0xFF; // 破坏 CRC 高字节
    }

    return frame;
  }

  [Fact]
  public async Task Rtu_CrcError_RetryDisabled_ThrowsImmediately()
  {
    // 默认行为：CRC 失败立即抛出，不重试（单次写入）
    var transport = new ScriptedRtuTransport(_ => BuildRegisterResponse(corruptCrc: true));
    using var client = new ModbusRtuClient(transport);

    var ex = await Record.ExceptionAsync(() => client.ReadHoldingRegistersAsync(1, 0, 1).AsTask());

    var modbusEx = Assert.IsType<ModbusException>(ex);
    Assert.True(modbusEx.IsRetryable);
    Assert.Equal("CRC16 check error", modbusEx.Message);
    Assert.Equal(1, transport.WriteCount);
  }

  [Fact]
  public async Task Rtu_CrcError_RetryEnabled_RetriesAndSucceeds()
  {
    // 开启重试：第 1 次坏 CRC 则重发，第 2 次好帧则成功
    var transport = new ScriptedRtuTransport(n => n == 1
      ? BuildRegisterResponse(corruptCrc: true)
      : BuildRegisterResponse(corruptCrc: false));
    using var client = new ModbusRtuClient(transport) { RetryOnCrcError = true };

    var result = await client.ReadHoldingRegistersAsync(1, 0, 1);

    Assert.Equal(2, transport.WriteCount);
    Assert.Equal(new byte[] { 0x12, 0x34 }, result.ToArray());
  }

  [Fact]
  public async Task Rtu_CrcError_RetryEnabled_AllAttemptsFail_Throws()
  {
    // 全部尝试都坏 CRC：重试耗尽后抛出（写入次数 = RetryCount）
    var transport = new ScriptedRtuTransport(_ => BuildRegisterResponse(corruptCrc: true));
    using var client = new ModbusRtuClient(transport) { RetryOnCrcError = true, RetryCount = 3 };

    var ex = await Record.ExceptionAsync(() => client.ReadHoldingRegistersAsync(1, 0, 1).AsTask());

    Assert.IsType<ModbusException>(ex);
    Assert.Equal(3, transport.WriteCount);
  }
}
