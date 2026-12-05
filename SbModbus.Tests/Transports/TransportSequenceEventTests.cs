using Sb.Extensions.System.Buffers;
using SbModbus.Transports;

namespace SbModbus.Tests;

/// <summary>
///   传输层接收事件（统一事件模型）：事件参数携带本次新增区间的 <see cref="RingBufferMemory{T}" /> 视图，
///   环形缓冲绕圈时为真正的两段；订阅不补发历史数据，历史字节仍可从接收环读取。
/// </summary>
[Trait(TestTraits.Kind, TestTraits.Kinds.Transport)]
[Trait(TestTraits.IoKind, TestTraits.Ios.Memory)]
public class TransportSequenceEventTests
{
  private sealed class FakeTransport : BaseTransport
  {
    private bool _connected;

    internal FakeTransport(int capacity)
    {
      ReceiveCapacity = capacity;
    }

    public override bool IsConnected => _connected;

    public override void Init()
    {
    }

    protected override ValueTask<bool> ConnectCoreAsync(CancellationToken ct)
    {
      _connected = true;
      return ValueTask.FromResult(true);
    }

    protected override ValueTask DisconnectCoreAsync(CancellationToken ct)
    {
      _connected = false;
      return ValueTask.CompletedTask;
    }

    protected override ValueTask<bool> ReconnectCoreAsync(CancellationToken ct) => ValueTask.FromResult(true);

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) =>
      ValueTask.CompletedTask;

    public void PushReceive(ReadOnlySpan<byte> data) => ReceiveData(data);
  }

  private static byte[] Flatten(in RingBufferMemory<byte> window)
  {
    var result = new byte[window.Length];
    window.First.Span.CopyTo(result);
    window.Second.Span.CopyTo(result.AsSpan(window.First.Length));
    return result;
  }

  [Fact]
  public async Task Data_ContinuousBuffer_IsSingleSegment()
  {
    using var transport = new FakeTransport(16);
    var tcs = new TaskCompletionSource<RingBufferMemory<byte>>(TaskCreationOptions.RunContinuationsAsynchronously);
    transport.OnDataReceived += (_, e) => tcs.TrySetResult(e.Data);

    transport.PushReceive([1, 2, 3]);

    var data = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Assert.True(data.Second.IsEmpty);
    Assert.Equal(3, data.Length);
    Assert.Equal(new byte[] { 1, 2, 3 }, Flatten(data));
  }

  [Fact]
  public async Task Data_WrappedBuffer_IsTwoSegments()
  {
    using var transport = new FakeTransport(16);

    // 先写 10 字节，再读走 6 字节：Head 移到 6、剩 4 字节；随后再写 8 字节即绕圈
    transport.PushReceive([0, 1, 2, 3, 4, 5, 6, 7, 8, 9]);
    var consumed = new byte[6];
    Assert.Equal(6, await transport.ReadAsync(consumed));

    var tcs = new TaskCompletionSource<RingBufferMemory<byte>>(TaskCreationOptions.RunContinuationsAsynchronously);
    transport.OnDataReceived += (_, e) => tcs.TrySetResult(e.Data);

    transport.PushReceive([0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0xA6, 0xA7]);

    var data = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Assert.False(data.Second.IsEmpty);
    Assert.Equal(8, data.Length);

    // 事件只携带本次新增区间，不含历史未消费的残帧
    Assert.Equal(
      new byte[] { 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0xA6, 0xA7 },
      Flatten(data));
  }

  [Fact]
  public void Data_SubscribingAfterBytesArrived_DoesNotReplayHistory()
  {
    using var transport = new FakeTransport(16);
    var invoked = 0;

    transport.PushReceive([1, 2]);
    transport.OnDataReceived += (_, _) => invoked++;
    transport.PushReceive([3, 4]);

    // 事件只通知新到达的数据，不补发订阅前已缓冲的 [1, 2]
    Assert.Equal(1, invoked);
  }

  [Fact]
  public async Task Data_SubscribingAfterBytesArrived_HistoryStillReadable()
  {
    using var transport = new FakeTransport(16);

    transport.PushReceive([1, 2]);
    transport.OnDataReceived += (_, _) => { };
    transport.PushReceive([3, 4]);

    var buffer = new byte[4];
    var read = await transport.ReadAsync(buffer);
    Assert.Equal(4, read);
    Assert.Equal(new byte[] { 1, 2, 3, 4 }, buffer);
  }
}
