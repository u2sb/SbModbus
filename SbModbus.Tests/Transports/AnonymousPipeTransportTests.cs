using SbModbus.Transports.PipeTransports;

namespace SbModbus.Tests;

/// <summary>匿名管道传输单元与集成测试：通用模型（CreateServerPipe + CreateClientPipe 句柄配对）与控制台特例（FromConsole）。</summary>
/// <remarks>匿名管道句柄传递是跨进程模型：同进程配对读写可用，但「对端关闭写端后本端 EOF」会因句柄表项共享而 Dispose 挂起，该场景只在真实跨进程下验证。</remarks>
[Collection(TransportSerialCollection.Name)]
[Trait(TestTraits.Kind, TestTraits.Kinds.Transport)]
[Trait(TestTraits.IoKind, TestTraits.Ios.Pipe)]
public class AnonymousPipeTransportTests
{
  [Fact]
  public async Task AnonymousPipe_ServerClientPair_Echo()
  {
    var (serverTransport, readHandle, writeHandle) = AnonymousPipeTransport.CreateServerPipe();
    using var server = serverTransport;
    using var client = AnonymousPipeTransport.CreateClientPipe(readHandle, writeHandle);

    Assert.True(server.Connect());
    Assert.True(client.Connect());

    // server 写入，client 读取。
    await server.WriteAsync(new byte[] { 0x01, 0x02, 0x03 });
    var buf = new byte[16];
    var n = await client.ReadAsync(buf);
    Assert.Equal(3, n);
    Assert.Equal(new byte[] { 0x01, 0x02, 0x03 }, buf[..n]);
  }

  [Fact]
  public async Task AnonymousPipe_WriteRead_Bidirectional()
  {
    var (serverTransport, readHandle, writeHandle) = AnonymousPipeTransport.CreateServerPipe();
    using var server = serverTransport;
    using var client = AnonymousPipeTransport.CreateClientPipe(readHandle, writeHandle);

    server.Connect();
    client.Connect();

    // client 写入，server 读取（拉取：ReadAsync 显式消费）。
    await client.WriteAsync(new byte[] { 0xAA, 0xBB, 0xCC });
    var buf = new byte[16];
    var n = await server.ReadAsync(buf);
    Assert.Equal(3, n);
    Assert.Equal(new byte[] { 0xAA, 0xBB, 0xCC }, buf[..n]);

    // server 写入，client 读取（Pull 模式）。
    await server.WriteAsync(new byte[] { 0x11, 0x22 });
    n = await client.ReadAsync(buf);
    Assert.Equal(2, n);
    Assert.Equal(new byte[] { 0x11, 0x22 }, buf[..n]);
  }

  [Fact]
  public async Task AnonymousPipe_EventPath_DataReceivedCarriesRange()
  {
    // 推送消费：订阅 OnDataReceived 即派发（接收常开，无需再设置模式）。
    var (serverTransport, readHandle, writeHandle) = AnonymousPipeTransport.CreateServerPipe();
    using var server = serverTransport;
    using var client = AnonymousPipeTransport.CreateClientPipe(readHandle, writeHandle);

    server.Connect();
    client.Connect();

    var tcs = new TaskCompletionSource<Sb.Extensions.System.Buffers.RingBufferMemory<byte>>(
      TaskCreationOptions.RunContinuationsAsynchronously);
    server.OnDataReceived += (_, e) => tcs.TrySetResult(e.Data);
    await client.WriteAsync(new byte[] { 0x11, 0x22 });

    var data = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(3));
    Assert.Equal(2, data.Length);
    Assert.Equal(new byte[] { 0x11, 0x22 }, TransportTestSupport.Flatten(data));
  }

  [Fact]
  public void AnonymousPipe_Reconnect_ReturnsFalse()
  {
    var (serverTransport, readHandle, writeHandle) = AnonymousPipeTransport.CreateServerPipe();
    using var server = serverTransport;
    using var client = AnonymousPipeTransport.CreateClientPipe(readHandle, writeHandle);

    Assert.True(client.Connect());
    Assert.False(client.Reconnect());
  }

  [Fact]
  public void AnonymousPipe_FromConsole_RequiresRedirectedStreams()
  {
    if (!Console.IsInputRedirected || !Console.IsOutputRedirected)
    {
      // 典型开发/CI 环境：标准流未重定向，抛 InvalidOperationException。
      Assert.Throws<InvalidOperationException>(() => AnonymousPipeTransport.FromConsole());
    }
    else
    {
      // 环境已重定向：FromConsole 应成功构造（不 Dispose，避免关闭测试进程的标准流）
      var transport = AnonymousPipeTransport.FromConsole();
      Assert.NotNull(transport);
    }
  }
}
