using SbModbus.Tool.Configuration;
using SbModbus.Tool.Frames;

namespace SbModbus.Tool.Tests.Frames;

/// <summary>帧子系统核心类型测试：环形区、订阅、总线、键分配与通道名。</summary>
public sealed class CoreTests
{
  /// <summary>写入后按绝对位置回读，payload 保持一致。</summary>
  [Fact]
  public void Arena_WriteThenCopyBack_ReturnsOriginalPayload()
  {
    var arena = new FrameArena(4096);
    var payload = new byte[] { 1, 2, 3, 4, 5 };

    var end = arena.Write(payload);

    Assert.Equal(payload.Length, end);
    Assert.True(arena.Contains(end, payload.Length));

    var copy = new byte[payload.Length];
    Assert.True(arena.TryCopy(end, payload.Length, copy));
    Assert.Equal(payload, copy);
  }

  /// <summary>写满一圈后继续写入，最旧帧被覆盖：Contains 与 TryCopy 均返回 false。</summary>
  [Fact]
  public void Arena_OverwriteOldestAfterWraparound_InvalidatesOldestFrame()
  {
    var arena = new FrameArena(1024);
    Assert.Equal(1024, arena.Capacity);

    var payload = new byte[128];
    var ends = new long[8];
    for (var i = 0; i < 8; i++)
    {
      payload[0] = (byte)i;
      ends[i] = arena.Write(payload);
    }

    // 再写一帧，第 1 帧的存储区间被完整覆盖
    payload[0] = 0xAA;
    arena.Write(payload);

    Assert.False(arena.Contains(ends[0], payload.Length));
    Assert.False(arena.TryCopy(ends[0], payload.Length, new byte[payload.Length]));
    Assert.True(arena.Contains(ends[7], payload.Length));
  }

  /// <summary>payload 跨物理回绕边界时，写入与回读仍分段正确。</summary>
  [Fact]
  public void Arena_CopyAcrossWrapBoundary_ReassemblesPayload()
  {
    var arena = new FrameArena(1024);

    // 10 x 100 = 1000，下一帧 100 字节跨过缓冲区末尾
    var filler = new byte[100];
    for (var i = 0; i < 10; i++)
    {
      arena.Write(filler);
    }

    var payload = new byte[100];
    Array.Fill(payload, (byte)0xAB);
    var end = arena.Write(payload);

    // 起始物理位置 1000，写入位置已越过缓冲区末尾
    Assert.Equal(1100, arena.Written);

    var copy = new byte[payload.Length];
    Assert.True(arena.TryCopy(end, payload.Length, copy));
    Assert.Equal(payload, copy);
  }

  /// <summary>容量向上取 2 的幂，最小 1024。</summary>
  [Theory]
  [InlineData(1, 1024)]
  [InlineData(1000, 1024)]
  [InlineData(1025, 2048)]
  [InlineData(4096, 4096)]
  public void Arena_CapacityRoundsUpToPowerOfTwo(int requested, int expected) =>
    Assert.Equal(expected, new FrameArena(requested).Capacity);

  /// <summary>通道满时丢新帧并计数，已入队帧仍可读出。</summary>
  [Fact]
  public void Subscription_DropsNewFramesWhenFull()
  {
    using var subscription = new FrameSubscription("test", 4);

    for (var i = 0; i < 10; i++)
    {
      subscription.Offer(new FrameRecord { Sequence = i });
    }

    Assert.Equal(6, subscription.Dropped);

    var received = new List<FrameRecord>();
    while (subscription.Reader.TryRead(out var record))
    {
      received.Add(record);
    }

    Assert.Equal(4, received.Count);
    // 满时丢新帧：保留的是最旧的 4 帧
    Assert.Equal(0, received[0].Sequence);
    Assert.Equal(3, received[3].Sequence);
  }

  /// <summary>Publish 后订阅者按序读到帧，Sequence 从 1 递增，payload 可从 arena 回读。</summary>
  [Fact]
  public async Task Bus_PublishDeliversToSubscriberWithIncrementingSequence()
  {
    var bus = new FrameBus(new FrameOptions { ArenaBytes = 4096, MaxFrameBytes = 4096 });
    using var subscription = bus.Subscribe("test", 64);

    bus.Publish(new byte[] { 0x01, 0x02 }, FrameDirection.Tx, 7);
    bus.Publish(new byte[] { 0x03 }, FrameDirection.Rx, 9);

    Assert.Equal(2, bus.Published);

    var first = await subscription.Reader.ReadAsync(TestContext.Current.CancellationToken);
    var second = await subscription.Reader.ReadAsync(TestContext.Current.CancellationToken);

    Assert.Equal(1, first.Sequence);
    Assert.Equal(2, second.Sequence);
    Assert.Equal(FrameDirection.Tx, first.Direction);
    Assert.Equal(FrameDirection.Rx, second.Direction);
    Assert.Equal(7, first.ChannelKey);
    Assert.Equal(9, second.ChannelKey);

    var payload = new byte[first.Length];
    Assert.True(bus.Arena.TryCopy(first.PayloadEnd, first.Length, payload));
    Assert.Equal(new byte[] { 0x01, 0x02 }, payload);
  }

  /// <summary>Capture 关闭时不写入 arena、不分发、不计数。</summary>
  [Fact]
  public void Bus_NoPublishWhenCaptureDisabled()
  {
    var bus = new FrameBus(new FrameOptions { ArenaBytes = 4096, Capture = false });
    using var subscription = bus.Subscribe("test", 64);

    bus.Publish(new byte[] { 0x01 }, FrameDirection.Tx, 1);

    Assert.Equal(0, bus.Published);
    Assert.Equal(0, bus.Arena.Written);
    Assert.False(subscription.Reader.TryRead(out _));
  }

  /// <summary>超过 MaxFrameBytes 的帧被截断并带 Truncated 标志，保留前段字节。</summary>
  [Fact]
  public void Bus_TruncatesOversizedFramesWithFlag()
  {
    var bus = new FrameBus(new FrameOptions { ArenaBytes = 4096, MaxFrameBytes = 8 });
    using var subscription = bus.Subscribe("test", 64);

    var payload = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 };
    bus.Publish(payload, FrameDirection.Tx, 1);

    Assert.True(subscription.Reader.TryRead(out var record));
    Assert.Equal(8, record.Length);
    Assert.True(record.Flags.HasFlag(FrameFlags.Truncated));
    Assert.Equal(1, bus.Published);

    var copy = new byte[record.Length];
    Assert.True(bus.Arena.TryCopy(record.PayloadEnd, record.Length, copy));
    Assert.Equal(payload[..8], copy);
  }

  /// <summary>键分配器连续分配不重复且递增，从 1 开始。</summary>
  [Fact]
  public void KeyAllocator_AllocatesUniqueIncrementingKeys()
  {
    var allocator = new FrameKeyAllocator();
    var keys = new HashSet<ushort>();

    for (var i = 1; i <= 1000; i++)
    {
      var key = allocator.Allocate();
      Assert.Equal((ushort)i, key);
      Assert.True(keys.Add(key));
    }

    Assert.Equal(1000, keys.Count);
  }

  /// <summary>通道名登记、回退与注销。</summary>
  [Fact]
  public void ChannelNames_RegisterResolveUnregister()
  {
    var names = new FrameChannelNames();

    Assert.Equal("CH2", names.Resolve(2));

    names.Register(1, "Raw 1");
    Assert.Equal("Raw 1", names.Resolve(1));
    Assert.Equal("CH2", names.Resolve(2));

    names.Unregister(1);
    Assert.Equal("CH1", names.Resolve(1));
  }

  /// <summary>文件前缀 = 净化通道名 + 档案标识前 8 位；未登记或无档案时按规则回退。</summary>
  [Fact]
  public void ChannelNames_ResolveFilePrefixCombinesNameAndProfileToken()
  {
    var names = new FrameChannelNames();
    var profileId = Guid.Parse("0123456789abcdef0123456789abcdef");

    names.Register(3, "COM:1", profileId);
    names.Register(4, "Raw 1");

    Assert.Equal("COM_1-01234567", names.ResolveFilePrefix(3));
    Assert.Equal("Raw 1", names.ResolveFilePrefix(4));
    Assert.Equal("CH9", names.ResolveFilePrefix(9));
  }
}
