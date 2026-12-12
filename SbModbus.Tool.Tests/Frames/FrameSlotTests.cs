using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using SbModbus.Tool.Frames;

namespace SbModbus.Tool.Tests.Frames;

/// <summary>帧槽位测试：写入、预览格式化器切换与时间文本。</summary>
public sealed class FrameSlotTests
{
  /// <summary>构造一条测试帧记录。</summary>
  private static FrameRecord CreateRecord(long sequence, FrameDirection direction, int length,
    FrameFlags flags = FrameFlags.None) => new()
  {
    Sequence = sequence,
    TimestampTicks = Stopwatch.GetTimestamp(),
    PayloadEnd = length,
    Length = length,
    ChannelKey = 3,
    Direction = direction,
    Flags = flags
  };

  /// <summary>Update 填充各显示属性；同序号重复写入不生效。</summary>
  [Fact]
  public void Update_FillsPropertiesAndIgnoresSameSequence()
  {
    var slot = new FrameSlot();
    Assert.False(slot.HasData);
    Assert.Equal(string.Empty, slot.TimeText);

    slot.Update(CreateRecord(7, FrameDirection.Tx, 3), "Raw 1", new byte[] { 0x01, 0x02, 0x03 });

    Assert.True(slot.HasData);
    Assert.Equal(7, slot.Sequence);
    Assert.Equal("Raw 1", slot.ChannelText);
    Assert.Equal(FrameDirection.Tx, slot.Direction);
    Assert.Equal("TX", slot.DirectionText);
    Assert.Equal("3", slot.LengthText);
    Assert.Equal("01 02 03", slot.PreviewText);
    Assert.False(slot.IsError);

    // 同序号视为同一帧，不刷新
    slot.Update(CreateRecord(7, FrameDirection.Tx, 3), "Other", new byte[] { 0x09 });

    Assert.Equal("Raw 1", slot.ChannelText);
    Assert.Equal("01 02 03", slot.PreviewText);
  }

  /// <summary>错误标志位反映到 IsError。</summary>
  [Fact]
  public void Update_WithCrcErrorFlag_ExposesIsError()
  {
    var slot = new FrameSlot();

    slot.Update(CreateRecord(1, FrameDirection.Rx, 1, FrameFlags.CrcError), "CH", new byte[] { 0x01 });

    Assert.True(slot.IsError);
  }

  /// <summary>切换格式化器只刷新预览并通知 PreviewText。</summary>
  [Fact]
  public void UsePreviewFormatter_RefreshesPreviewText()
  {
    var slot = new FrameSlot();
    slot.Update(CreateRecord(1, FrameDirection.Tx, 2), "CH", new byte[] { 0x41, 0x42 });

    var previewNotifications = 0;
    slot.PropertyChanged += (_, e) =>
    {
      if (e.PropertyName == nameof(FrameSlot.PreviewText))
      {
        previewNotifications++;
      }
    };

    slot.UsePreviewFormatter(FramePreviewFormat.Text(Encoding.UTF8));

    Assert.Equal(1, previewNotifications);
    Assert.Equal("AB", slot.PreviewText);
  }

  /// <summary>TimeText 为本地时间 HH:mm:ss.fff，与时间换算一致。</summary>
  [Fact]
  public void TimeText_FormatsLocalTimeAsClockText()
  {
    var record = CreateRecord(1, FrameDirection.Tx, 1);
    var slot = new FrameSlot();
    slot.Update(record, "CH", new byte[] { 0x01 });

    Assert.Matches(@"^\d{2}:\d{2}:\d{2}\.\d{3}$", slot.TimeText);
    Assert.Equal(FrameTimestamp.ToLocal(record.TimestampTicks).ToString("HH:mm:ss.fff"), slot.TimeText);
  }
}
