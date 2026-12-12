namespace SbModbus.Tool.Frames;

/// <summary>Modbus 帧封装类型。</summary>
public enum ModbusFrameTransport
{
  /// <summary>未识别。</summary>
  Unknown,

  /// <summary>RTU（站号 + PDU + CRC）。</summary>
  Rtu,

  /// <summary>TCP（MBAP 头 + PDU）。</summary>
  Tcp
}

/// <summary>解析后的 Modbus 帧。</summary>
/// <param name="Transport">封装类型。</param>
/// <param name="UnitId">站号。</param>
/// <param name="FunctionCode">功能码。</param>
/// <param name="IsRequest">是否请求；无法判断时为 <see langword="null" />。</param>
/// <param name="Address">起始地址（若有）。</param>
/// <param name="Quantity">数量（若有）。</param>
/// <param name="Value">单个写入值（若有）。</param>
/// <param name="ByteCount">数据字节数（若有）。</param>
/// <param name="CrcValid">RTU 的 CRC 是否正确；TCP 为 <see langword="null" />。</param>
/// <param name="ExceptionCode">异常码；非异常响应为 <see langword="null" />。</param>
/// <param name="TransactionId">TCP 事务标识；RTU 为 <see langword="null" />。</param>
public sealed record ModbusFrameInfo(
  ModbusFrameTransport Transport,
  byte UnitId,
  byte FunctionCode,
  bool? IsRequest,
  int? Address,
  int? Quantity,
  int? Value,
  int? ByteCount,
  bool? CrcValid,
  byte? ExceptionCode,
  int? TransactionId);

/// <summary>Modbus 帧解析：自动识别 RTU / TCP 封装并解析 PDU，请求与响应都可解析。</summary>
/// <remarks>
///   TCP 以 MBAP 头（协议标识 0 且长度字段自洽）优先识别；否则按 RTU 校验 CRC。
///   PDU 的请求/响应判定按功能码与长度启发：读类响应的字节数必须自洽，写多类的响应为 5 字节。
/// </remarks>
public static class ModbusFrameDecoder
{
  /// <summary>尝试解析一帧。</summary>
  /// <param name="data">帧字节。</param>
  /// <returns>解析结果；不是 Modbus 帧时为 <see langword="null" />。</returns>
  public static ModbusFrameInfo? TryDecode(ReadOnlySpan<byte> data)
  {
    if (data.Length < 4)
    {
      return null;
    }

    // MBAP 头：协议标识为 0 且长度字段 = 后续字节数。
    if (data.Length >= 8 && data[2] == 0 && data[3] == 0)
    {
      var declared = (data[4] << 8) | data[5];
      if (declared == data.Length - 6)
      {
        return DecodeTcp(data);
      }
    }

    if (TryDecodeRtu(data, out var rtu))
    {
      return rtu;
    }

    // CRC 不匹配时仍按 RTU 尽力解析，便于监听残缺帧。
    return DecodeRtuUnchecked(data);
  }

  /// <summary>校验并解析 RTU 帧。</summary>
  private static bool TryDecodeRtu(ReadOnlySpan<byte> data, out ModbusFrameInfo? info)
  {
    info = null;
    if (data.Length < 4)
    {
      return false;
    }

    var crc = Crc16(data[..^2]);
    var actual = (ushort)(data[^2] | (data[^1] << 8));
    info = DecodePdu(ModbusFrameTransport.Rtu, data[0], data[1..^2], crc == actual, null);
    return crc == actual;
  }

  /// <summary>不校验 CRC 按 RTU 解析（监听残缺帧时）。</summary>
  private static ModbusFrameInfo? DecodeRtuUnchecked(ReadOnlySpan<byte> data)
  {
    if (data.Length < 4)
    {
      return null;
    }

    var crc = Crc16(data[..^2]);
    var actual = (ushort)(data[^2] | (data[^1] << 8));
    return DecodePdu(ModbusFrameTransport.Rtu, data[0], data[1..^2], crc == actual, null);
  }

  /// <summary>解析 TCP 帧（MBAP 头 7 字节 + PDU）。</summary>
  private static ModbusFrameInfo? DecodeTcp(ReadOnlySpan<byte> data)
  {
    if (data.Length < 8)
    {
      return null;
    }

    var transaction = (data[0] << 8) | data[1];
    return DecodePdu(ModbusFrameTransport.Tcp, data[6], data[7..], null, transaction);
  }

  /// <summary>解析 PDU，按功能码与长度判定请求或响应。</summary>
  private static ModbusFrameInfo? DecodePdu(
    ModbusFrameTransport transport,
    byte unitId,
    ReadOnlySpan<byte> pdu,
    bool? crcValid,
    int? transactionId)
  {
    if (pdu.IsEmpty)
    {
      return null;
    }

    var function = pdu[0];

    // 异常响应：功能码最高位置 1，后随 1 字节异常码。
    if ((function & 0x80) != 0)
    {
      return new ModbusFrameInfo(transport, unitId, (byte)(function & 0x7F), false, null, null, null, null,
        crcValid, pdu.Length >= 2 ? pdu[1] : null, transactionId);
    }

    var body = pdu[1..];

    switch (function)
    {
      case 0x01:
      case 0x02:
      case 0x03:
      case 0x04:
        // 请求 = 起始地址 + 数量（4 字节）；响应 = 字节数 + 数据，且字节数自洽。
        if (body.Length >= 2 && body[0] == body.Length - 1)
        {
          return new ModbusFrameInfo(transport, unitId, function, false, null, null, null, body[0], crcValid,
            null, transactionId);
        }

        return body.Length >= 4
          ? new ModbusFrameInfo(transport, unitId, function, true, BigEndian16(body), BigEndian16(body[2..]), null,
            null, crcValid, null, transactionId)
          : null;

      case 0x05:
      case 0x06:
        return body.Length >= 4
          ? new ModbusFrameInfo(transport, unitId, function, null, BigEndian16(body), null, BigEndian16(body[2..]),
            null, crcValid, null, transactionId)
          : null;

      case 0x0F:
      case 0x10:
        // 响应 = 起始地址 + 数量（4 字节）；请求 = 地址 + 数量 + 字节数 + 数据。
        if (body.Length == 4)
        {
          return new ModbusFrameInfo(transport, unitId, function, false, BigEndian16(body), BigEndian16(body[2..]),
            null, null, crcValid, null, transactionId);
        }

        return body.Length >= 5
          ? new ModbusFrameInfo(transport, unitId, function, true, BigEndian16(body), BigEndian16(body[2..]), null,
            body[4], crcValid, null, transactionId)
          : null;

      default:
        return new ModbusFrameInfo(transport, unitId, function, null, null, null, null, null, crcValid, null,
          transactionId);
    }
  }

  /// <summary>读取大端 16 位。</summary>
  private static int BigEndian16(ReadOnlySpan<byte> data) => (data[0] << 8) | data[1];

  /// <summary>Modbus CRC16（多项式 0xA001，初值 0xFFFF）。</summary>
  private static ushort Crc16(ReadOnlySpan<byte> data)
  {
    ushort crc = 0xFFFF;
    foreach (var value in data)
    {
      crc ^= value;
      for (var bit = 0; bit < 8; bit++)
      {
        crc = (crc & 1) != 0 ? (ushort)((crc >> 1) ^ 0xA001) : (ushort)(crc >> 1);
      }
    }

    return crc;
  }
}
