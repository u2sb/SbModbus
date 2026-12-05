namespace SbModbus.Tests;

/// <summary>读响应按设备自报长度返回：请求数量只作为期望值，实际长度以响应帧（MBAP 长度 / RTU 字节数）为准。</summary>
/// <remarks>
///   旧实现按请求数量定长：设备返回多于请求的数据时，多余字节要么被丢掉、要么被算进校验。
///   现行为：读到能判定长度的头部后，按帧内声明长度读完整帧，数据区按真实长度返回，
///   并在 <see cref="ModbusResponse" /> 上记录真实字节数与寄存器数量。
/// </remarks>
[Trait("Kind", "Protocol")]
public sealed class ModbusDynamicResponseLengthTests
{
  /// <summary>设备固定返回的 4 个寄存器（PV / SV / 输出 / 状态）。</summary>
  private static readonly ushort[] FourRegisters = [0x27EA, 0x0000, 0x5100, 0x0000];

  /// <summary>构造 FC03 读响应的 TCP 帧（MBAP 长度与 byteCount 均按真实数据填写）。</summary>
  private static byte[] BuildTcpReadResponse(byte[] request, ushort[] registers)
  {
    var dataLength = registers.Length * 2;
    var mbapLength = 1 + 1 + 1 + dataLength; // unit + fc + byteCount + data
    var frame = new byte[6 + mbapLength];
    frame[0] = request[0];
    frame[1] = request[1];
    frame[4] = (byte)(mbapLength >> 8);
    frame[5] = (byte)mbapLength;
    frame[6] = request[6];
    frame[7] = (byte)ModbusFunctionCode.ReadHoldingRegisters;
    frame[8] = (byte)dataLength;
    WriteRegisters(frame.AsSpan(9), registers);
    return frame;
  }

  /// <summary>构造 FC03 读响应的 RTU 帧（含 CRC）。</summary>
  private static byte[] BuildRtuReadResponse(byte unitId, ushort[] registers)
  {
    var frame = new byte[3 + registers.Length * 2 + 2];
    frame[0] = unitId;
    frame[1] = (byte)ModbusFunctionCode.ReadHoldingRegisters;
    frame[2] = (byte)(registers.Length * 2);
    WriteRegisters(frame.AsSpan(3), registers);

    var crc = ModbusCrc16.CalculateCrc16(frame.AsSpan(0, frame.Length - 2));
    frame[^2] = (byte)crc;
    frame[^1] = (byte)(crc >> 8);
    return frame;
  }

  private static void WriteRegisters(Span<byte> destination, ushort[] registers)
  {
    for (var i = 0; i < registers.Length; i++)
    {
      destination[i * 2] = (byte)(registers[i] >> 8);
      destination[(i * 2) + 1] = (byte)registers[i];
    }
  }

  /// <summary>TCP：设备返回 4 个寄存器而请求 1 个时，按 MBAP 声明的长度读满并返回全部数据。</summary>
  [Fact]
  public async Task Tcp_设备返回多于请求_按真实长度返回并记录数量()
  {
    var transport = new ScriptedTransport
    {
      BinaryReplyFactory = request => BuildTcpReadResponse(request, FourRegisters)
    };

    using var client = new ModbusTcpClient(transport) { RetryCount = 1, ReadTimeout = 2000, WriteTimeout = 2000 };
    var request = ModbusRequest.CreateReadHoldingRegisters(0, 1, 1);

    ModbusResponse response;
    await using (var locked = await request.LockAsync())
    {
      response = await locked.SendAsync(client);
    }

    Assert.True(response.IsSucceed, response.Message);
    Assert.Equal(1, response.Quantity);
    Assert.Equal(8, response.ReceivedByteCount);
    Assert.Equal(4, response.ReceivedQuantity);
    Assert.Equal("27EA000051000000", Convert.ToHexString(response.Data));
  }

  /// <summary>RTU：设备返回 4 个寄存器而请求 2 个时，按设备自报字节数读满并返回全部数据。</summary>
  [Fact]
  public async Task Rtu_设备返回多于请求_按真实长度返回并记录数量()
  {
    var rtuFrame = BuildRtuReadResponse(1, FourRegisters);
    var transport = new ScriptedTransport { BinaryReplyFactory = _ => rtuFrame };

    using var client = new ModbusRtuClient(transport) { RetryCount = 1, ReadTimeout = 500, WriteTimeout = 1000 };
    var request = ModbusRequest.CreateReadHoldingRegisters(0, 2, 1);

    ModbusResponse response;
    await using (var locked = await request.LockAsync())
    {
      response = await locked.SendAsync(client);
    }

    Assert.True(response.IsSucceed, response.Message);
    Assert.Equal(2, response.Quantity);
    Assert.Equal(8, response.ReceivedByteCount);
    Assert.Equal(4, response.ReceivedQuantity);
    Assert.Equal("27EA000051000000", Convert.ToHexString(response.Data));
  }
}
