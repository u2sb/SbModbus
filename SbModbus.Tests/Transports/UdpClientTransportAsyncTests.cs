using System.Reflection;

namespace SbModbus.Tests;

/// <summary>UdpClientTransport 异步入口结构守护（纯反射，无 IO）：公开的 <c>ConnectAsync</c> / <c>DisconnectAsync</c> / <c>ReconnectAsync</c> 收口在 <see cref="BaseTransport" />（不可覆写的仲裁包装），UDP 客户端实现的是 <c>*CoreAsync</c>。</summary>
[Trait(TestTraits.Kind, TestTraits.Kinds.Unit)]
public class UdpClientTransportAsyncEntryPointTests
{
  /// <summary>取非公开实例方法（核心方法是 protected）。</summary>
  private static MethodInfo CoreMethod(Type type, string name)
  {
    var method = type.GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic);

    Assert.NotNull(method);

    return method;
  }

  [Fact]
  public void AsyncEntryPoints_AreCoreMethodsOnUdpClientTransport()
  {
    // UDP 客户端自己实现三个核心方法
    Assert.Same(typeof(UdpClientTransport), CoreMethod(typeof(UdpClientTransport), "ConnectCoreAsync").DeclaringType);
    Assert.Same(typeof(UdpClientTransport), CoreMethod(typeof(UdpClientTransport), "DisconnectCoreAsync").DeclaringType);
    Assert.Same(typeof(UdpClientTransport), CoreMethod(typeof(UdpClientTransport), "ReconnectCoreAsync").DeclaringType);

    // 公开入口收口在基类且不可覆写：派生类无法绕过仲裁
    var publicConnect = typeof(BaseTransport).GetMethod(nameof(BaseTransport.ConnectAsync));
    Assert.NotNull(publicConnect);
    Assert.False(publicConnect.IsAbstract, "ConnectAsync 不应是抽象方法（仲裁包装）");
    Assert.True(publicConnect.IsFinal, "ConnectAsync 不应可被派生类覆写（仲裁包装）");
    Assert.Same(typeof(BaseTransport), typeof(UdpClientTransport).GetMethod(nameof(UdpClientTransport.ConnectAsync))!.DeclaringType);
    Assert.Same(typeof(BaseTransport), typeof(UdpClientTransport).GetMethod(nameof(UdpClientTransport.DisconnectAsync))!.DeclaringType);
    Assert.Same(typeof(BaseTransport), typeof(UdpClientTransport).GetMethod(nameof(UdpClientTransport.ReconnectAsync))!.DeclaringType);
  }
}

/// <summary>UdpClientTransport 异步入口行为测试（真实 UDP 回环）。</summary>
/// <remarks>公开 UDP 会话服务器绑定端口 0，启动后从 <see cref="UdpSessionServer.LocalEndPoint" /> 取内核分配的实际端口传给客户端，消除 GetFreeUdpPort 的 TOCTOU。</remarks>
[Collection(NetworkSerialCollection.Name)]
[Trait(TestTraits.Kind, TestTraits.Kinds.Network)]
[Trait(TestTraits.IoKind, TestTraits.Ios.Socket)]
public class UdpClientTransportAsyncTests
{
  [NetworkFact]
  public async Task ConnectAsync_PreCancelledToken_Throws()
  {
    // 预取消：不发起真实连接，远端端口只需是合法值（9 = discard）
    var transport = new UdpClientTransport
    {
      RemoteAddress = IPAddress.Loopback,
      RemotePort = 9
    };
    transport.Init();

    try
    {
      using var cts = new CancellationTokenSource();
      cts.Cancel();

      await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await transport.ConnectAsync(cts.Token));
      Assert.False(transport.IsConnected);
    }
    finally
    {
      transport.Dispose();
    }
  }

  [NetworkFact]
  public async Task ConnectAsync_PullMode_SendAndReceiveRoundTrip()
  {
    using var server = new UdpSessionServer(0, new UdpSessionServerOptions { SessionIdleTimeoutMs = 0 });

    var received = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
    var connected = new TaskCompletionSource<ITransport>(TaskCreationOptions.RunContinuationsAsynchronously);
    server.OnSessionConnected += session =>
    {
      session.OnDataReceived += (_, e) => received.TrySetResult(TransportTestSupport.Flatten(e.Data));
      connected.TrySetResult(session);
    };
    await server.StartAsync();

    // 端口 0 由内核分配，使用服务器暴露的实际端口
    var port = (ushort)server.LocalEndPoint!.Port;

    var transport = new UdpClientTransport { RemoteAddress = IPAddress.Loopback, RemotePort = port };
    transport.Init();

    try
    {
      Assert.True(await transport.ConnectAsync());

      // 客户端发往服务端
      await transport.WriteAsync(new byte[] { 0x0A, 0x0B });
      var payload = await received.Task.WaitAsync(TimeSpan.FromSeconds(3));
      Assert.Equal(new byte[] { 0x0A, 0x0B }, payload);

      // 服务端发往客户端：字节进入客户端环形缓冲，由 ReadAsync 显式消费
      var session = await connected.Task.WaitAsync(TimeSpan.FromSeconds(3));
      using (var locked = await session.LockAsync())
      {
        await locked.WriteAsync(new byte[] { 0x01, 0x02, 0x03 });
      }

      var buffer = new byte[8];
      var n = await transport.ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(3));

      Assert.Equal(3, n);
      Assert.Equal(new byte[] { 0x01, 0x02, 0x03 }, buffer[..n]);
    }
    finally
    {
      transport.Dispose();
    }
  }

  [NetworkFact]
  public async Task DisconnectAsync_ThenReInitAndReconnect_Works()
  {
    using var server = new UdpSessionServer(0, new UdpSessionServerOptions { SessionIdleTimeoutMs = 0 });
    await server.StartAsync();
    var port = (ushort)server.LocalEndPoint!.Port;

    var transport = new UdpClientTransport { RemoteAddress = IPAddress.Loopback, RemotePort = port };
    transport.Init();

    try
    {
      Assert.True(await transport.ConnectAsync());

      await transport.DisconnectAsync();
      Assert.False(transport.IsConnected);

      // Init 重复调用不残留旧接收循环与套接字，且之后仍能重连
      transport.Init();
      Assert.True(await transport.ReconnectAsync());
      Assert.True(transport.IsConnected);
      Assert.Equal(TransportState.Connected, transport.State);
    }
    finally
    {
      transport.Dispose();
    }
  }
}
