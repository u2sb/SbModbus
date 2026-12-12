using SbModbus.Tool.Configuration;
using SbModbus.Tool.Frames;

namespace SbModbus.Tool.Tests.Frames;

/// <summary>合成帧源测试：实际发布帧数等于请求值。</summary>
public sealed class SyntheticFrameSourceTests
{
  /// <summary>并发发布 100 帧：返回值与总线计数都等于请求值。</summary>
  [Fact]
  public async Task RunAsync_PublishesExactlyRequestedCount()
  {
    var bus = new FrameBus(new FrameOptions { ArenaBytes = 64 * 1024 });
    var source = new SyntheticFrameSource(bus);

    var sent = await source.RunAsync(100, TimeSpan.FromMilliseconds(300), 4, TestContext.Current.CancellationToken);

    Assert.Equal(100, sent);
    Assert.Equal(100, bus.Published);
  }

  /// <summary>时长为零时立即发完全部帧。</summary>
  [Fact]
  public async Task RunAsync_ZeroDuration_PublishesAllImmediately()
  {
    var bus = new FrameBus(new FrameOptions { ArenaBytes = 64 * 1024 });
    var source = new SyntheticFrameSource(bus);

    var sent = await source.RunAsync(10, TimeSpan.Zero, 2, TestContext.Current.CancellationToken);

    Assert.Equal(10, sent);
    Assert.Equal(10, bus.Published);
  }

  /// <summary>零帧请求直接返回 0。</summary>
  [Fact]
  public async Task RunAsync_ZeroCount_ReturnsZero()
  {
    var bus = new FrameBus(new FrameOptions { ArenaBytes = 64 * 1024 });
    var source = new SyntheticFrameSource(bus);

    Assert.Equal(0, await source.RunAsync(0, TimeSpan.Zero, 4, TestContext.Current.CancellationToken));
  }
}
