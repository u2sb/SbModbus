using System.Text;
using SbModbus.Tool.Configuration;
using SbModbus.Tool.Frames;

namespace SbModbus.Tool.Tests.Frames;

/// <summary>帧视图测试：槽位搬运、循环覆盖、清空排空语义、过滤与预览格式切换。</summary>
public sealed class FrameViewTests
{
  /// <summary>报文配置：小环形区与行数上限，便于覆盖边界。</summary>
  private static FrameOptions CreateOptions(int maxRows) => new()
  {
    ArenaBytes = 64 * 1024,
    MaxFrameBytes = 4096,
    MaxRows = maxRows
  };

  /// <summary>创建不启动定时器的视图，搬运由 Pump 手动驱动。</summary>
  private static FrameView CreateView(FrameBus bus, FrameOptions options,
    Func<FrameRecord, bool>? filter = null) =>
    new(bus, options, key => $"CH{key}", filter, null, startTimer: false);

  /// <summary>发布后 Pump：槽位数量与序号和发布一致，统计事件每批一次。</summary>
  [Fact]
  public void PumpAfterPublish_FillsSlotsInOrder()
  {
    var bus = new FrameBus(CreateOptions(100));
    using var view = CreateView(bus, CreateOptions(100));
    var statsChanged = 0;
    view.StatsChanged += (_, _) => statsChanged++;

    for (var i = 0; i < 10; i++)
    {
      bus.Publish(new byte[] { (byte)i }, FrameDirection.Tx, 1);
    }

    view.Pump();

    Assert.Equal(10, view.Slots.Count);
    for (var i = 0; i < 10; i++)
    {
      Assert.True(view.Slots[i].HasData);
      Assert.Equal(i + 1, view.Slots[i].Sequence);
    }

    Assert.Equal(0, view.Dropped);
    Assert.Equal(1, statsChanged);
  }

  /// <summary>到达容量上限后槽数不再增长，新帧就地覆盖旧槽位。</summary>
  [Fact]
  public void PumpAtCapacity_OverwritesSlotsInPlace()
  {
    var bus = new FrameBus(CreateOptions(5));
    using var view = CreateView(bus, CreateOptions(5));

    for (var i = 0; i < 12; i++)
    {
      bus.Publish(new byte[] { (byte)i }, FrameDirection.Tx, 1);
    }

    view.Pump();

    Assert.Equal(5, view.Slots.Count);
    Assert.Equal(5, view.Slots.Select(slot => slot.Sequence).Distinct().Count());
    // 槽 0/1 已被第 11/12 帧覆盖，第 1 帧不再出现
    Assert.Contains(view.Slots, slot => slot.Sequence == 12);
    Assert.DoesNotContain(view.Slots, slot => slot.Sequence == 1);
  }

  /// <summary>发布后不 Pump 直接 Clear 再 Pump：槽位为空，之后从最新帧继续。</summary>
  [Fact]
  public void ClearWithoutPump_DrainsBacklogAndEmptiesSlots()
  {
    var bus = new FrameBus(CreateOptions(100));
    using var view = CreateView(bus, CreateOptions(100));

    for (var i = 0; i < 6; i++)
    {
      bus.Publish(new byte[] { (byte)i }, FrameDirection.Tx, 1);
    }

    view.Clear();
    view.Pump();

    Assert.Empty(view.Slots);

    // 清空后从最新帧继续：只有新帧进入槽位
    bus.Publish(new byte[] { 0xFF }, FrameDirection.Rx, 1);
    view.Pump();

    var slot = Assert.Single(view.Slots);
    Assert.Equal(7, slot.Sequence);
  }

  /// <summary>过滤条件生效：不满足过滤的帧不进入槽位。</summary>
  [Fact]
  public void PumpWithFilter_KeepsOnlyMatchingFrames()
  {
    var bus = new FrameBus(CreateOptions(100));
    using var view = CreateView(bus, CreateOptions(100), filter: record => record.ChannelKey == 1);

    for (var i = 0; i < 3; i++)
    {
      bus.Publish(new byte[] { (byte)i }, FrameDirection.Tx, 1);
    }

    for (var i = 0; i < 2; i++)
    {
      bus.Publish(new byte[] { (byte)i }, FrameDirection.Rx, 2);
    }

    view.Pump();

    Assert.Equal(3, view.Slots.Count);
    Assert.All(view.Slots, slot => Assert.Equal((ushort)1, slot.ChannelKey));
    Assert.All(view.Slots, slot => Assert.Equal("CH1", slot.ChannelText));
  }

  /// <summary>切换预览格式化器后已有槽位立即刷新并发出通知。</summary>
  [Fact]
  public void PreviewFormatterSwitch_RerendersExistingSlots()
  {
    var bus = new FrameBus(CreateOptions(100));
    using var view = CreateView(bus, CreateOptions(100));

    bus.Publish(new byte[] { 0x41, 0x42, 0x0D }, FrameDirection.Tx, 1);
    view.Pump();

    var slot = Assert.Single(view.Slots);
    Assert.Equal("41 42 0D", slot.PreviewText);

    var previewNotifications = 0;
    slot.PropertyChanged += (_, e) =>
    {
      if (e.PropertyName == nameof(FrameSlot.PreviewText))
      {
        previewNotifications++;
      }
    };

    view.PreviewFormatter = FramePreviewFormat.Text(Encoding.UTF8);

    Assert.Equal(1, previewNotifications);
    Assert.Equal("AB\\r", slot.PreviewText);
  }

  /// <summary>TryCopyPayload 复制完整 payload；目标缓冲过小时失败。</summary>
  [Fact]
  public void TryCopyPayload_CopiesBytesAndRejectsSmallSpan()
  {
    var bus = new FrameBus(CreateOptions(100));
    using var view = CreateView(bus, CreateOptions(100));

    var payload = new byte[] { 1, 2, 3, 4 };
    bus.Publish(payload, FrameDirection.Tx, 1);
    view.Pump();

    var slot = Assert.Single(view.Slots);

    var copy = new byte[payload.Length];
    Assert.True(view.TryCopyPayload(slot, copy));
    Assert.Equal(payload, copy);

    Assert.False(view.TryCopyPayload(slot, new byte[payload.Length - 1]));
  }
}
