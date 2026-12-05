namespace SbModbus.Tests;

/// <summary><see cref="TransportReader.WaitForDataAsync" />：等待下一次提交、不移动 Head、取消与释放语义。</summary>
[Trait(TestTraits.Kind, TestTraits.Kinds.Transport)]
public sealed class TransportReaderWaitTests
{
  /// <summary>最小内存传输：Push 提交接收数据。</summary>
  private sealed class WaitTransport : BaseTransport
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

    public void Push(ReadOnlySpan<byte> data) => ReceiveData(data);
  }

  /// <summary>已有提交但尚未消费：等待立即完成，且不移动 Head（Peek 仍能读到全部字节）。</summary>
  [Fact]
  public async Task 已有提交未消费_立即完成_且不移动Head()
  {
    using var transport = new WaitTransport();
    using var reader = transport.OpenReader();
    transport.Push([1, 2, 3]);

    await reader.WaitForDataAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    Assert.Equal(3, reader.BufferedBytes);
    var window = await reader.PeekAsync(3);
    Assert.Equal([1, 2, 3], window.First.ToArray());
  }

  /// <summary>等待期间有新提交：唤醒等待者，不丢唤醒。</summary>
  [Fact]
  public async Task 等待中提交_唤醒等待者()
  {
    using var transport = new WaitTransport();
    using var reader = transport.OpenReader();

    var wait = reader.WaitForDataAsync().AsTask();
    Assert.False(wait.IsCompleted);

    transport.Push([0x42]);
    await wait.WaitAsync(TimeSpan.FromSeconds(2));

    Assert.Equal(1, reader.BufferedBytes);
  }

  /// <summary>取消令牌生效：不修改缓冲。</summary>
  [Fact]
  public async Task 取消令牌生效()
  {
    using var transport = new WaitTransport();
    using var reader = transport.OpenReader();
    using var cts = new CancellationTokenSource(50);

    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.WaitForDataAsync(cts.Token).AsTask());
  }

  /// <summary>传输已释放：抛 <see cref="ObjectDisposedException" />（与 Peek 一致）。</summary>
  [Fact]
  public async Task 传输释放_抛ObjectDisposedException()
  {
    var transport = new WaitTransport();
    using var reader = transport.OpenReader();
    transport.Dispose();

    await Assert.ThrowsAsync<ObjectDisposedException>(() => reader.WaitForDataAsync().AsTask());
  }
}
