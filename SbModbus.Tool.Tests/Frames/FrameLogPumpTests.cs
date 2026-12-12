using Microsoft.Extensions.Logging.Abstractions;
using SbModbus.Tool.Configuration;
using SbModbus.Tool.Frames;
using SbModbus.Tool.Tests.TestSupport;

namespace SbModbus.Tool.Tests.Frames;

/// <summary>帧日志落盘测试：两通道落盘可原样读回，关闭写盘时不产生文件。</summary>
public sealed class FrameLogPumpTests
{
  /// <summary>轮询等待条件成立，超时返回 false。</summary>
  private static async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
  {
    var deadline = DateTime.UtcNow + timeout;
    while (DateTime.UtcNow < deadline)
    {
      if (condition())
      {
        return true;
      }

      await Task.Delay(10, TestContext.Current.CancellationToken);
    }

    return condition();
  }

  /// <summary>启动后向两个通道发布帧，落盘文件可被 FrameHistoryStore 原样读回。</summary>
  [Fact]
  public async Task Pump_WritesPerChannelFilesReadableByHistoryStore()
  {
    using var directory = new TempDirectory();
    var options = new FrameOptions { ArenaBytes = 64 * 1024, MaxFrameBytes = 4096, LogToFile = true };
    var bus = new FrameBus(options);
    var store = new FrameHistoryStore(directory.FullPath, 7);
    var names = new FrameChannelNames();
    var idA = Guid.Parse("0123456789abcdef0123456789abcdef");
    var idB = Guid.Parse("fedcba9876543210fedcba9876543210");
    names.Register(1, "Chan A", idA);
    names.Register(2, "Chan B", idB);

    var payloadsA = new List<byte[]>
    {
      new byte[] { 0x01, 0x02, 0x03 },
      new byte[] { 0x04, 0x05, 0x06, 0x07 },
      new byte[] { 0xAA }
    };
    var payloadsB = new List<byte[]>
    {
      new byte[] { 0x11, 0x22 },
      new byte[] { 0x33 }
    };

    await using var pump = new FrameLogPump(bus, options, names, store, NullLogger<FrameLogPump>.Instance);
    await pump.StartAsync(TestContext.Current.CancellationToken);

    foreach (var payload in payloadsA)
    {
      bus.Publish(payload, FrameDirection.Tx, 1);
    }

    foreach (var payload in payloadsB)
    {
      bus.Publish(payload, FrameDirection.Rx, 2);
    }

    // 等待 ZLogger 把行写进文件，再停止泵
    Assert.True(await WaitUntilAsync(() => store.Load(null, 100).Rows.Count == 5, TimeSpan.FromSeconds(5)));
    await pump.StopAsync(TestContext.Current.CancellationToken);

    var result = store.Load(null, 100);
    Assert.Equal(5, result.Rows.Count);
    Assert.Equal(2, result.FileCount);
    Assert.Equal(0, result.SkippedLines);

    foreach (var payload in payloadsA)
    {
      Assert.Contains(result.Rows, row =>
        row.ChannelText == "Chan A" && row.Direction == FrameDirection.Tx && row.Payload.SequenceEqual(payload));
    }

    foreach (var payload in payloadsB)
    {
      Assert.Contains(result.Rows, row =>
        row.ChannelText == "Chan B" && row.Direction == FrameDirection.Rx && row.Payload.SequenceEqual(payload));
    }
  }

  /// <summary>LogToFile 关闭时不写任何文件，采集不受影响。</summary>
  [Fact]
  public async Task Pump_LogToFileDisabled_WritesNothing()
  {
    using var directory = new TempDirectory();
    var options = new FrameOptions { ArenaBytes = 64 * 1024, LogToFile = false };
    var bus = new FrameBus(options);
    var store = new FrameHistoryStore(directory.FullPath, 7);
    var names = new FrameChannelNames();
    names.Register(1, "Chan A");

    await using var pump = new FrameLogPump(bus, options, names, store, NullLogger<FrameLogPump>.Instance);
    await pump.StartAsync(TestContext.Current.CancellationToken);
    bus.Publish(new byte[] { 0x01 }, FrameDirection.Tx, 1);
    await pump.DisposeAsync();

    Assert.Empty(Directory.EnumerateFiles(directory.FullPath, "*.log", SearchOption.TopDirectoryOnly));
    Assert.Equal(1, bus.Published);
  }
}
