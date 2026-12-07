using SbModbus.PipeStream;

namespace SbModbus.Tests;

/// <summary>命名管道服务器重连健壮性：客户端连接后立即断开时，服务器每次都感知断开并重新等待连接，自动重连 <c>ConnectAsync()</c> 须成功。</summary>
/// <remarks>
///   零延迟下逐轮校验并统计重连返回值；守护的不变量是断开通知不会被状态记账吞掉，
///   且下一轮客户端连接必定成功（= 服务器确实重新等待了连接）。
///   传输层重连仲裁接管后，若"刚连上就对端已关闭"的断开发生在某次 rearm 的连接核心结算之前，
///   该次 rearm 会被作废并以 <see cref="OperationCanceledException" /> 结束（矩阵：强制断开 → owner 取消）；
///   此时新的断开通知会再发起一次 rearm，故 OCE 计为"被取代"而不是失败。
/// </remarks>
[Collection(TransportSerialCollection.Name)]
[Trait(TestTraits.Kind, TestTraits.Kinds.Transport)]
[Trait(TestTraits.IoKind, TestTraits.Ios.Pipe)]
public class NamedPipeReconnectRobustnessTests
{
  [Fact]
  public async Task NamedPipe_ImmediateConnectDisconnect_ServerDetectsEveryDisconnect()
  {
    var pipeName = $"sb-reconnect-{Guid.NewGuid():N}";
    using var server = new NamedPipeServerTransport { PipeName = pipeName };
    server.Init();

    var disconnectCount = 0;
    var rearmCalls = 0;
    var rearmFailures = 0;
    var rearmSuperseded = 0;
    var rearmSequence = new List<bool>();
    var rearmErrors = new List<string>();

    async Task RearmAsync()
    {
      try
      {
        var ok = await server.ConnectAsync();
        lock (rearmSequence)
        {
          rearmSequence.Add(ok);
        }

        if (!ok)
        {
          Interlocked.Increment(ref rearmFailures);
        }
      }
      catch (OperationCanceledException)
      {
        // 本次 rearm 的连接被后续断开（链路已断）作废：由新的断开通知再次发起 rearm，不计为失败
        Interlocked.Increment(ref rearmSuperseded);
      }
      catch (Exception ex)
      {
        Interlocked.Increment(ref rearmFailures);
        lock (rearmSequence)
        {
          rearmSequence.Add(false);
          rearmErrors.Add(ex.GetType().Name + ": " + ex.Message);
        }

        System.Diagnostics.Debug.WriteLine($"rearm threw: {ex.GetType().Name}: {ex.Message}");
      }
    }

    server.OnConnectStateChanged += (sender, connected) =>
    {
      if (!connected)
      {
        Interlocked.Increment(ref disconnectCount);
        Interlocked.Increment(ref rearmCalls);

        // 与 M2 一致：在断开通知栈上同步发起重连（不 offload）
        _ = RearmAsync();
      }
    };

    _ = server.ConnectAsync();

    using var client = new NamedPipeClientTransport { PipeName = pipeName, ConnectTimeoutMs = 3000 };
    client.Init();

    for (var i = 0; i < 10; i++)
    {
      var connected = await client.ReconnectAsync();

      string seq;
      lock (rearmSequence)
      {
        seq = string.Join(",", rearmSequence.Select(b => b ? "T" : "F"));
      }

      Assert.True(connected,
        $"iteration {i}: client reconnect failed; disconnects={disconnectCount}, rearmCalls={rearmCalls}, rearmFails={rearmFailures}, rearmSeq=[{seq}]");

      client.Disconnect();

      // 有界等待服务器感知断开（最多 500ms，TestWait 条件轮询）
      var expected = i + 1;
      await TestWait.WaitUntilAsync(() => Volatile.Read(ref disconnectCount) >= expected,
        TimeSpan.FromMilliseconds(500));

      Assert.True(Volatile.Read(ref disconnectCount) >= expected,
        $"iteration {i}: server did not detect disconnect; disconnects={disconnectCount}, rearmCalls={rearmCalls}, rearmFails={rearmFailures}");
    }

    Assert.Equal(0, Volatile.Read(ref rearmFailures));
    Assert.Empty(rearmErrors);

    // 被取代的 rearm 必须有新的断开通知接续（否则服务器会停在"无人等待连接"的状态）
    Assert.True(rearmCalls >= Volatile.Read(ref rearmSuperseded));
  }

  /// <summary>已连接状态下直接重连：静默拆除后重建，不能因仲裁门作废自身令牌而以取消结束。</summary>
  [Fact]
  public async Task NamedPipe_ReconnectWhileConnected_Succeeds()
  {
    var pipeName = $"sb-reconnect-connected-{Guid.NewGuid():N}";
    using var server = new NamedPipeServerTransport { PipeName = pipeName };
    server.Init();

    // 真实用法：断开通知里重新等待连接（命名管道重连需要服务端处于等待状态）
    server.OnConnectStateChanged += (sender, connected) =>
    {
      if (!connected)
      {
        _ = server.ConnectAsync().AsTask();
      }
    };

    var waiting = server.ConnectAsync().AsTask();
    using var client = new NamedPipeClientTransport { PipeName = pipeName, ConnectTimeoutMs = 3000 };
    client.Init();

    Assert.True(await client.ConnectAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
    Assert.True(await waiting.WaitAsync(TimeSpan.FromSeconds(5)));

    // 客户端：已连接 → 重连（原先会抛 TaskCanceledException）
    Assert.True(await client.ReconnectAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
    Assert.True(client.IsConnected);

    // 服务端：已连接 → 重连需拆掉当前客户端并等待下一条连接
    var serverReconnect = server.ReconnectAsync().AsTask();
    using var next = new NamedPipeClientTransport { PipeName = pipeName, ConnectTimeoutMs = 5000 };
    next.Init();

    Assert.True(await next.ConnectAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
    Assert.True(await serverReconnect.WaitAsync(TimeSpan.FromSeconds(5)));
    Assert.True(server.IsConnected);
  }
}
