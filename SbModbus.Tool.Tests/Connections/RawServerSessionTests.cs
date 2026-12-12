using System.Net;

using Microsoft.Extensions.Logging.Abstractions;

using SbModbus.Tool.Connections;
using SbModbus.Tool.Frames;
using SbModbus.TcpStream;

using static SbModbus.Tool.Tests.Connections.ConnectionTestSupport;

namespace SbModbus.Tool.Tests.Connections;

/// <summary>RawServerSession 的监听、接入与收发测试（TCP 端点，端口 0 临时监听）。</summary>
public sealed class RawServerSessionTests
{
  /// <summary>TCP 服务端端点：客户端连入后出现在 Sessions，双向收发，帧进总线。</summary>
  [Fact]
  public async Task TcpServerSession_AcceptsClient_ExchangesBytesAndPublishesFrames()
  {
    var frameBus = CreateFrameBus();
    var subscription = frameBus.Subscribe("raw-server-tests", 256);
    var config = new ServerTransportConfig { Kind = ServerTransportKind.Tcp, BindAddress = "127.0.0.1", Port = 0 };
    var session = new RawServerSession(Guid.NewGuid(), 7, config, frameBus, NullLogger.Instance);

    try
    {
      await session.StartAsync(TestContext.Current.CancellationToken);

      Assert.True(session.IsOpen);
      var port = (ushort)session.ListenEndPoint!.Port;

      var client = new TcpClientTransport { RemoteAddress = IPAddress.Loopback, RemotePort = port };
      try
      {
        client.Init();
        Assert.True(await client.ConnectAsync(TestContext.Current.CancellationToken));

        // 客户端连入后会话出现在 Sessions
        await WaitForAsync(() => session.Sessions.Count == 1);
        var info = Assert.Single(session.Sessions);
        Assert.Equal("127.0.0.1", info.Remote.Split(':')[0]);

        // 服务端 → 客户端：SendAsync 把字节送到客户端
        var reply = new byte[] { 0x55, 0xAA };
        await session.SendAsync(reply, TestContext.Current.CancellationToken);
        Assert.Equal(reply, await ReadFromTransportAsync(client, reply.Length));

        // 客户端 → 服务端：进入服务端的 RX 帧订阅
        var payload = new byte[] { 0x10, 0x20, 0x30 };
        await SendFromTransportAsync(client, payload);

        var frame = await ReadFrameAsync(subscription,
          record => record.Direction == FrameDirection.Rx && record.Length == payload.Length);
        Assert.Equal(payload, ReadPayload(frameBus, frame));
      }
      finally
      {
        await client.DisposeAsync();
      }
    }
    finally
    {
      await session.DisposeAsync();
    }

    // 释放后停止监听
    Assert.False(session.IsOpen);
  }

  /// <summary>没有接入会话时 SendAsync 抛异常，不能静默吞掉。</summary>
  [Fact]
  public async Task SendWithoutSessions_ThrowsInvalidOperation()
  {
    var frameBus = CreateFrameBus();
    var config = new ServerTransportConfig { Kind = ServerTransportKind.Tcp, BindAddress = "127.0.0.1", Port = 0 };
    await using var session = new RawServerSession(Guid.NewGuid(), 7, config, frameBus, NullLogger.Instance);

    await session.StartAsync(TestContext.Current.CancellationToken);

    await Assert.ThrowsAsync<InvalidOperationException>(
      async () => await session.SendAsync(new byte[] { 0x01 }, TestContext.Current.CancellationToken));
  }
}
