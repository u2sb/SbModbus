using System.Text;
using SbModbus.Tool.Frames;

namespace SbModbus.Tool.Tests.Frames;

/// <summary>预览格式化测试：HEX 与编码文本。</summary>
public sealed class FramePreviewFormatTests
{
  /// <summary>HEX：空输入为空文本，其余大写空格分隔。</summary>
  [Fact]
  public void Hex_FormatsUppercaseSpacedBytes()
  {
    Assert.Equal(string.Empty, FramePreviewFormat.Hex(ReadOnlySpan<byte>.Empty));
    Assert.Equal("00 0A FF", FramePreviewFormat.Hex(new byte[] { 0x00, 0x0A, 0xFF }));
  }

  /// <summary>文本：转义换行制表符，其余控制字符用点占位。</summary>
  [Fact]
  public void Text_DecodesAndEscapesControlCharacters()
  {
    var formatter = FramePreviewFormat.Text(Encoding.UTF8);

    Assert.Equal("AB\\r\\n\\t", formatter(new byte[] { 0x41, 0x42, 0x0D, 0x0A, 0x09 }));
    Assert.Equal(".-.", formatter(new byte[] { 0x01, 0x2D, 0x02 }));
    Assert.Equal("帧", formatter(Encoding.UTF8.GetBytes("帧")));
    Assert.Equal(string.Empty, FramePreviewFormat.Decode(Encoding.UTF8, ReadOnlySpan<byte>.Empty));
  }
}
