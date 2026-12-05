using SbModbus.Transports.PipeTransports;

namespace SbModbus.Tests;

/// <summary>
///   <see cref="ConnectedTransportBase" /> / <see cref="StreamTransportBase" /> 行为测试：
///   连接时清空残留缓冲、读循环结束只通知一次、以及服务器反复重连后读循环仍随连接重启。
/// </summary>
[Collection(TransportSerialCollection.Name)]
[Trait(TestTraits.Kind, TestTraits.Kinds.Transport)]
[Trait(TestTraits.IoKind, TestTraits.Ios.Pipe)]
public class TransportBasesTests
{
  private static string NewPipeName() => $"sb-pipe-{Guid.NewGuid():N}";

  [Fact]
  public async Task ConnectedTransportBase_Connect_ClearsStaleBuffer()
  {
    var pipeName = NewPipeName();
    using var server = new NamedPipeServerTransport { PipeName = pipeName };
    server.Init();
    var firstConnection = server.ConnectAsync().AsTask();

    using var client = new NamedPipeClientTransport { PipeName = pipeName, ConnectTimeoutMs = 3000 };
    client.Init();
    await client.ConnectAsync().AsTask();
    await firstConnection.WaitAsync(TimeSpan.FromSeconds(3));

    // 先让旧连接的字节进入服务器接收缓冲，再断开、重连
    await client.WriteAsync(new byte[] { 0xAA, 0xBB });
    await Task.Delay(100);
    server.Disconnect();
    await Task.Delay(50);

    var secondConnection = server.ConnectAsync().AsTask();
    using var client2 = new NamedPipeClientTransport { PipeName = pipeName, ConnectTimeoutMs = 3000 };
    client2.Init();
    await client2.ConnectAsync().AsTask();
    await secondConnection.WaitAsync(TimeSpan.FromSeconds(3));

    await client2.WriteAsync(new byte[] { 0x01 });

    var buffer = new byte[8];
    var n = await server.ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(3));

    // 只应读到新连接的字节：残留的 0xAA/0xBB 已被 MarkConnected 清空
    Assert.Equal(1, n);
    Assert.Equal(0x01, buffer[0]);
  }

  [Fact]
  public async Task StreamTransportBase_ReadLoopEnded_RaisesDisconnectOnce()
  {
    var pipeName = NewPipeName();
    using var server = new NamedPipeServerTransport { PipeName = pipeName };
    server.Init();
    var connection = server.ConnectAsync().AsTask();

    using var client = new NamedPipeClientTransport { PipeName = pipeName, ConnectTimeoutMs = 3000 };
    client.Init();
    await client.ConnectAsync().AsTask();
    await connection.WaitAsync(TimeSpan.FromSeconds(3));

    var boolCount = 0;
    var stateCount = 0;
    server.OnConnectStateChanged += (sender, connected) =>
    {
      if (!connected)
      {
        Interlocked.Increment(ref boolCount);
      }
    };
    server.OnStateChanged += (sender, state) =>
    {
      if (state == TransportState.Disconnected)
      {
        Interlocked.Increment(ref stateCount);
      }
    };

    client.Disconnect();
    await Task.Delay(300);

    // 读循环结束与显式断开竞态时，两种通知都只能各发一次
    Assert.Equal(1, Volatile.Read(ref boolCount));
    Assert.Equal(1, Volatile.Read(ref stateCount));
    Assert.False(server.IsConnected);
  }

  [Fact]
  public async Task StreamTransportBase_ServerReconnect_StartsNewReadLoop()
  {
    var pipeName = NewPipeName();
    using var server = new NamedPipeServerTransport { PipeName = pipeName };
    server.Init();

    for (var i = 0; i < 3; i++)
    {
      var connection = server.ConnectAsync().AsTask();

      using var client = new NamedPipeClientTransport { PipeName = pipeName, ConnectTimeoutMs = 3000 };
      client.Init();
      Assert.True(await client.ConnectAsync());
      await connection.WaitAsync(TimeSpan.FromSeconds(3));

      await client.WriteAsync(new byte[] { (byte)(0x10 + i) });

      var buffer = new byte[4];
      var n = await server.ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(3));

      Assert.Equal(1, n);
      Assert.Equal((byte)(0x10 + i), buffer[0]);

      client.Disconnect();
      await Task.Delay(50);
      server.Disconnect();
    }
  }
}
