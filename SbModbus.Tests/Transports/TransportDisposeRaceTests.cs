namespace SbModbus.Tests;

/// <summary>读循环退出与同步/异步 Dispose 的竞态场景：不产生未观察异常、Dispose 有界返回、退出路径异常不逃逸。</summary>
/// <remarks>同步 Dispose 若以 <c>task.Wait(timeout)</c> 搭配 MRE 完成动作，超时后 MRE 已释放，读循环恰在窗口内完成会访问已释放句柄并从完成线程逃逸；当前实现采用轮询等待并用 try/catch 兜住 <c>OnStreamEnded</c>。</remarks>
[Collection(TransportSerialCollection.Name)]
[Trait(TestTraits.Kind, TestTraits.Kinds.Transport)]
[Trait(TestTraits.IoKind, TestTraits.Ios.Memory)]
public sealed class TransportDisposeRaceTests
{
  private const int Iterations = 50;

  /// <summary>观测 <see cref="TaskScheduler.UnobservedTaskException" />（仅测试侧），只统计读循环相关异常。</summary>
  private sealed class UnobservedExceptionMonitor : IDisposable
  {
    private readonly List<Exception> _readLoopExceptions = new();

    public UnobservedExceptionMonitor()
    {
      TaskScheduler.UnobservedTaskException += OnUnobserved;
    }

    /// <summary>读循环相关未观察异常数量（其它并行测试的异常不计入）。</summary>
    public int ReadLoopExceptionCount
    {
      get
      {
        lock (_readLoopExceptions)
        {
          return _readLoopExceptions.Count;
        }
      }
    }

    /// <summary>强制终结 + GC，让"未观察异常"立即暴露（否则要等 TaskExceptionHolder 终结）。</summary>
    public void ForceFinalization()
    {
      GC.Collect();
      GC.WaitForPendingFinalizers();
      GC.Collect();
    }

    public void Dispose() => TaskScheduler.UnobservedTaskException -= OnUnobserved;

    private void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs e)
    {
      foreach (var exception in e.Exception.InnerExceptions)
      {
        if (exception.StackTrace is not { } stackTrace ||
            (!stackTrace.Contains(nameof(StreamTransportBase), StringComparison.Ordinal) &&
             !stackTrace.Contains("ReadLoopAsync", StringComparison.Ordinal)))
        {
          continue;
        }

        lock (_readLoopExceptions)
        {
          _readLoopExceptions.Add(exception);
        }
      }

      // 观察掉此异常（其它并行测试的异常不影响测试结论，也不升级为进程级事件）
      e.SetObserved();
    }
  }

  /// <summary>
  ///   可门控读流：<see cref="ReadAsync(Memory{byte}, CancellationToken)" /> 阻塞到 <see cref="Release" />
  ///   或 <see cref="Dispose"/>，模拟"读循环卡在阻塞读、对端刚关闭/介质刚释放"。
  /// </summary>
  private sealed class GatedReadStream : Stream
  {
    private readonly TaskCompletionSource<bool> _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _readCalls;

    /// <summary>为 true 时放行后抛 <see cref="IOException" />（模拟介质失效/句柄无效），否则返回 0（EOF）。</summary>
    public bool ThrowOnRead { get; init; }

    public int ReadCalls => Volatile.Read(ref _readCalls);

    public void Release() => _gate.TrySetResult(true);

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

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
      WaitForReleaseAsync();

    private async ValueTask<int> WaitForReleaseAsync()
    {
      Interlocked.Increment(ref _readCalls);
      await _gate.Task.ConfigureAwait(false);

      return ThrowOnRead ? throw new IOException("模拟介质失效（句柄无效）") : 0;
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
      _gate.TrySetResult(true);
      base.Dispose(disposing);
    }
  }

  /// <summary>最小 <see cref="StreamTransportBase" /> 派生：与真实管道传输同构，Dispose 时先取消、再释放介质唤醒读循环、再有界等待读循环退出；可让 <see cref="OnStreamEnded" /> 抛指定异常以验证退出路径兜底。</summary>
  private sealed class RaceTransport : StreamTransportBase
  {
    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly GatedReadStream _readStream;

    public RaceTransport(GatedReadStream readStream, int stopWaitMs, Func<Exception>? endExceptionFactory = null)
    {
      _readStream = readStream;
      ReadLoopStopWaitMs = stopWaitMs;
      EndExceptionFactory = endExceptionFactory;
    }

    /// <summary>读循环退出（<see cref="OnStreamEnded" /> 已进入）信号。</summary>
    public Task Ended => _ended.Task;

    /// <summary>非 null 时 <see cref="OnStreamEnded" /> 在通知前抛出该异常（模拟并发释放导致的 ODE/IOException）。</summary>
    public Func<Exception>? EndExceptionFactory { get; }

    protected override Stream? ReadStream => _readStream;

    public override void Init()
    {
    }

    protected override ValueTask<bool> ConnectCoreAsync(CancellationToken ct)
    {
      if (IsConnected)
      {
        return ValueTask.FromResult(true);
      }

      MarkConnected();
      return ValueTask.FromResult(true);
    }

    protected override ValueTask DisconnectCoreAsync(CancellationToken ct)
    {
      if (IsMarkedDisconnected)
      {
        return ValueTask.CompletedTask;
      }

      MarkDisconnected();
      return ValueTask.CompletedTask;
    }

    protected override ValueTask<bool> ReconnectCoreAsync(CancellationToken ct) => ValueTask.FromResult(false);

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) =>
      ValueTask.CompletedTask;

    protected override void OnDispose()
    {
      StopReadLoop();

      // 等价于真实管道传输 OnDispose 里的 CloseStream：关闭介质唤醒阻塞读（读循环随即 EOF 退出）
      _readStream.Release();

      // 基类：再次取消（幂等）并用轮询有界等待读循环真正退出。
      base.OnDispose();
    }

    protected override void OnStreamEnded()
    {
      _ended.TrySetResult();

      if (EndExceptionFactory is not null)
      {
        throw EndExceptionFactory();
      }

      base.OnStreamEnded();
    }
  }

  private static IEnumerable<Func<Exception>> EndExceptionFactories()
  {
    yield return () => new ObjectDisposedException("simulated-transport");
    yield return () => new IOException("模拟句柄无效");
    yield return () => new InvalidOperationException("模拟退出路径上的状态错误");
  }

  /// <summary>读循环退出（对端关闭或介质释放）与同步/异步 Dispose 高频竞争：不产生未观察异常。</summary>
  [Fact]
  public async Task Dispose_与对端关闭竞争_五十次_无未观察异常()
  {
    using var monitor = new UnobservedExceptionMonitor();

    for (var i = 0; i < Iterations; i++)
    {
      var stream = new GatedReadStream();

      // 一半迭代用极短上限（放大"超时窗口内读循环完成"的竞态窗口），一半用默认上限。
      var transport = new RaceTransport(stream, stopWaitMs: i % 2 == 0 ? 1 : 1000);
      transport.Init();
      Assert.True(transport.Connect());

      await TestWait.WaitUntilAsync(
        () => stream.ReadCalls > 0,
        description: "读循环应进入阻塞读");

      // 与 Dispose 并发触发"对端关闭/介质释放"：这就是基线完成线程竞态的触发窗口。
      var peerClose = Task.Run(stream.Release);

      if (i % 3 == 0)
      {
        await TestWait.WaitAsync(transport.DisposeAsync(), description: $"第 {i} 次 DisposeAsync");
      }
      else
      {
        transport.Dispose();
      }

      await TestWait.WaitAsync(peerClose, description: $"第 {i} 次对端关闭");

      // Dispose 与对端关闭竞争时，Dispose 可能先 StopReadLoop 取代旧循环（静默退出，不触发 OnStreamEnded）；
      // 两种情况都以读循环任务完成为退出证据。
      await TestWait.WaitAsync(
        transport.ReadLoopTaskForTest ?? Task.CompletedTask,
        description: $"第 {i} 次读循环退出");
    }

    monitor.ForceFinalization();
    Assert.Equal(0, monitor.ReadLoopExceptionCount);
  }

  /// <summary>轮询有界等待仍须等到读循环真正退出才返回：Dispose 返回时读循环任务已完成。</summary>
  /// <remarks>Dispose 走 StopReadLoop：旧循环被显式停止取代后静默退出，不再触发 OnStreamEnded；因此以读循环任务完成作为退出证据。</remarks>
  [Fact]
  public async Task 同步Dispose_返回前有界等待读循环真正退出()
  {
    var stream = new GatedReadStream();
    var transport = new RaceTransport(stream, stopWaitMs: 1000);
    transport.Init();
    Assert.True(transport.Connect());

    await TestWait.WaitUntilAsync(
      () => stream.ReadCalls > 0,
      description: "读循环应进入阻塞读");

    // Dispose 内部：取消，释放介质唤醒读循环，轮询等待其真正退出。
    transport.Dispose();

    Assert.True(transport.ReadLoopTaskForTest is { IsCompleted: true },
      "同步 Dispose 返回时读循环应已真正退出");
  }

  /// <summary>
  ///   <see cref="OnStreamEnded" /> 在退出路径抛 ODE/IOException/其它异常：必须被读循环吞掉并记录，
  ///   不逃逸到线程池（否则进程崩溃），且之后的 Dispose/DisposeAsync 仍正常（幂等）。
  /// </summary>
  [Fact]
  public async Task OnStreamEnded_抛异常_不逃逸且Dispose可继续()
  {
    using var monitor = new UnobservedExceptionMonitor();

    foreach (var factory in EndExceptionFactories())
    {
      var stream = new GatedReadStream();
      var transport = new RaceTransport(stream, stopWaitMs: 1000, endExceptionFactory: factory);
      transport.Init();
      Assert.True(transport.Connect());

      await TestWait.WaitUntilAsync(
        () => stream.ReadCalls > 0,
        description: "读循环应进入阻塞读");

      // 对端关闭后读循环 EOF，OnStreamEnded 抛异常；异常须止步于 ReadLoopAsync 的退出路径。
      stream.Release();
      await TestWait.WaitAsync(transport.Ended, description: "读循环应退出（OnStreamEnded 已进入）");

      // 不抛、不挂起：Dispose 与重复 DisposeAsync 均可完成。
      transport.Dispose();
      await TestWait.WaitAsync(transport.DisposeAsync(), description: "OnStreamEnded 抛异常后的幂等 DisposeAsync");
    }

    monitor.ForceFinalization();
    Assert.Equal(0, monitor.ReadLoopExceptionCount);
  }

  /// <summary>读流抛 <see cref="IOException" />（介质失效）：读循环安静退出、标记断开、不产生未观察异常。</summary>
  [Fact]
  public async Task 读取IO异常_读循环安静退出_无未观察异常()
  {
    using var monitor = new UnobservedExceptionMonitor();

    var stream = new GatedReadStream { ThrowOnRead = true };
    var transport = new RaceTransport(stream, stopWaitMs: 1000);
    transport.Init();
    Assert.True(transport.Connect());

    await TestWait.WaitUntilAsync(
      () => stream.ReadCalls > 0,
      description: "读循环应进入阻塞读");

    stream.Release();
    await TestWait.WaitAsync(transport.Ended, description: "读循环应因读取异常退出");
    Assert.False(transport.IsConnected, "读循环 IO 异常应经 OnStreamEnded 标记断开");

    await TestWait.WaitAsync(transport.DisposeAsync(), description: "读取异常后的 DisposeAsync");

    monitor.ForceFinalization();
    Assert.Equal(0, monitor.ReadLoopExceptionCount);
  }

  /// <summary>断开通知期间用户事件处理器抛异常（如处理器里 Set 已释放的 MRE/TCS）时，基类逐处理器隔离，读循环退出路径不崩溃，Dispose 仍可完成。</summary>
  [Fact]
  public async Task 断开事件处理器抛异常_被隔离不影响Dispose()
  {
    using var monitor = new UnobservedExceptionMonitor();

    var stream = new GatedReadStream();
    var transport = new RaceTransport(stream, stopWaitMs: 1000);
    transport.Init();
    Assert.True(transport.Connect());

    transport.OnConnectStateChanged += (_, connected) =>
    {
      if (!connected)
      {
        throw new InvalidOperationException("模拟用户处理器在断开通知中抛异常");
      }
    };
    transport.OnStateChanged += (_, state) =>
    {
      if (state == TransportState.Disconnected)
      {
        throw new IOException("模拟状态处理器在断开通知中抛异常");
      }
    };

    await TestWait.WaitUntilAsync(
      () => stream.ReadCalls > 0,
      description: "读循环应进入阻塞读");

    stream.Release();
    await TestWait.WaitAsync(transport.Ended, description: "读循环应退出");
    await TestWait.WaitAsync(transport.DisposeAsync(), description: "处理器抛异常后的 DisposeAsync");

    monitor.ForceFinalization();
    Assert.Equal(0, monitor.ReadLoopExceptionCount);
  }
}
