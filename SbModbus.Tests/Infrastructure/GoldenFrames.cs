namespace SbModbus.Tests;

/// <summary>
///   黄金帧夹具：Modbus 的规范线上字节与固定响应帧（BestLib GoldenFrames 的 Modbus 子集；
///   SBI / MT-SICS / xBPI / Bestbus 部分不在 SbModbus 范围内，随协议一起裁去）。
/// </summary>
/// <remarks>
/// 供协议测试复用，避免各测试重复手写帧；帧格式取自仓库现有帧样本，不引入新协议假设。
/// </remarks>
internal static class GoldenFrames
{
  // ── Modbus RTU：unit + PDU + CRC16（低字节在前）──

  /// <summary>构造 Modbus RTU 读保持寄存器请求（FC03）。</summary>
  public static byte[] ModbusRtuReadHoldingRegisters(byte unitId = 1, ushort startingAddress = 0, ushort quantity = 1)
  {
    byte[] pdu =
    [
      unitId,
      (byte)ModbusFunctionCode.ReadHoldingRegisters,
      (byte)(startingAddress >> 8), (byte)startingAddress,
      (byte)(quantity >> 8), (byte)quantity
    ];
    var crc = ModbusCrc16.CalculateCrc16(pdu);
    return [..pdu, (byte)crc, (byte)(crc >> 8)];
  }

  /// <summary>构造 Modbus RTU 读保持寄存器应答（FC03，单寄存器，值 0x1234）。</summary>
  public static byte[] ModbusRtuReadHoldingRegistersResponse(byte unitId = 1, ushort value = 0x1234)
  {
    byte[] pdu = [unitId, (byte)ModbusFunctionCode.ReadHoldingRegisters, 0x02, (byte)(value >> 8), (byte)value];
    var crc = ModbusCrc16.CalculateCrc16(pdu);
    return [..pdu, (byte)crc, (byte)(crc >> 8)];
  }

  /// <summary>构造 Modbus TCP 帧（MBAP 头 + PDU；TID 小端，长度=unit+PDU 字节数）。</summary>
  public static byte[] ModbusTcpFrame(ushort tid, byte unitId, ReadOnlySpan<byte> pdu)
  {
    var length = pdu.Length + 1;
    var frame = new byte[7 + pdu.Length];
    frame[0] = (byte)tid;
    frame[1] = (byte)(tid >> 8);
    frame[2] = 0x00;
    frame[3] = 0x00;
    frame[4] = (byte)(length >> 8);
    frame[5] = (byte)length;
    frame[6] = unitId;
    pdu.CopyTo(frame.AsSpan(7));
    return frame;
  }
}
