using SbModbus.Transports.Reconnect;

namespace SbModbus.Tests;

/// <summary>传输层重连仲裁（<see cref="ReconnectGate" />）与 Connect / Disconnect 强制语义。</summary>
/// <remarks>
///   不变量：并发 Reconnect 只进入一次核心；等待者的取消只结束自己；owner 取消让等待者得到 false；
///   强制取消立即生效、等待者立即 false、旧操作迟到完成不发布 Connected 且按需补偿断开；
///   取消不等待在飞操作（事件回调内调用同样直接执行）；
///   Connect / Disconnect 是正常操作：作废在飞重连后直接执行核心，不被门禁合并、不等待结算。
/// </remarks>
[Collection(TransportSerialCollection.Name)]
[Trait(TestTraits.Kind, TestTraits.Kinds.Transport)]
[Trait(TestTraits.IoKind, TestTraits.Ios.Memory)]
public sealed class ReconnectGateTests
{
  /// <summary>把 <see cref="ValueTask" /> 转成可并发等待的 <see cref="Task" />。</summary>
  private static Task<bool> AsTask(ValueTask<bool> valueTask) => valueTask.AsTask();

  /// <summary>建立一个只有 delegate 的重连仲裁门（链路状态放在测试局部变量里，模拟传输的现查 IsConnected）。</summary>
  private static ReconnectGate CreateGate(
    Func<CancellationToken, ValueTask<bool>> reconnectCore,
    Func<bool> isConnected,
    Func<CancellationToken, ValueTask> compensatingDisconnect) =>
    new(reconnectCore, isConnected, compensatingDisconnect);

  // ── 门本身：单飞、取消归属、代次、补偿、释放 ──

  [Fact]
  public async Task 两个并发Reconnect_核心只进入一次_结果一致()
  {
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var calls = 0;
    var connected = false;

    var gate = CreateGate(
      async _ =>
      {
        Interlocked.Increment(ref calls);
        entered.TrySetResult();
        var result = await release.Task.ConfigureAwait(false);
        connected = result;
        return result;
      },
      () => connected,
      _ =>
      {
        connected = false;
        return ValueTask.CompletedTask;
      });

    var first = AsTask(gate.ReconnectAsync(default));
    await TestWait.WaitAsync(entered.Task, description: "第一个 Reconnect 应进入核心");

    var second = AsTask(gate.ReconnectAsync(default));
    release.TrySetResult(true);

    Assert.True(await TestWait.WaitAsync(first));
    Assert.True(await TestWait.WaitAsync(second));
    Assert.Equal(1, calls);
  }

  [Fact]
  public async Task 等待者取消_只有自己OCE_owner与其它等待者不受影响()
  {
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var connected = false;

    var gate = CreateGate(
      async _ =>
      {
        entered.TrySetResult();
        return await release.Task.ConfigureAwait(false);
      },
      () => connected,
      _ =>
      {
        connected = false;
        return ValueTask.CompletedTask;
      });

    var owner = AsTask(gate.ReconnectAsync(default));
    await TestWait.WaitAsync(entered.Task);

    using var waiterCts = new CancellationTokenSource();
    var cancelledWaiter = AsTask(gate.ReconnectAsync(waiterCts.Token));
    var otherWaiter = AsTask(gate.ReconnectAsync(default));

    await waiterCts.CancelAsync();

    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelledWaiter);

    release.TrySetResult(true);

    Assert.True(await TestWait.WaitAsync(owner));
    Assert.True(await TestWait.WaitAsync(otherWaiter));
  }

  [Fact]
  public async Task owner取消_等待者得到false_核心观察到取消()
  {
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    var gate = CreateGate(
      async ct =>
      {
        entered.TrySetResult();

        try
        {
          await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
          cancelled.TrySetResult();
          throw;
        }

        return true;
      },
      () => false,
      _ => ValueTask.CompletedTask);

    using var ownerCts = new CancellationTokenSource();
    var owner = AsTask(gate.ReconnectAsync(ownerCts.Token));
    await TestWait.WaitAsync(entered.Task);

    var waiter = AsTask(gate.ReconnectAsync(default));

    await ownerCts.CancelAsync();

    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => owner);
    await TestWait.WaitAsync(cancelled.Task, description: "核心应观察到 owner 取消");
    Assert.False(await TestWait.WaitAsync(waiter));
  }

  [Fact]
  public async Task 强制取消重连_立即返回_等待者false_代次递增_旧操作迟到完成不发布并补偿断开()
  {
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var connected = false;
    var disconnectCalls = 0;
    var compensating = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    var gate = CreateGate(
      async _ =>
      {
        entered.TrySetResult();
        var result = await release.Task.ConfigureAwait(false);
        connected = result;
        return result;
      },
      () => connected,
      _ =>
      {
        connected = false;
        if (Interlocked.Increment(ref disconnectCalls) >= 1)
        {
          compensating.TrySetResult();
        }

        return ValueTask.CompletedTask;
      });

    var owner = AsTask(gate.ReconnectAsync(default));
    await TestWait.WaitAsync(entered.Task);

    var waiter = AsTask(gate.ReconnectAsync(default));
    var generationBefore = gate.Generation;

    gate.CancelInFlight("强制断开", compensateStaleCompletion: true);

    Assert.False(await TestWait.WaitAsync(waiter));
    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => owner);
    Assert.True(gate.Generation > generationBefore, "强制取消应递增代次");
    Assert.False(gate.IsBusy);

    // 旧操作迟到完成：不得把链路留成已连接，且要触发补偿断开
    release.TrySetResult(true);
    await TestWait.WaitAsync(compensating.Task, TimeSpan.FromSeconds(2),
      description: "旧操作迟到完成应触发补偿断开");
    Assert.False(connected);
    Assert.False(gate.IsBusy);
  }

  [Fact]
  public async Task 不可中断核心_强制取消不阻塞_迟到完成后无残留连接()
  {
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var coreFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var connected = false;
    var disconnectCalls = 0;

    var gate = CreateGate(
      async _ =>
      {
        entered.TrySetResult();

        // 刻意忽略 ct（模拟不可取消的底层调用，如串口 Open / NetCore DisconnectAsync）
        var result = await release.Task.ConfigureAwait(false);
        connected = result;
        coreFinished.TrySetResult();
        return result;
      },
      () => connected,
      _ =>
      {
        connected = false;
        Interlocked.Increment(ref disconnectCalls);
        return ValueTask.CompletedTask;
      });

    var owner = AsTask(gate.ReconnectAsync(default));
    await TestWait.WaitAsync(entered.Task);

    gate.CancelInFlight("强制断开", compensateStaleCompletion: true);

    Assert.False(coreFinished.Task.IsCompleted, "核心应仍在飞行中");
    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => owner);

    release.TrySetResult(true);
    await TestWait.WaitAsync(coreFinished.Task, description: "核心最终完成");

    await TestWait.WaitUntilAsync(() => !connected && Volatile.Read(ref disconnectCalls) >= 1,
      TimeSpan.FromSeconds(2), description: "迟到完成后应无残留连接且已补偿断开");
  }

  [Fact]
  public async Task 强制连接作废重连_旧操作迟到完成不补偿断开()
  {
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var connected = false;
    var disconnectCalls = 0;
    var coreFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    var gate = CreateGate(
      async _ =>
      {
        entered.TrySetResult();
        var result = await release.Task.ConfigureAwait(false);
        connected = result;
        coreFinished.TrySetResult();
        return result;
      },
      () => connected,
      _ =>
      {
        Interlocked.Increment(ref disconnectCalls);
        return ValueTask.CompletedTask;
      });

    var owner = AsTask(gate.ReconnectAsync(default));
    await TestWait.WaitAsync(entered.Task);

    // 强制连接：作废在飞重连，但旧操作迟到完成把链路拉起时不得补偿断开（连接本来就希望链路可用）
    gate.CancelInFlight("强制连接", compensateStaleCompletion: false);
    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => owner);

    release.TrySetResult(true);
    await TestWait.WaitAsync(coreFinished.Task, description: "核心最终完成");

    await Assert.ThrowsAnyAsync<TimeoutException>(() =>
      TestWait.WaitUntilAsync(() => Volatile.Read(ref disconnectCalls) >= 1,
        TimeSpan.FromMilliseconds(300),
        description: "强制连接的迟到完成不补偿断开"));
    Assert.True(connected, "迟到完成建立的链路应保留（由连接核心自己负责幂等）");
  }

  [Fact]
  public async Task 取消后立即Reconnect_新操作开启新一代_旧操作迟到完成不拆新链路()
  {
    var entered1 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var entered2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var release1 = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var release2 = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var firstCoreExited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var connected = false;
    var reconnectCalls = 0;
    var disconnectCalls = 0;

    var gate = CreateGate(
      async _ =>
      {
        if (Interlocked.Increment(ref reconnectCalls) == 1)
        {
          entered1.TrySetResult();
          var first = await release1.Task.ConfigureAwait(false);
          connected = first;
          firstCoreExited.TrySetResult();
          return first;
        }

        entered2.TrySetResult();
        var second = await release2.Task.ConfigureAwait(false);
        connected = second;
        return second;
      },
      () => connected,
      _ =>
      {
        connected = false;
        Interlocked.Increment(ref disconnectCalls);
        return ValueTask.CompletedTask;
      });

    var first = AsTask(gate.ReconnectAsync(default));
    await TestWait.WaitAsync(entered1.Task);

    gate.CancelInFlight("强制断开", compensateStaleCompletion: true);
    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);

    // 取消后立刻 Reconnect：新操作必须重新进入核心，而不是与已作废的操作合并
    var second = AsTask(gate.ReconnectAsync(default));
    await TestWait.WaitAsync(entered2.Task, description: "取消后立即 Reconnect 应开启新一代并重新进入核心");
    Assert.Equal(2, Volatile.Read(ref reconnectCalls));
    Assert.True(gate.IsBusy);

    // 旧操作迟到完成：新操作仍在飞行，因此既不得发布结果，也不得补偿断开新链路
    release1.TrySetResult(true);
    await TestWait.WaitAsync(firstCoreExited.Task, description: "旧核心应完成");
    await Assert.ThrowsAnyAsync<TimeoutException>(() =>
      TestWait.WaitUntilAsync(() => !connected || Volatile.Read(ref disconnectCalls) >= 1,
        TimeSpan.FromMilliseconds(300),
        description: "旧操作迟到完成不得拆掉新操作建立的链路"));

    release2.TrySetResult(true);
    Assert.True(await TestWait.WaitAsync(second));
    Assert.True(connected, "新操作完成后链路应处于连接态");
    Assert.Equal(0, Volatile.Read(ref disconnectCalls));
  }

  [Fact]
  public async Task 连续两次强制取消_只递增一次代次_迟到完成不复活链路()
  {
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var connected = false;
    var disconnectCalls = 0;

    var gate = CreateGate(
      async _ =>
      {
        entered.TrySetResult();
        var result = await release.Task.ConfigureAwait(false);
        connected = result;
        return result;
      },
      () => connected,
      _ =>
      {
        connected = false;
        Interlocked.Increment(ref disconnectCalls);
        return ValueTask.CompletedTask;
      });

    var owner = AsTask(gate.ReconnectAsync(default));
    await TestWait.WaitAsync(entered.Task);
    var waiter = AsTask(gate.ReconnectAsync(default));
    var generationBefore = gate.Generation;

    gate.CancelInFlight("强制断开", compensateStaleCompletion: true);
    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => owner);
    Assert.False(await TestWait.WaitAsync(waiter));

    var generationAfterFirst = gate.Generation;
    Assert.True(generationAfterFirst > generationBefore, "强制取消应递增代次");

    // 已无在飞操作：第二次强制取消是空操作，不再递增代次
    gate.CancelInFlight("强制断开", compensateStaleCompletion: true);
    Assert.Equal(generationAfterFirst, gate.Generation);
    Assert.False(gate.IsBusy);
    Assert.Equal(0, Volatile.Read(ref disconnectCalls));

    // 旧操作迟到完成：不得把链路重新拉起
    release.TrySetResult(true);
    await TestWait.WaitUntilAsync(() => !connected && Volatile.Read(ref disconnectCalls) >= 1,
      TimeSpan.FromSeconds(2), description: "迟到完成后应补偿断开且无残留连接");
  }

  [Fact]
  public async Task 空闲取消不递增代次_之后仍可重连()
  {
    var connected = false;
    var reconnectCalls = 0;

    var gate = CreateGate(
      _ =>
      {
        Interlocked.Increment(ref reconnectCalls);
        connected = true;
        return ValueTask.FromResult(true);
      },
      () => connected,
      _ =>
      {
        connected = false;
        return ValueTask.CompletedTask;
      });

    var generation = gate.Generation;

    // 空闲时强制取消：没有在飞操作可作废，因此不递增代次
    gate.CancelInFlight("强制断开", compensateStaleCompletion: true);
    Assert.Equal(generation, gate.Generation);

    // 取消之后仍允许新的重连
    Assert.True(await TestWait.WaitAsync(AsTask(gate.ReconnectAsync(default))));
    Assert.Equal(1, reconnectCalls);
  }

  [Fact]
  public async Task 释放中_在飞操作作废_等待者false_owner取消_新重连返回false()
  {
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var connected = false;

    var gate = CreateGate(
      async _ =>
      {
        entered.TrySetResult();
        return await release.Task.ConfigureAwait(false);
      },
      () => connected,
      _ =>
      {
        connected = false;
        return ValueTask.CompletedTask;
      });

    var owner = AsTask(gate.ReconnectAsync(default));
    await TestWait.WaitAsync(entered.Task);
    var waiter = AsTask(gate.ReconnectAsync(default));

    gate.MarkDisposing();

    Assert.False(await TestWait.WaitAsync(waiter, TimeSpan.FromSeconds(1), "释放时等待者有界结束"));
    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => owner);
    Assert.True(gate.IsDisposed);

    // 释放后不再接受新的重连（bool 契约，不抛 ODE）
    Assert.False(await TestWait.WaitAsync(AsTask(gate.ReconnectAsync(default))));

    release.TrySetResult(true);
  }

  [Fact]
  public async Task 二十并发Reconnect_核心只进入一次()
  {
    using var monitor = new UnobservedExceptionMonitor();

    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var reconnectCalls = 0;
    var connected = false;

    var gate = CreateGate(
      async _ =>
      {
        Interlocked.Increment(ref reconnectCalls);
        entered.TrySetResult();
        var result = await release.Task.ConfigureAwait(false);
        connected = result;
        return result;
      },
      () => connected,
      _ =>
      {
        connected = false;
        return ValueTask.CompletedTask;
      });

    // 同步发起 20 个请求：进入门是同步的，首调用登记在飞后其余都等到同一结果
    var tasks = new List<Task<bool>>(20);
    for (var i = 0; i < 20; i++)
    {
      tasks.Add(AsTask(gate.ReconnectAsync(default)));
    }

    await TestWait.WaitAsync(entered.Task);
    release.TrySetResult(true);

    var results = await TestWait.WaitAsync(Task.WhenAll(tasks));
    Assert.All(results, Assert.True);
    Assert.Equal(1, reconnectCalls);

    monitor.ForceFinalization();
    Assert.Equal(0, monitor.ExceptionCount);
  }

  // ── 传输层：Connect / Disconnect 强制语义、Reconnect 单飞、回调内断开 ──

  [Fact]
  public async Task 已连接时Connect仍执行核心_不被门禁短路()
  {
    await using var transport = new CallbackDisconnectTransport();
    Assert.True(await TestWait.WaitAsync(transport.ConnectAsync().AsTask()));
    var entriesAfterFirst = transport.ConnectEntries;

    Assert.True(await TestWait.WaitAsync(transport.ConnectAsync().AsTask()));
    Assert.Equal(entriesAfterFirst + 1, transport.ConnectEntries);

    // Init 守卫不误伤连接结束后的普通调用
    transport.Init();
  }

  [Fact]
  public async Task 两个并发Connect_不被门禁合并_两个都执行核心()
  {
    await using var transport = new CallbackDisconnectTransport();

    var first = transport.ConnectAsync().AsTask();
    var second = transport.ConnectAsync().AsTask();

    Assert.True(await TestWait.WaitAsync(first));
    Assert.True(await TestWait.WaitAsync(second));
    Assert.Equal(2, transport.ConnectEntries);
    Assert.True(transport.IsConnected);
  }

  [Fact]
  public async Task 连续两次Disconnect_每次直接执行断开核心()
  {
    await using var transport = new CallbackDisconnectTransport();
    await TestWait.WaitAsync(transport.ConnectAsync().AsTask());

    await TestWait.WaitAsync(transport.DisconnectAsync().AsTask());
    await TestWait.WaitAsync(transport.DisconnectAsync().AsTask());

    Assert.Equal(2, transport.DisconnectEntries);
    Assert.False(transport.IsConnected);
  }

  [Fact]
  public async Task Connect_取消在飞重连并执行核心()
  {
    await using var transport = new CallbackDisconnectTransport { HangReconnect = true };
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    transport.ReconnectEntered = entered;

    var reconnect = transport.ReconnectAsync().AsTask();
    await TestWait.WaitAsync(entered.Task, description: "重连应进入核心");

    var connect = transport.ConnectAsync().AsTask();

    // 在飞重连被作废：owner 以取消结束，连接不被门禁合并，直接进入连接核心
    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reconnect);
    Assert.True(await TestWait.WaitAsync(connect));
    Assert.Equal(1, transport.ConnectEntries);
    Assert.True(transport.IsConnected);

    transport.ReleaseReconnect();
    await TestWait.WaitUntilAsync(() => transport.IsConnected, TimeSpan.FromSeconds(2),
      description: "旧重连迟到完成不补偿断开（连接本来就要链路可用）");
  }

  [Fact]
  public async Task Disconnect_强制取消在飞重连并立即执行断开核心()
  {
    await using var transport = new CallbackDisconnectTransport { HangReconnect = true };
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    transport.ReconnectEntered = entered;

    var reconnect = transport.ReconnectAsync().AsTask();
    await TestWait.WaitAsync(entered.Task, description: "重连应进入核心");

    await TestWait.WaitAsync(transport.DisconnectAsync().AsTask(), TimeSpan.FromSeconds(1),
      description: "强制断开不得等待在飞重连");
    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reconnect);
    Assert.Equal(1, transport.DisconnectEntries);
    Assert.False(transport.IsConnected);

    // 旧重连迟到完成把链路拉起时补偿断开，最终不留连接
    transport.ReleaseReconnect();
    await TestWait.WaitUntilAsync(() => transport.DisconnectEntries >= 2, TimeSpan.FromSeconds(2),
      description: "迟到完成应补偿断开");
    Assert.False(transport.IsConnected);
    Assert.Equal(2, transport.DisconnectEntries);
  }

  [Fact]
  public async Task 两个并发Reconnect_传输层_核心只进入一次()
  {
    await using var transport = new CallbackDisconnectTransport { HangReconnect = true };
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    transport.ReconnectEntered = entered;

    var first = transport.ReconnectAsync().AsTask();
    await TestWait.WaitAsync(entered.Task, description: "第一个 Reconnect 应进入核心");

    var second = transport.ReconnectAsync().AsTask();
    transport.ReleaseReconnect();

    Assert.True(await TestWait.WaitAsync(first));
    Assert.True(await TestWait.WaitAsync(second));
    Assert.Equal(1, transport.ReconnectEntries);
  }

  [Fact]
  public async Task 已连接时Reconnect仍执行一次_传输层()
  {
    await using var transport = new CallbackDisconnectTransport();
    await TestWait.WaitAsync(transport.ConnectAsync().AsTask());

    Assert.True(await TestWait.WaitAsync(transport.ReconnectAsync().AsTask()));
    Assert.Equal(1, transport.ReconnectEntries);
  }

  [Fact]
  public async Task 回调内断开_直接执行_不等待不死锁()
  {
    await using var transport = new CallbackDisconnectTransport();
    await TestWait.WaitAsync(transport.ConnectAsync().AsTask());
    Assert.True(transport.IsConnected);

    var handlerReturned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    transport.OnDataReceived += (_, _) =>
    {
      // 同步等回调内的断开：断开不等待在飞操作，且没有"登记后延迟执行"的路径，因此不会自等待
      transport.DisconnectAsync().AsTask().GetAwaiter().GetResult();
      handlerReturned.TrySetResult();
    };

    transport.Push([0x01]);

    await TestWait.WaitAsync(handlerReturned.Task, TimeSpan.FromSeconds(1),
      description: "回调内断开应立即返回");
    Assert.False(transport.IsConnected, "回调内断开应就地完成，不留待后台执行");
  }

  [Fact]
  public async Task 回调内断开_在飞重连被作废_owner取消()
  {
    await using var transport = new CallbackDisconnectTransport { HangReconnect = true };

    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    transport.ReconnectEntered = entered;

    var owner = transport.ReconnectAsync().AsTask();
    await TestWait.WaitAsync(entered.Task);

    // 在"状态通知"回调里断开（模拟处理器在 OnStateChanged 内断开）
    var callbackDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    transport.OnStateChanged += (_, _) =>
    {
      if (!callbackDone.Task.IsCompleted)
      {
        transport.DisconnectAsync().AsTask().GetAwaiter().GetResult();
        callbackDone.TrySetResult();
      }
    };

    transport.RaiseState();
    await TestWait.WaitAsync(callbackDone.Task, TimeSpan.FromSeconds(1),
      description: "回调内断开应立即返回");

    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => owner);
    transport.ReleaseReconnect();
    await TestWait.WaitUntilAsync(() => !transport.IsConnected, TimeSpan.FromSeconds(2));
  }

  [Fact]
  public async Task 释放后Connect按bool契约返回false_不执行核心()
  {
    var transport = new CallbackDisconnectTransport();
    await TestWait.WaitAsync(transport.ConnectAsync().AsTask());
    await transport.DisposeAsync();

    var entriesAfterDispose = transport.ConnectEntries;

    Assert.False(await TestWait.WaitAsync(transport.ConnectAsync().AsTask()));
    Assert.Equal(entriesAfterDispose, transport.ConnectEntries);
  }

  [Fact]
  public async Task Init_重连中调用被拒绝()
  {
    await using var transport = new CallbackDisconnectTransport { HangReconnect = true };
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    transport.ReconnectEntered = entered;

    var reconnect = transport.ReconnectAsync().AsTask();
    await TestWait.WaitAsync(entered.Task);

    var ex = Assert.Throws<InvalidOperationException>(() => transport.Init());
    Assert.Contains(nameof(BaseTransport.Init), ex.Message, StringComparison.Ordinal);

    transport.ReleaseReconnect();
    await TestWait.WaitAsync(reconnect);

    // 重连结束后 Init 恢复可用
    transport.Init();
  }

  /// <summary>未观察 Task 异常监视器（只统计本测试产生的未观察异常）。</summary>
  private sealed class UnobservedExceptionMonitor : IDisposable
  {
    private int _count;

    public UnobservedExceptionMonitor() => TaskScheduler.UnobservedTaskException += OnUnobserved;

    /// <summary>观测到的未观察异常数。</summary>
    public int ExceptionCount => Volatile.Read(ref _count);

    /// <summary>强制终结 + GC，让"未观察异常"立即暴露。</summary>
    public void ForceFinalization()
    {
      GC.Collect();
      GC.WaitForPendingFinalizers();
      GC.Collect();
    }

    public void Dispose() => TaskScheduler.UnobservedTaskException -= OnUnobserved;

    private void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs e)
    {
      Interlocked.Increment(ref _count);
      e.SetObserved();
    }
  }

  /// <summary>可门控的最小 <see cref="BaseTransport" /> 派生：连接 / 重连可挂起、可手动推进状态、可推送接收数据。</summary>
  private sealed class CallbackDisconnectTransport : BaseTransport
  {
    private TaskCompletionSource<bool>? _connectRelease;
    private TaskCompletionSource<bool>? _reconnectRelease;
    private volatile bool _connected;

    /// <summary>为 true 时 <c>ConnectCoreAsync</c> 挂起直到 <see cref="ReleaseConnect" />。</summary>
    public bool HangConnect { get; init; }

    /// <summary>为 true 时 <c>ReconnectCoreAsync</c> 挂起直到 <see cref="ReleaseReconnect" />（刻意忽略 ct）。</summary>
    public bool HangReconnect { get; init; }

    /// <summary>连接核心进入信号（可选）。</summary>
    public TaskCompletionSource? ConnectEntered { get; set; }

    /// <summary>重连核心进入信号（可选）。</summary>
    public TaskCompletionSource? ReconnectEntered { get; set; }

    /// <summary>连接核心进入次数。</summary>
    public int ConnectEntries { get; private set; }

    /// <summary>重连核心进入次数。</summary>
    public int ReconnectEntries { get; private set; }

    /// <summary>断开核心进入次数。</summary>
    public int DisconnectEntries { get; private set; }

    /// <inheritdoc />
    public override bool IsConnected => _connected;

    /// <inheritdoc />
    public override void Init()
    {
      ThrowIfConnectionBusy(nameof(Init));
    }

    /// <summary>放行挂起的连接核心。</summary>
    public void ReleaseConnect() => _connectRelease?.TrySetResult(true);

    /// <summary>放行挂起的重连核心。</summary>
    public void ReleaseReconnect() => _reconnectRelease?.TrySetResult(true);

    /// <summary>推送一块接收数据（派发 <c>OnDataReceived</c>，处理器在缓冲锁内执行）。</summary>
    public void Push(byte[] data) => ReceiveData(data);

    /// <summary>手动推进一次状态通知（模拟底层状态回调）。</summary>
    public void RaiseState() => SetState(TransportState.Connecting);

    protected override async ValueTask<bool> ConnectCoreAsync(CancellationToken ct)
    {
      ConnectEntries++;
      ConnectEntered?.TrySetResult();

      if (HangConnect)
      {
        _connectRelease = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await _connectRelease.Task.ConfigureAwait(false);
      }

      _connected = true;
      ConnectStateChanged(this, true);
      return true;
    }

    protected override ValueTask DisconnectCoreAsync(CancellationToken ct)
    {
      DisconnectEntries++;

      if (!_connected)
      {
        return ValueTask.CompletedTask;
      }

      _connected = false;
      ConnectStateChanged(this, false);
      return ValueTask.CompletedTask;
    }

    protected override async ValueTask<bool> ReconnectCoreAsync(CancellationToken ct)
    {
      ReconnectEntries++;
      ReconnectEntered?.TrySetResult();

      if (HangReconnect)
      {
        // 忽略 ct：模拟不可中断的底层重连调用，用来验证"强制取消不阻塞、迟到完成补偿断开"
        _reconnectRelease = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await _reconnectRelease.Task.ConfigureAwait(false);
      }

      _connected = true;
      ConnectStateChanged(this, true);
      return true;
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) =>
      ValueTask.CompletedTask;
  }
}
