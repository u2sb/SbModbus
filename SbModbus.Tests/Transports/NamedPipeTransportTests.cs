using SbModbus.Transports.PipeTransports;

namespace SbModbus.Tests;

/// <summary>命名管道传输集成测试（进程内 server/client 配对），使用唯一管道名（Guid）避免并行冲突。</summary>
/// <remarks>加入 <c>TransportSerial</c> 串行集合：这些测试使用真实 OS 管道与时序，须串行执行。</remarks>
[Collection(TransportSerialCollection.Name)]
[Trait(TestTraits.Kind, TestTraits.Kinds.Transport)]
[Trait(TestTraits.IoKind, TestTraits.Ios.Pipe)]
public class NamedPipeTransportTests
{
  private static string UniquePipeName() => $"best-test-{Guid.NewGuid():N}";

  [Fact]
  public async Task NamedPipe_ClientConnect_ServerAccepts()
  {
    var pipeName = UniquePipeName();
    using var server = new NamedPipeServerTransport { PipeName = pipeName };
    server.Init();
    var serverTask = server.ConnectAsync().AsTask();

    using var client = new NamedPipeClientTransport { PipeName = pipeName, ConnectTimeoutMs = 3000 };
    client.Init();
    await client.ConnectAsync().AsTask();

    await serverTask.WaitAsync(TimeSpan.FromSeconds(3));

    Assert.True(server.IsConnected);
    Assert.True(client.IsConnected);
  }

  [Fact]
  public async Task NamedPipe_WriteRead_Echo()
  {
    var pipeName = UniquePipeName();
    using var server = new NamedPipeServerTransport { PipeName = pipeName };
    server.Init();
    var serverTask = server.ConnectAsync().AsTask();

    using var client = new NamedPipeClientTransport { PipeName = pipeName, ConnectTimeoutMs = 3000 };
    client.Init();
    await client.ConnectAsync().AsTask();
    await serverTask.WaitAsync(TimeSpan.FromSeconds(3));

    // client 到 server
    await client.WriteAsync(new byte[] { 0x01, 0x02, 0x03 });
    var buf = new byte[16];
    var n = await server.ReadAsync(buf);
    Assert.Equal(3, n);
    Assert.Equal(new byte[] { 0x01, 0x02, 0x03 }, buf[..n]);

    // server 到 client
    await server.WriteAsync(new byte[] { 0xAA, 0xBB });
    n = await client.ReadAsync(buf);
    Assert.Equal(2, n);
    Assert.Equal(new byte[] { 0xAA, 0xBB }, buf[..n]);
  }

  [Fact]
  public async Task NamedPipe_DataReceivedEvent_CarriesRange()
  {
    var pipeName = UniquePipeName();
    using var server = new NamedPipeServerTransport { PipeName = pipeName };
    server.Init();
    var serverTask = server.ConnectAsync().AsTask();

    using var client = new NamedPipeClientTransport { PipeName = pipeName, ConnectTimeoutMs = 3000 };
    client.Init();
    await client.ConnectAsync().AsTask();
    await serverTask.WaitAsync(TimeSpan.FromSeconds(3));

    var tcs = new TaskCompletionSource<Sb.Extensions.System.Buffers.RingBufferMemory<byte>>(
      TaskCreationOptions.RunContinuationsAsynchronously);
    server.OnDataReceived += (_, e) => tcs.TrySetResult(e.Data);

    await client.WriteAsync(new byte[] { 0xDE, 0xAD, 0xBE, 0xEF });

    var data = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(3));
    Assert.Equal(4, data.Length);
    Assert.Equal(new byte[] { 0xDE, 0xAD, 0xBE, 0xEF }, TransportTestSupport.Flatten(data));
  }

  [Fact]
  public async Task NamedPipe_ServerDisconnect_ClientDetectsEOF()
  {
    var pipeName = UniquePipeName();
    using var server = new NamedPipeServerTransport { PipeName = pipeName };
    server.Init();
    var serverTask = server.ConnectAsync().AsTask();

    using var client = new NamedPipeClientTransport { PipeName = pipeName, ConnectTimeoutMs = 3000 };
    client.Init();
    await client.ConnectAsync().AsTask();
    await serverTask.WaitAsync(TimeSpan.FromSeconds(3));

    var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    client.OnConnectStateChanged += (sender, connected) =>
    {
      if (!connected)
      {
        tcs.TrySetResult(true);
      }
    };

    server.Disconnect();

    var disconnected = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(3));
    Assert.True(disconnected);
    Assert.False(client.IsConnected);
  }

  [Fact]
  public async Task NamedPipe_ServerReconnect_AcceptsAgain()
  {
    var pipeName = UniquePipeName();
    using var server = new NamedPipeServerTransport { PipeName = pipeName };
    server.Init();

    // 第一次连接
    var serverTask = server.ConnectAsync().AsTask();
    using (var client = new NamedPipeClientTransport { PipeName = pipeName, ConnectTimeoutMs = 3000 })
    {
      client.Init();
      await client.ConnectAsync().AsTask();
      await serverTask.WaitAsync(TimeSpan.FromSeconds(3));
      Assert.True(server.IsConnected);
    }

    // 断开当前客户端后，服务器可再次等待新客户端
    server.Disconnect();
    Assert.False(server.IsConnected);

    var serverTask2 = server.ConnectAsync().AsTask();
    using var client2 = new NamedPipeClientTransport { PipeName = pipeName, ConnectTimeoutMs = 3000 };
    client2.Init();
    await client2.ConnectAsync().AsTask();
    await serverTask2.WaitAsync(TimeSpan.FromSeconds(3));

    Assert.True(server.IsConnected);
    Assert.True(client2.IsConnected);
  }

  [Fact]
  public async Task NamedPipe_MultipleWrites_OrderPreserved()
  {
    var pipeName = UniquePipeName();
    using var server = new NamedPipeServerTransport { PipeName = pipeName };
    server.Init();
    var serverTask = server.ConnectAsync().AsTask();

    using var client = new NamedPipeClientTransport { PipeName = pipeName, ConnectTimeoutMs = 3000 };
    client.Init();
    await client.ConnectAsync().AsTask();
    await serverTask.WaitAsync(TimeSpan.FromSeconds(3));

    byte[] p1 = [0x01, 0x02, 0x03, 0x04];
    byte[] p2 = [0x05, 0x06];
    byte[] p3 = [0x07, 0x08, 0x09, 0x0A, 0x0B];
    await client.WriteAsync(p1);
    await client.WriteAsync(p2);
    await client.WriteAsync(p3);

    var expected = p1.Concat(p2).Concat(p3).ToArray();
    var got = new byte[expected.Length];
    var read = 0;
    while (read < expected.Length)
    {
      var n = await server.ReadAsync(got.AsMemory(read));
      Assert.True(n > 0);
      read += n;
    }

    Assert.Equal(expected, got);
  }
}
