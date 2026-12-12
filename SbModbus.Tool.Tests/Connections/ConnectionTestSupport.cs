using System.Net;
using System.Net.Sockets;

using SbModbus.Tool.Configuration;
using SbModbus.Tool.Frames;
using SbModbus.Tool.Tests.TestSupport;
using SbModbus.Transports;

using Zio;
using Zio.FileSystems;

namespace SbModbus.Tool.Tests.Connections;

/// <summary>连接层测试的公共支撑：帧总线/配置构造与传输收发、帧等待辅助。</summary>
internal static class ConnectionTestSupport
{
  /// <summary>单次等待的上限。</summary>
  public static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(5);

  /// <summary>构造采集开启的小容量帧总线（不依赖容器注册）。</summary>
  /// <returns>帧总线。</returns>
  public static FrameBus CreateFrameBus() =>
    new(new FrameOptions { Capture = true, ArenaBytes = 1024 * 1024, MaxFrameBytes = 4096 });

  /// <summary>以临时目录为根的物理文件系统（等价 SbZio 的装配方式）。</summary>
  /// <param name="root">临时根目录。</param>
  /// <returns>文件系统。</returns>
  public static IFileSystem CreateFileSystem(string root)
  {
    var physical = new PhysicalFileSystem();
    return new SubFileSystem(physical, physical.ConvertPathFromInternal(Path.GetFullPath(root)));
  }

  /// <summary>构造只含一个通道的配置服务（不触达真实应用目录）。</summary>
  /// <param name="fileSystem">配置所在文件系统。</param>
  /// <param name="profile">通道定义。</param>
  /// <returns>配置服务。</returns>
  public static SettingsService CreateSettings(IFileSystem fileSystem, SbModbus.Tool.Connections.ChannelProfile profile)
  {
    var settings = new AppSettings();
    settings.Channels = [profile];
    return new SettingsService(settings, fileSystem);
  }

  /// <summary>轮询等待条件成立，超时抛出。</summary>
  /// <param name="condition">条件。</param>
  public static async Task WaitForAsync(Func<bool> condition)
  {
    var deadline = DateTime.UtcNow + WaitTimeout;
    while (!condition())
    {
      if (DateTime.UtcNow >= deadline)
      {
        throw new TimeoutException("条件未在超时时间内成立。");
      }

      await Task.Delay(10, TestContext.Current.CancellationToken);
    }
  }

  /// <summary>等待订阅里出现满足条件的帧，超时抛出。</summary>
  /// <param name="subscription">帧订阅。</param>
  /// <param name="match">匹配条件。</param>
  /// <returns>匹配的帧。</returns>
  public static async Task<FrameRecord> ReadFrameAsync(FrameSubscription subscription, Func<FrameRecord, bool> match)
  {
    var deadline = DateTime.UtcNow + WaitTimeout;
    while (DateTime.UtcNow < deadline)
    {
      while (subscription.Reader.TryRead(out var record))
      {
        if (match(record))
        {
          return record;
        }
      }

      await Task.Delay(10, TestContext.Current.CancellationToken);
    }

    throw new TimeoutException("未等到匹配帧。");
  }

  /// <summary>读取帧 payload（从环形区按绝对位置回读）。</summary>
  /// <param name="frameBus">帧总线。</param>
  /// <param name="record">帧记录。</param>
  /// <returns>payload 字节。</returns>
  public static byte[] ReadPayload(FrameBus frameBus, FrameRecord record)
  {
    var payload = new byte[record.Length];
    Assert.True(frameBus.Arena.TryCopy(record.PayloadEnd, record.Length, payload));
    return payload;
  }

  /// <summary>从传输读取指定长度字节（经传输锁，等待数据到达）。</summary>
  /// <param name="transport">传输。</param>
  /// <param name="length">期望长度。</param>
  /// <returns>读到的字节。</returns>
  public static async Task<byte[]> ReadFromTransportAsync(ITransport transport, int length)
  {
    using var cts = new CancellationTokenSource(WaitTimeout);
    var buffer = new byte[length];
    using var locked = await transport.LockAsync(cts.Token);
    var read = 0;
    while (read < length)
    {
      var count = await locked.ReadAsync(buffer.AsMemory(read), cts.Token);
      if (count <= 0)
      {
        break;
      }

      read += count;
    }

    Assert.Equal(length, read);
    return buffer;
  }

  /// <summary>经传输锁发送字节。</summary>
  /// <param name="transport">传输。</param>
  /// <param name="payload">字节。</param>
  public static async Task SendFromTransportAsync(ITransport transport, byte[] payload)
  {
    using var cts = new CancellationTokenSource(WaitTimeout);
    using var locked = await transport.LockAsync(cts.Token);
    await locked.WriteAsync(payload, cts.Token);
  }

  /// <summary>取一个当前空闲的回环端口（先占后释放，仅测试用）。</summary>
  /// <returns>端口号。</returns>
  public static ushort GetFreePort()
  {
    var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    try
    {
      return (ushort)((IPEndPoint)listener.LocalEndpoint).Port;
    }
    finally
    {
      listener.Stop();
    }
  }
}
