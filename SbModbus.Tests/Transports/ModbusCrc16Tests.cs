using System.Buffers;

namespace SbModbus.Tests;

/// <summary>Modbus CRC16 计算/写入纯逻辑测试。</summary>
[Trait("Kind", "Unit")]
public class ModbusCrc16Tests
{
  [Fact]
  public void CalculateCrc16_FullFrameWithCorrectCrc_ReturnsZero()
  {
    var payload = new byte[] { 0x01, 0x03, 0x00, 0x00, 0x00, 0x01 };
    var crc = ModbusCrc16.CalculateCrc16(payload);

    var frame = new byte[payload.Length + 2];
    payload.CopyTo(frame, 0);
    frame[^2] = (byte)(crc & 0xFF);
    frame[^1] = (byte)(crc >> 8);

    Assert.Equal((ushort)0x0000, ModbusCrc16.CalculateCrc16(frame));
  }

  [Fact]
  public void CalculateCrc16_EmptySpan_Returns0xFFFF() => Assert.Equal((ushort)0xFFFF, ModbusCrc16.CalculateCrc16([]));

  [Fact]
  public void CalculateCrc16_SameDataTwice_ReturnsSameValue()
  {
    var data = new byte[] { 0x01, 0x06, 0x00, 0x01, 0x00, 0x03 };
    Assert.Equal(ModbusCrc16.CalculateCrc16(data), ModbusCrc16.CalculateCrc16(data));
  }

  [Fact]
  public void CalculateCrc16_DifferentData_ReturnsDifferentValue()
  {
    var a = new byte[] { 0x01, 0x03 };
    var b = new byte[] { 0x02, 0x03 };
    Assert.NotEqual(ModbusCrc16.CalculateCrc16(a), ModbusCrc16.CalculateCrc16(b));
  }

  [Fact]
  public void WriteCrc16_AppendsTwoBytesCorrectly()
  {
    var writer = new ArrayBufferWriter<byte>();
    writer.Write(new byte[] { 0x01, 0x03, 0x00, 0x00, 0x00, 0x01 });
    writer.WriteCrc16();

    var frame = writer.WrittenSpan;
    Assert.Equal(8, frame.Length);
    Assert.Equal((ushort)0x0000, ModbusCrc16.CalculateCrc16(frame));
  }
}
