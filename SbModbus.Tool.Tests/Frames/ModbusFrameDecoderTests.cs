using SbModbus.Tool.Frames;

namespace SbModbus.Tool.Tests.Frames;

/// <summary>Modbus 帧解析：RTU/TCP 封装、请求与响应、异常响应与 CRC 判定。</summary>
public sealed class ModbusFrameDecoderTests
{
  /// <summary>RTU 读请求：识别站号、功能码、地址与数量，CRC 正确。</summary>
  [Fact]
  public void RtuReadRequest_IsDecodedWithValidCrc()
  {
    // 01 03 00 00 00 0A + CRC(C5 CD)
    var frame = ModbusFrameDecoder.TryDecode([0x01, 0x03, 0x00, 0x00, 0x00, 0x0A, 0xC5, 0xCD]);

    Assert.NotNull(frame);
    Assert.Equal(ModbusFrameTransport.Rtu, frame!.Transport);
    Assert.Equal(1, frame.UnitId);
    Assert.Equal(0x03, frame.FunctionCode);
    Assert.True(frame.IsRequest);
    Assert.Equal(0, frame.Address);
    Assert.Equal(10, frame.Quantity);
    Assert.True(frame.CrcValid);
  }

  /// <summary>RTU 读响应：按字节数判定为响应。</summary>
  [Fact]
  public void RtuReadResponse_IsDecodedAsResponse()
  {
    // 01 03 04 00 00 00 0A + CRC
    var frame = ModbusFrameDecoder.TryDecode([0x01, 0x03, 0x04, 0x00, 0x00, 0x00, 0x0A, 0x00, 0x00]);

    Assert.NotNull(frame);
    Assert.False(frame!.IsRequest);
    Assert.Equal(4, frame.ByteCount);
  }

  /// <summary>RTU 写单寄存器：地址与值都解析出来。</summary>
  [Fact]
  public void RtuWriteSingleRegister_IsDecoded()
  {
    // 01 06 00 01 00 17 + CRC
    var frame = ModbusFrameDecoder.TryDecode([0x01, 0x06, 0x00, 0x01, 0x00, 0x17, 0x00, 0x00]);

    Assert.NotNull(frame);
    Assert.Equal(0x06, frame!.FunctionCode);
    Assert.Equal(1, frame.Address);
    Assert.Equal(0x17, frame.Value);
  }

  /// <summary>TCP 读请求：解析 MBAP 头的事务标识与站号。</summary>
  [Fact]
  public void TcpReadRequest_IsDecoded()
  {
    var frame = ModbusFrameDecoder.TryDecode(
      [0x00, 0x01, 0x00, 0x00, 0x00, 0x06, 0x01, 0x03, 0x00, 0x00, 0x00, 0x0A]);

    Assert.NotNull(frame);
    Assert.Equal(ModbusFrameTransport.Tcp, frame!.Transport);
    Assert.Equal(1, frame.TransactionId);
    Assert.Equal(1, frame.UnitId);
    Assert.True(frame.IsRequest);
    Assert.Equal(10, frame.Quantity);
    Assert.Null(frame.CrcValid);
  }

  /// <summary>TCP 异常响应：功能码高位去除，异常码给出。</summary>
  [Fact]
  public void TcpExceptionResponse_IsDecoded()
  {
    var frame = ModbusFrameDecoder.TryDecode([0x00, 0x01, 0x00, 0x00, 0x00, 0x03, 0x01, 0x83, 0x02]);

    Assert.NotNull(frame);
    Assert.Equal(0x03, frame!.FunctionCode);
    Assert.False(frame.IsRequest);
    Assert.Equal((byte?)2, frame.ExceptionCode);
  }

  /// <summary>CRC 错误的 RTU 帧仍能解析，但标记 CRC 错误。</summary>
  [Fact]
  public void RtuWithBadCrc_IsDecodedWithCrcInvalid()
  {
    var frame = ModbusFrameDecoder.TryDecode([0x01, 0x03, 0x00, 0x00, 0x00, 0x0A, 0x00, 0x00]);

    Assert.NotNull(frame);
    Assert.Equal(ModbusFrameTransport.Rtu, frame!.Transport);
    Assert.False(frame.CrcValid);
  }

  /// <summary>过短的帧不解析。</summary>
  [Fact]
  public void ShortFrame_ReturnsNull()
  {
    Assert.Null(ModbusFrameDecoder.TryDecode([0x01, 0x03, 0x00]));
  }
}
