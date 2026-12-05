using Sb.Extensions.System.Buffers;

namespace SbModbus.Tests;

/// <summary>
///   BaseTransport 接收事件（ReceiveData / DataReceivedHandler）单元测试。
///   验证事件参数只携带本次新增区间，以及多处理器之间的异常隔离。
/// </summary>
[Trait(TestTraits.Kind, TestTraits.Kinds.Transport)]
[Trait(TestTraits.IoKind, TestTraits.Ios.Memory)]
public class BaseTransportReceiveDataTests
{
  private sealed class FakeTransport : BaseTransport
  {
    public override bool IsConnected => true;

    public override void Init()
    {
    }

    protected override ValueTask<bool> ConnectCoreAsync(CancellationToken ct) => ValueTask.FromResult(true);

    protected override ValueTask DisconnectCoreAsync(CancellationToken ct) => ValueTask.CompletedTask;

    protected override ValueTask<bool> ReconnectCoreAsync(CancellationToken ct) => ValueTask.FromResult(true);

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) =>
      ValueTask.CompletedTask;

    public void PushReceive(ReadOnlySpan<byte> data) => ReceiveData(data);

    public void PushSend(ReadOnlyMemory<byte> data) => DataSent(this, data);

    public void PushConnectStateChanged(bool isConnected) => ConnectStateChanged(this, isConnected);
  }

  private static byte[] Flatten(in RingBufferMemory<byte> window)
  {
    var result = new byte[window.Length];
    window.First.Span.CopyTo(result);
    window.Second.Span.CopyTo(result.AsSpan(window.First.Length));
    return result;
  }

  [Fact]
  public async Task ReceiveData_EventReceived_CarriesNewInterval()
  {
    var transport = new FakeTransport();
    var tcs = new TaskCompletionSource<RingBufferMemory<byte>>(TaskCreationOptions.RunContinuationsAsynchronously);
    transport.OnDataReceived += (_, e) => tcs.TrySetResult(e.Data);

    transport.PushReceive([0x01, 0x02, 0x03, 0x04]);

    var data = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Assert.Equal(4, data.Length);
    Assert.Equal([0x01, 0x02, 0x03, 0x04], Flatten(data));
  }

  [Fact]
  public async Task ReceiveData_TwoBatches_SecondEventCarriesOnlyNewBytes()
  {
    var transport = new FakeTransport();
    var batches = new List<byte[]>();
    var tcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
    transport.OnDataReceived += (_, e) =>
    {
      batches.Add(Flatten(e.Data));
      if (batches.Count == 2)
      {
        tcs.TrySetResult(0);
      }
    };

    transport.PushReceive([0x01, 0x02, 0x03]);
    transport.PushReceive([0x04, 0x05]);

    await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Assert.Equal([0x01, 0x02, 0x03], batches[0]);
    Assert.Equal([0x04, 0x05], batches[1]);
  }

  [Fact]
  public async Task ReceiveData_HandlerCanReadDataViaEventArgs()
  {
    var transport = new FakeTransport();
    var tcs = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
    transport.OnDataReceived += (_, e) => tcs.TrySetResult(Flatten(e.Data));

    transport.PushReceive([0xAA, 0xBB, 0xCC]);

    var data = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Assert.Equal([0xAA, 0xBB, 0xCC], data);
  }

  [Fact]
  public void ReceiveData_OneHandlerThrows_OtherHandlersStillInvoked()
  {
    var transport = new FakeTransport();
    var invoked = new List<int>();
    transport.OnDataReceived += (_, _) => throw new InvalidOperationException("boom");
    transport.OnDataReceived += (_, _) => invoked.Add(1);

    transport.PushReceive([0xAA]);

    Assert.Single(invoked);
  }

  [Fact]
  public async Task ReceiveData_WithoutSubscriber_DataStaysReadable()
  {
    // 统一接收：没有订阅者时不产生回调，但字节仍进入接收环供 ReadAsync / OpenReader 消费
    var transport = new FakeTransport();

    transport.PushReceive([0xAA]);

    Assert.Equal(1, transport.BufferedBytes);
    var buffer = new byte[4];
    Assert.Equal(1, await transport.ReadAsync(buffer));
    Assert.Equal(0xAA, buffer[0]);
  }

  [Fact]
  public void DataSent_OneHandlerThrows_OtherHandlersStillInvoked()
  {
    var transport = new FakeTransport();
    var invoked = new List<int>();
    transport.OnDataSent += (sender, data) => throw new InvalidOperationException("boom");
    transport.OnDataSent += (sender, data) => invoked.Add(1);

    transport.PushSend(new byte[] { 0xAA });

    Assert.Single(invoked);
  }

  [Fact]
  public void ConnectStateChanged_OneHandlerThrows_OtherHandlersStillInvoked()
  {
    var transport = new FakeTransport();
    var invoked = new List<int>();
    transport.OnConnectStateChanged += (sender, state) => throw new InvalidOperationException("boom");
    transport.OnConnectStateChanged += (sender, state) => invoked.Add(1);

    transport.PushConnectStateChanged(true);

    Assert.Single(invoked);
  }
}
