using System.Diagnostics;
using SbModbus.Transports.NetTransports;

namespace SbModbus.Tests;

/// <summary>网络传输取消语义：调用方取消时 <see cref="OperationCanceledException" /> 透传；内部生命周期取消或连接失败返回 <see langword="false" />（不抛）；TCP/UDS 的 <c>ReconnectAsync</c> 把 ct 透传给 NetCore，重连期间取消立即生效。</summary>
[Collection(NetworkSerialCollection.Name)]
[Trait(TestTraits.Kind, TestTraits.Kinds.Network)]
[Trait(TestTraits.IoKind, TestTraits.Ios.Socket)]
public class NetTransportCancellationTests
{
  // UDS 路径用短名（108 字符上限；深 TEMP/artifacts 隔离路径会超限，见 TransportTestSupport）
  private static string NewSocketPath() => TransportTestSupport.NewShortSocketPath();

  // TEST-NET-1（RFC 5737）：不可路由，连接尝试通常挂起到超时，用于验证取消/超时路径
  private static TcpClientTransport CreateTcpClient(int connectTimeoutMs = 2000) => new()
  {
    RemoteAddress = IPAddress.Parse("192.0.2.1"),
    RemotePort = 9,
    Options = new TcpClientTransportOptions { ConnectTimeoutMs = connectTimeoutMs }
  };

  /// <summary>调用方进入前已取消：ConnectAsync 透传取消异常。</summary>
  [NetworkFact]
  public async Task TCP_ConnectAsync_调用方取消_透传取消异常()
  {
    using var transport = CreateTcpClient();
    transport.Init();

    using var cts = new CancellationTokenSource();
    await cts.CancelAsync();

    await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
    {
      await transport.ConnectAsync(cts.Token);
    });
  }

  /// <summary>内部失败（连接超时/不可达）按失败返回 false，不把内部取消当调用方取消抛出。</summary>
  [NetworkFact]
  public async Task TCP_ConnectAsync_内部失败_返回false不抛()
  {
    using var transport = CreateTcpClient(connectTimeoutMs: 200);
    transport.Init();

    var connected = await transport.ConnectAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

    Assert.False(connected);
    Assert.False(transport.IsConnected);
  }

  /// <summary><c>ReconnectAsync</c> 须把 ct 透传给 NetCore，重连期间取消立即生效而不等连接超时。</summary>
  [NetworkFact]
  public async Task TCP_ReconnectAsync_重连期间取消_立即透传()
  {
    using var transport = CreateTcpClient(connectTimeoutMs: 2000);
    transport.Init();

    using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
    var started = Stopwatch.StartNew();

    await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
    {
      await transport.ReconnectAsync(cts.Token);
    }).WaitAsync(TimeSpan.FromSeconds(4));

    started.Stop();
    Assert.True(started.Elapsed < TimeSpan.FromSeconds(3),
      $"ReconnectAsync 取消响应耗时 {started.ElapsedMilliseconds}ms，疑似未透传 ct");
  }

  /// <summary>UDP：调用前已取消时 ConnectAsync 透传取消异常。</summary>
  [NetworkFact]
  public async Task UDP_ConnectAsync_调用方取消_透传取消异常()
  {
    using var transport = new UdpClientTransport
    {
      RemoteAddress = IPAddress.Loopback,
      RemotePort = 9
    };
    transport.Init();

    using var cts = new CancellationTokenSource();
    await cts.CancelAsync();

    await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
    {
      await transport.ConnectAsync(cts.Token);
    });
  }

  /// <summary>UDP：内部失败（未配置远端导致无客户端）按失败返回 <see langword="false" />，不抛。</summary>
  [NetworkFact]
  public async Task UDP_ConnectAsync_内部失败_返回false不抛()
  {
    using var transport = new UdpClientTransport();
    transport.Init();

    Assert.False(await transport.ConnectAsync());
    Assert.False(transport.IsConnected);
  }

  /// <summary>UDS：ReconnectAsync 透传调用方取消异常（内部连接失败路径不抛）。</summary>
  [NetworkFact]
  public async Task UDS_ReconnectAsync_调用方取消_透传取消异常()
  {
    using var transport = new UdsClientTransport
    {
      SocketPath = NewSocketPath()
    };
    transport.Init();

    using var cts = new CancellationTokenSource();
    await cts.CancelAsync();

    await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
    {
      await transport.ReconnectAsync(cts.Token);
    });
  }

  /// <summary>UDS：套接字不存在时 ConnectAsync 内部失败返回 <see langword="false" />，不抛。</summary>
  [NetworkFact]
  public async Task UDS_ConnectAsync_内部失败_返回false不抛()
  {
    using var transport = new UdsClientTransport
    {
      SocketPath = NewSocketPath()
    };
    transport.Init();

    var connected = await transport.ConnectAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

    Assert.False(connected);
  }
}
