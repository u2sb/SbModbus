using System.Net;
using System.Net.Sockets;

using Microsoft.Extensions.Logging.Abstractions;

using SbModbus.Tool.Bridges;
using SbModbus.Tool.Configuration;
using SbModbus.Tool.Frames;
using SbModbus.Tool.Tests.TestSupport;

using Zio;
using Zio.FileSystems;

namespace SbModbus.Tool.Tests.Bridges;

/// <summary>桥接：两个 TCP 客户端端点之间的双向转发与帧发布。</summary>
public sealed class BridgeManagerTests
{
  /// <summary>设备 A 发出经桥接到设备 B，设备 B 发出经桥接回设备 A，帧进入报文总线。</summary>
  [Fact]
  public async Task TcpToTcp_ForwardsBothDirectionsAndPublishesFrames()
  {
    using var temp = new TempDirectory();
    using var fileSystem = CreateFileSystem(temp.FullPath);
    var settings = new SettingsService(new AppSettings(), fileSystem);
    var frames = new FrameBus(new FrameOptions { ArenaBytes = 1 << 16, MaxRows = 100 });
    var names = new FrameChannelNames();
    var keys = new FrameKeyAllocator();
    await using var manager = new BridgeManager(settings, frames, names, keys,
      NullLogger<BridgeManager>.Instance);

    // 设备 A / 设备 B 各是一个监听回环端口的服务端，桥接的两个端点分别以客户端连入。
    using var deviceA = new TcpListener(IPAddress.Loopback, 0);
    using var deviceB = new TcpListener(IPAddress.Loopback, 0);
    deviceA.Start();
    deviceB.Start();

    var endpointA = manager.AddEndpoint(BridgeEndpointKind.TcpClient);
    endpointA.Name = "A";
    endpointA.Host = "127.0.0.1";
    endpointA.Port = ((IPEndPoint)deviceA.LocalEndpoint).Port;

    var endpointB = manager.AddEndpoint(BridgeEndpointKind.TcpClient);
    endpointB.Name = "B";
    endpointB.Host = "127.0.0.1";
    endpointB.Port = ((IPEndPoint)deviceB.LocalEndpoint).Port;

    var bridge = manager.AddBridge();
    bridge.Name = "桥接测试";
    bridge.EndpointAId = endpointA.Id;
    bridge.EndpointBId = endpointB.Id;

    var subscription = frames.Subscribe("bridge-test", 256);

    try
    {
      Assert.True(await manager.StartAsync(bridge.Id, TestContext.Current.CancellationToken));
      Assert.Equal(BridgeState.Running, manager.GetState(bridge.Id));

      using var socketA = await deviceA.AcceptTcpClientAsync(TestContext.Current.CancellationToken);
      using var socketB = await deviceB.AcceptTcpClientAsync(TestContext.Current.CancellationToken);
      socketA.ReceiveTimeout = 5000;
      socketB.ReceiveTimeout = 5000;

      // A → B
      var payloadA = new byte[] { 0x01, 0x03, 0x00, 0x00, 0x00, 0x0A };
      await socketA.GetStream().WriteAsync(payloadA, TestContext.Current.CancellationToken);
      var receivedB = await ReadExactAsync(socketB, payloadA.Length, TestContext.Current.CancellationToken);
      Assert.Equal(payloadA, receivedB);

      // B → A
      var payloadB = new byte[] { 0x01, 0x03, 0x14, 0x12, 0x34 };
      await socketB.GetStream().WriteAsync(payloadB, TestContext.Current.CancellationToken);
      var receivedA = await ReadExactAsync(socketA, payloadB.Length, TestContext.Current.CancellationToken);
      Assert.Equal(payloadB, receivedA);

      // 两个方向都进入报文总线
      var directions = new List<FrameDirection>();
      while (subscription.Reader.TryRead(out var record))
      {
        directions.Add(record.Direction);
      }

      Assert.Contains(FrameDirection.Tx, directions);
      Assert.Contains(FrameDirection.Rx, directions);
    }
    finally
    {
      subscription.Dispose();
      await manager.StopAsync(bridge.Id);
    }
  }

  /// <summary>端点被桥接引用时不能删除。</summary>
  [Fact]
  public async Task RemoveEndpoint_InUse_IsRefused()
  {
    using var temp = new TempDirectory();
    using var fileSystem = CreateFileSystem(temp.FullPath);
    var settings = new SettingsService(new AppSettings(), fileSystem);
    var frames = new FrameBus(new FrameOptions { ArenaBytes = 4096 });
    await using var manager = new BridgeManager(settings, frames, new FrameChannelNames(),
      new FrameKeyAllocator(), NullLogger<BridgeManager>.Instance);

    var endpointA = manager.AddEndpoint();
    var endpointB = manager.AddEndpoint();
    var bridge = manager.AddBridge();
    bridge.EndpointAId = endpointA.Id;
    bridge.EndpointBId = endpointB.Id;

    Assert.False(manager.RemoveEndpoint(endpointA.Id));
    Assert.True(manager.RemoveEndpoint(Guid.NewGuid()) is false);
  }

  /// <summary>两个端点未选择或重复时启动失败并给出原因。</summary>
  [Fact]
  public async Task Start_WithInvalidEndpoints_FailsWithMessage()
  {
    using var temp = new TempDirectory();
    using var fileSystem = CreateFileSystem(temp.FullPath);
    var settings = new SettingsService(new AppSettings(), fileSystem);
    var frames = new FrameBus(new FrameOptions { ArenaBytes = 4096 });
    await using var manager = new BridgeManager(settings, frames, new FrameChannelNames(),
      new FrameKeyAllocator(), NullLogger<BridgeManager>.Instance);

    var endpoint = manager.AddEndpoint();
    var bridge = manager.AddBridge();
    bridge.EndpointAId = endpoint.Id;
    bridge.EndpointBId = endpoint.Id;

    Assert.False(await manager.StartAsync(bridge.Id, TestContext.Current.CancellationToken));
    Assert.Equal(BridgeState.Faulted, manager.GetState(bridge.Id));
    Assert.False(string.IsNullOrEmpty(manager.GetMessage(bridge.Id)));
  }

  /// <summary>从 socket 读满指定字节数。</summary>
  private static async Task<byte[]> ReadExactAsync(TcpClient client, int length, CancellationToken ct)
  {
    var buffer = new byte[length];
    var offset = 0;
    while (offset < length)
    {
      var read = await client.GetStream().ReadAsync(buffer.AsMemory(offset), ct);
      if (read == 0)
      {
        throw new IOException("连接在读到足够字节前关闭。");
      }

      offset += read;
    }

    return buffer;
  }

  /// <summary>在临时目录上建立 Zio 文件系统。</summary>
  private static IFileSystem CreateFileSystem(string root)
  {
    var physical = new PhysicalFileSystem();
    return new SubFileSystem(physical, physical.ConvertPathFromInternal(Path.GetFullPath(root)));
  }
}
