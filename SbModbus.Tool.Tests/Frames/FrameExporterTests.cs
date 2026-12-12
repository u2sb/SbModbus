using SbModbus.Tool.Configuration;
using SbModbus.Tool.Frames;

namespace SbModbus.Tool.Tests.Frames;

/// <summary>帧导出测试：视图导出与十六进制格式化。</summary>
public sealed class FrameExporterTests
{
  /// <summary>导出当前视图：每槽一行，含方向、通道与 HEX。</summary>
  [Fact]
  public void ExportText_WritesOneLinePerSlot()
  {
    var options = new FrameOptions { ArenaBytes = 64 * 1024 };
    var bus = new FrameBus(options);
    using var view = new FrameView(bus, options, key => $"CH{key}", null, null, startTimer: false);

    bus.Publish(new byte[] { 0x01, 0x02 }, FrameDirection.Tx, 3);
    bus.Publish(new byte[] { 0x03 }, FrameDirection.Rx, 4);
    view.Pump();

    using var writer = new StringWriter();
    var count = FrameExporter.ExportText(view, writer, key => $"CH{key}");

    Assert.Equal(2, count);
    var lines = writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    Assert.Equal(2, lines.Length);
    Assert.Contains("[TX] [CH3] L=2 01 02", lines[0]);
    Assert.Contains("[RX] [CH4] L=1 03", lines[1]);
  }

  /// <summary>空输入为空文本，其余为大写空格分隔 HEX。</summary>
  [Fact]
  public void FormatHex_FormatsUppercaseSpacedBytes()
  {
    Assert.Equal(string.Empty, FrameExporter.FormatHex(ReadOnlySpan<byte>.Empty));
    Assert.Equal("00", FrameExporter.FormatHex(new byte[] { 0x00 }));
    Assert.Equal("0A FF", FrameExporter.FormatHex(new byte[] { 0x0A, 0xFF }));
  }
}
