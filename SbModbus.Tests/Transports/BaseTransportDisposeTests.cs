namespace SbModbus.Tests;

/// <summary>
///   BaseTransport 生命周期单元测试。
///   验证 Dispose 与在途读取并发时的行为。
/// </summary>
[Trait(TestTraits.Kind, TestTraits.Kinds.Transport)]
[Trait(TestTraits.IoKind, TestTraits.Ios.Memory)]
public class BaseTransportDisposeTests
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
  }

  [Fact]
  public async Task Dispose_ReadInProgress_ThrowsObjectDisposedException()
  {
    var transport = new FakeTransport();
    var readEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    var readTask = Task.Run(async () =>
    {
      readEntered.TrySetResult();
      try
      {
        var buffer = new byte[16];
        await transport.ReadAsync(buffer);
        return "completed";
      }
      catch (ObjectDisposedException)
      {
        return "disposed";
      }
      catch (OperationCanceledException)
      {
        return "canceled";
      }
    });

    // 确定性地等待读取任务已启动，不依赖固定 Task.Delay(100)：
    // 并行负载下线程池调度可能让 Task.Run 迟迟不开始，导致 Dispose 先于读取发生而偶发失败。
    await readEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));

    // 让 ReadAsync 有机会推进到等待点；即使未推进，Dispose 后读取也会以 ObjectDisposedException 结束：
    // 缓冲区为空时无数据可返回；Dispose 会取消 _disposeCts 并显式唤醒等待者，不会挂起。
    await Task.Yield();

    transport.Dispose();

    var result = await readTask.WaitAsync(TimeSpan.FromSeconds(10));

    Assert.Equal("disposed", result);
  }
}
