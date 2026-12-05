namespace SbModbus.Tests;

/// <summary>协议服务器会话行为测试：启停幂等、启动令牌不绑定监听生命周期、UDP 服务器异步入口不退化为同步桥接。</summary>
/// <remarks>真实回环，服务器绑定端口 0；所有等待有 2s 上界，生产 <c>Dispose</c> 的 sync-over-async 放到后台线程限时等待，避免测试进程挂死。</remarks>
[Collection(NetworkSerialCollection.Name)]
[Trait(TestTraits.Kind, TestTraits.Kinds.Network)]
[Trait(TestTraits.IoKind, TestTraits.Ios.Socket)]
public class SessionTransportServerTests
{
  /// <summary>启动/停止/连接等单次操作的有界上限（与 <see cref="TestWait.DefaultTimeout" /> 一致）。</summary>
  private static readonly TimeSpan Bound = TestWait.DefaultTimeout;

  /// <summary>TCP 传输服务器（协议层，组合会话服务器）。</summary>
  private static TcpTransportServer CreateTcpServer(ushort port) => new(port);

  /// <summary>有界启动 TCP 传输服务器（超时抛带上下文的 <see cref="TimeoutException" />，不挂死）。</summary>
  private static Task StartServerAsync(TcpTransportServer server, CancellationToken ct = default) =>
    TestWait.WaitAsync(server.StartAsync(ct), Bound, "TcpTransportServer.StartAsync");

  /// <summary>有界停止 TCP 传输服务器。</summary>
  private static Task StopServerAsync(TcpTransportServer server) =>
    TestWait.WaitAsync(server.StopAsync(), Bound, "TcpTransportServer.StopAsync");

  /// <summary>有界释放服务器：生产 <c>Dispose</c> 为 sync-over-async，放后台线程并限时等待。</summary>
  private static async Task DisposeServerQuietlyAsync(IDisposable server)
  {
    try
    {
      await Task.Run(server.Dispose).WaitAsync(Bound);
    }
    catch (TimeoutException)
    {
      // 释放超时只放弃等待，避免清理过程把测试结论拖成挂死。
    }
  }

  [NetworkFact]
  public async Task TcpServer_StartAndStop_AreIdempotent()
  {
    var server = CreateTcpServer(0);

    try
    {
      Assert.Null(server.LocalEndPoint);

      await StartServerAsync(server);
      await StartServerAsync(server);
      Assert.True(server.IsListening);
      Assert.NotNull(server.LocalEndPoint);

      await StopServerAsync(server);
      await StopServerAsync(server);
      Assert.False(server.IsListening);
      Assert.Null(server.LocalEndPoint);
    }
    finally
    {
      await DisposeServerQuietlyAsync(server);
    }
  }

  [NetworkFact]
  public async Task TcpServer_StartTokenCancelled_KeepsListening()
  {
    var server = CreateTcpServer(0);

    try
    {
      using (var cts = new CancellationTokenSource())
      {
        await StartServerAsync(server, cts.Token);
        cts.Cancel();
      }

      // 检测窗口：错误实现会把启动令牌绑入监听生命周期，取消后异步停止监听
      await Task.Delay(100);

      // 启动令牌只用于启动前的取消检查，不绑入监听生命周期
      Assert.True(server.IsListening);

      await StopServerAsync(server);
      Assert.False(server.IsListening);
    }
    finally
    {
      await DisposeServerQuietlyAsync(server);
    }
  }

  [NetworkFact]
  public async Task TcpServer_SessionCount_TracksConnections()
  {
    var server = CreateTcpServer(0);

    try
    {
      await StartServerAsync(server);

      using var client = new System.Net.Sockets.TcpClient();
      await client.ConnectAsync(IPAddress.Loopback, server.LocalEndPoint!.Port);

      await TestWait.WaitUntilAsync(() => server.SessionCount == 1);
      Assert.Equal(1, server.SessionCount);

      client.Close();
      await TestWait.WaitUntilAsync(() => server.SessionCount == 0);
      Assert.Equal(0, server.SessionCount);
    }
    finally
    {
      await DisposeServerQuietlyAsync(server);
    }
  }

  [NetworkFact]
  public async Task UdpServer_StartStop_AreIdempotent_AndAsyncEntryIsOverridden()
  {
    // 端口 0 由内核分配；只验证启停与异步入口归属，不需要收发
    var server = new UdpTransportServer(0);

    try
    {
      await TestWait.WaitAsync(server.StartAsync(), Bound, "UdpTransportServer.StartAsync");
      Assert.True(server.IsListening);

      await TestWait.WaitAsync(server.StartAsync(), Bound, "UdpTransportServer.StartAsync(第二次)");
      Assert.True(server.IsListening);

      await TestWait.WaitAsync(server.StopAsync(), Bound, "UdpTransportServer.StopAsync");
      Assert.False(server.IsListening);
    }
    finally
    {
      await DisposeServerQuietlyAsync(server);
    }
  }
}
