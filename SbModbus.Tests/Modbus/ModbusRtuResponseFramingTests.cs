namespace SbModbus.Tests;

/// <summary>RTU 读响应按设备自报字节数定长、超量按真实长度返回与数据不足校验。</summary>
/// <remarks>
///   现场串口服务器对任意请求数量都固定返回 4 个寄存器（13 字节帧）：旧实现按请求数量取定长，
///   请求 1~3 个寄存器会误报 <c>CRC16 check error</c>，请求多于 4 个则一直等不到剩余字节而超时。
///   本测试用脚本化传输固化“按响应字节数定长 + 数据区按真实长度返回 + 不足时明确报错”的行为，
///   并覆盖超长帧按字节分片到达时的拼接。
/// </remarks>
[Trait("Kind", "Protocol")]
public sealed class ModbusRtuResponseFramingTests
{
  /// <summary>现场设备固定返回的 4 寄存器帧（PV / SV / 输出 / 状态）。</summary>
  private static readonly byte[] FixedFourRegisterFrame =
    BuildReadResponse(1, [0x27EA, 0x0000, 0x5100, 0x0000]);

  /// <summary>构造 FC03 读响应帧（含 CRC）。</summary>
  private static byte[] BuildReadResponse(byte unitId, ushort[] registers)
  {
    var frame = new byte[3 + registers.Length * 2 + 2];
    frame[0] = unitId;
    frame[1] = (byte)ModbusFunctionCode.ReadHoldingRegisters;
    frame[2] = (byte)(registers.Length * 2);

    for (var i = 0; i < registers.Length; i++)
    {
      frame[3 + i * 2] = (byte)(registers[i] >> 8);
      frame[4 + i * 2] = (byte)registers[i];
    }

    var crc = ModbusCrc16.CalculateCrc16(frame.AsSpan(0, frame.Length - 2));
    frame[^2] = (byte)crc;
    frame[^1] = (byte)(crc >> 8);
    return frame;
  }

  private static ModbusRtuClient CreateClient(ITransport transport) => new(transport)
  {
    RetryCount = 1,
    ReadTimeout = 500,
    WriteTimeout = 1000
  };

  /// <summary>设备返回多于请求的寄存器（固定 4 寄存器块）时，按设备自报长度返回全部数据，不误报 CRC 错误。</summary>
  [Fact]
  public async Task Rtu_设备返回多余寄存器_按真实长度返回()
  {
    var transport = new ScriptedTransport { BinaryReplyFactory = _ => FixedFourRegisterFrame };
    using var client = CreateClient(transport);

    var data = await client.ReadHoldingRegistersAsync(1, 0, 1);

    Assert.Equal(new byte[] { 0x27, 0xEA, 0x00, 0x00, 0x51, 0x00, 0x00, 0x00 }, data.ToArray());
    Assert.Equal(1, transport.WriteCount);
  }

  /// <summary>请求多个寄存器时同样按设备自报长度返回全部数据（不被请求数量裁剪）。</summary>
  [Fact]
  public async Task Rtu_设备返回多余寄存器_多寄存器读按真实长度返回()
  {
    var transport = new ScriptedTransport { BinaryReplyFactory = _ => FixedFourRegisterFrame };
    using var client = CreateClient(transport);

    var data = await client.ReadHoldingRegistersAsync(1, 0, 2);

    Assert.Equal(new byte[] { 0x27, 0xEA, 0x00, 0x00, 0x51, 0x00, 0x00, 0x00 }, data.ToArray());
  }

  /// <summary>设备返回的数据少于请求数量时，立即抛出明确的字节数不足异常（而不是按请求长度等到超时）。</summary>
  [Fact]
  public async Task Rtu_设备返回数据少于请求_明确报错而非超时()
  {
    var transport = new ScriptedTransport { BinaryReplyFactory = _ => FixedFourRegisterFrame };
    using var client = CreateClient(transport);

    var ex = await Assert.ThrowsAsync<ModbusException>(
      () => client.ReadHoldingRegistersAsync(1, 0, 10).AsTask());

    Assert.Contains("shorter than requested", ex.Message);
    Assert.Equal(1, transport.WriteCount);
  }

  /// <summary>超长响应按 1 字节分片到达时仍能按字节数拼接完整帧并按真实长度返回。</summary>
  [Fact]
  public async Task Rtu_超长响应分片到达_拼接后按真实长度返回()
  {
    var transport = new FragmentedReplyTransport(FixedFourRegisterFrame, chunkSize: 1, delayMs: 2);
    using var client = CreateClient(transport);

    var data = await client.ReadHoldingRegistersAsync(1, 0, 1);

    Assert.Equal(new byte[] { 0x27, 0xEA, 0x00, 0x00, 0x51, 0x00, 0x00, 0x00 }, data.ToArray());
  }

  /// <summary>按固定块大小分片回放的传输：模拟串口服务器把一帧拆成多个 TCP 段。</summary>
  private sealed class FragmentedReplyTransport(byte[] reply, int chunkSize, int delayMs) : BaseTransport
  {
    /// <inheritdoc />
    public override bool IsConnected => true;

    /// <inheritdoc />
    public override void Init()
    {
    }

    /// <inheritdoc />
    protected override ValueTask<bool> ConnectCoreAsync(CancellationToken ct) => ValueTask.FromResult(true);

    /// <inheritdoc />
    protected override ValueTask DisconnectCoreAsync(CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    protected override ValueTask<bool> ReconnectCoreAsync(CancellationToken ct) => ValueTask.FromResult(true);

    /// <inheritdoc />
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
    {
      _ = Task.Run(async () =>
      {
        for (var offset = 0; offset < reply.Length; offset += chunkSize)
        {
          var length = Math.Min(chunkSize, reply.Length - offset);
          ReceiveData(reply.AsSpan(offset, length));

          if (delayMs > 0)
          {
            await Task.Delay(delayMs).ConfigureAwait(false);
          }
        }
      }, CancellationToken.None);

      return ValueTask.CompletedTask;
    }
  }
}
