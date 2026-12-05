namespace SbModbus.Tests;

[Trait(TestTraits.Kind, TestTraits.Kinds.Unit)]
public class PooledBufferWriterTests
{
  [Fact]
  public void Write_UpdatesWrittenCount()
  {
    using var writer = new PooledBufferWriter();
    var span = writer.GetSpan(5);
    span[0] = 0x01;
    span[1] = 0x02;
    span[2] = 0x03;
    span[3] = 0x04;
    span[4] = 0x05;
    writer.Advance(5);

    Assert.Equal(5, writer.WrittenCount);
    Assert.Equal(0x01, writer.WrittenSpan[0]);
    Assert.Equal(0x05, writer.WrittenSpan[4]);
  }

  [Fact]
  public void Dispose_ReturnsBufferAndNewInstanceWorks()
  {
    var writer1 = new PooledBufferWriter();
    writer1.Dispose();

    // Dispose 后底层缓冲区已归还池，引用置空
    Assert.Null(writer1.RawBuffer);

    var writer2 = new PooledBufferWriter();
    Assert.NotNull(writer2.RawBuffer);
    writer2.Dispose();
  }

  [Fact]
  public void WriteCrc16_AppendsTwoBytes()
  {
    using var writer = new PooledBufferWriter();
    var span = writer.GetSpan(6);
    new byte[] { 0x01, 0x03, 0x00, 0x00, 0x00, 0x01 }.CopyTo(span);
    writer.Advance(6);
    writer.WriteCrc16();

    Assert.Equal(8, writer.WrittenCount);
    Assert.Equal((ushort)0x0000, ModbusCrc16.CalculateCrc16(writer.WrittenSpan));
  }

  [Fact]
  public void ExpandCapacity_WhenFull_DoesNotThrow()
  {
    using var writer = new PooledBufferWriter(16);

    for (var i = 0; i < 100; i++)
    {
      var span = writer.GetSpan(1);
      span[0] = (byte)i;
      writer.Advance(1);
    }

    Assert.Equal(100, writer.WrittenCount);
  }

  [Fact]
  public void WrittenMemory_StartsWithWrittenSpan()
  {
    using var writer = new PooledBufferWriter();
    var span = writer.GetSpan(3);
    span[0] = 0xAA;
    span[1] = 0xBB;
    span[2] = 0xCC;
    writer.Advance(3);

    Assert.Equal(writer.WrittenSpan.ToArray(), writer.WrittenMemory.ToArray());
  }
}
