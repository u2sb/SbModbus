using System.Diagnostics;
using SbModbus.Transports;
using SbModbus.Transports.PipeTransports;

namespace SbModbus.Tests;

/// <summary>读循环停止与等待语义：<c>StopReadLoop</c> 只取消不等待（Disconnect 快速返回、不自等待）；等待放在 Dispose/DisposeAsync 且有界；IAsyncDisposable 声明在 <see cref="BaseTransport" /> 而非接口。</summary>
/// <remarks>同步 Dispose 的有界等待用轮询（见 <c>TransportDisposeWait</c>），且须等读循环真正退出后才返回。</remarks>
[Trait(TestTraits.Kind, TestTraits.Kinds.Transport)]
[Trait(TestTraits.IoKind, TestTraits.Ios.Memory)]
public class StreamTransportLifecycleTests
{
  /// <summary>阻塞读流：忽略取消令牌，只有 Dispose 才释放读（模拟管道 ReadAsync 不响应 ct）。</summary>
  private sealed class StubbornReadStream : Stream
  {
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool IsDisposedByOwner { get; private set; }

    private bool _readEntered;

    /// <summary>读循环是否已进入阻塞读（确定性等待用，替代固定延时）。</summary>
    public bool ReadEntered => Volatile.Read(ref _readEntered);

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
      get => throw new NotSupportedException();
      set => throw new NotSupportedException();
    }

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count) => 0;

    public override ValueTask<int> ReadAsync(Memory<byte> buffer,
      CancellationToken cancellationToken = default) => WaitForReleaseAsync();

    private async ValueTask<int> WaitForReleaseAsync()
    {
      Volatile.Write(ref _readEntered, true);
      await _release.Task.ConfigureAwait(false);
      return 0;
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
      IsDisposedByOwner = true;
      _release.TrySetResult();
      base.Dispose(disposing);
    }
  }

  private static AnonymousPipeTransport CreateBlockedTransport(StubbornReadStream readStream)
  {
    var transport = new AnonymousPipeTransport(readStream, new MemoryStream());
    transport.Init();
    Assert.True(transport.Connect());
    return transport;
  }

  /// <summary>Disconnect 只取消、不等待读循环（读流不响应 ct 时也不阻塞调用方）。</summary>
  [Fact]
  public async Task Disconnect_不等待读循环()
  {
    var readStream = new StubbornReadStream();
    var transport = CreateBlockedTransport(readStream);

    // 让读循环进入阻塞读
    await TestWait.WaitUntilAsync(() => readStream.ReadEntered, description: "读循环应进入阻塞读");

    var started = Stopwatch.StartNew();
    Assert.True(transport.Disconnect());
    started.Stop();

    Assert.True(started.Elapsed < TimeSpan.FromSeconds(1),
      $"Disconnect 耗时 {started.ElapsedMilliseconds}ms——StopReadLoop 不得等待读循环");
    Assert.False(transport.IsConnected);

    // 收尾：Dispose 负责关闭读流并等待循环退出
    await transport.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
  }

  /// <summary>同步 Dispose：关闭读流唤醒循环后有界返回（不会无限挂起）。</summary>
  [Fact]
  public async Task Dispose_阻塞读_有界返回并释放读流()
  {
    var readStream = new StubbornReadStream();
    var transport = CreateBlockedTransport(readStream);

    await TestWait.WaitUntilAsync(() => readStream.ReadEntered, description: "读循环应进入阻塞读");

    var started = Stopwatch.StartNew();
    transport.Dispose();
    started.Stop();

    Assert.True(started.Elapsed < TimeSpan.FromSeconds(3),
      $"Dispose 耗时 {started.ElapsedMilliseconds}ms，疑似等待读循环无上限");
    Assert.True(readStream.IsDisposedByOwner, "Dispose 必须释放读流以唤醒读循环");
  }

  /// <summary>DisposeAsync：先同步释放唤醒读循环，再有界等待其退出；幂等。</summary>
  [Fact]
  public async Task DisposeAsync_阻塞读_有界完成且幂等()
  {
    var readStream = new StubbornReadStream();
    var transport = CreateBlockedTransport(readStream);

    await TestWait.WaitUntilAsync(() => readStream.ReadEntered, description: "读循环应进入阻塞读");

    var started = Stopwatch.StartNew();
    await transport.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
    started.Stop();

    Assert.True(started.Elapsed < TimeSpan.FromSeconds(3));
    Assert.True(readStream.IsDisposedByOwner);

    // 幂等
    await transport.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
  }

  /// <summary>同步 Dispose 的有界等待（轮询实现）返回时，读循环须已真正退出，不因超时未等到而提前返回。</summary>
  /// <remarks>Dispose 走 StopReadLoop：旧循环被显式停止取代后静默退出，不再触发 OnStreamEnded；因此以读循环任务完成作为退出证据。</remarks>
  [Fact]
  public async Task 同步Dispose_返回前有界等待读循环真正退出()
  {
    var readStream = new StubbornReadStream();
    var transport = CreateBlockedTransport(readStream);

    await TestWait.WaitUntilAsync(() => readStream.ReadEntered, description: "读循环应进入阻塞读");

    // Dispose：取消，释放读流唤醒读循环，轮询等待读循环任务完成。
    transport.Dispose();

    Assert.True(transport.ReadLoopTaskForTest is { IsCompleted: true },
      "同步 Dispose 返回时读循环应已真正退出");
  }

  /// <summary>IAsyncDisposable 加在 BaseTransport（供实现者选用），不加在 ITransport（避免破坏外部实现者）。</summary>
  [Fact]
  public void IAsyncDisposable_在BaseTransport而非接口()
  {
    Assert.Contains(typeof(IAsyncDisposable), typeof(BaseTransport).GetInterfaces());
    Assert.DoesNotContain(typeof(IAsyncDisposable), typeof(ITransport).GetInterfaces());

    using var transport = new AnonymousPipeTransport(new StubbornReadStream(), new MemoryStream());
    Assert.IsAssignableFrom<IAsyncDisposable>(transport);
  }
}
