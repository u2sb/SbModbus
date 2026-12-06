using System.Diagnostics;
using SbModbus.Transports.Utils;

using SbModbus.Compatibility;

using CommunityToolkit.HighPerformance;

namespace SbModbus.Transports;

/// <summary>连接状态型传输基类：共享连接标志、连接时清空残留缓冲并派发状态通知。</summary>
/// <remarks>子类应在 <c>Connect</c>/<c>Disconnect</c>/<c>Init</c> 中调用 <c>MarkConnected</c> / <c>MarkDisconnected</c> / <c>ResetToDisconnected</c>，不要自行维护连接标志或直接触发 <c>ConnectStateChanged</c>。</remarks>
public abstract class ConnectedTransportBase : BaseTransport
{
  // true 表示已断开（初始状态）
  private volatile bool _disconnected = true;

  /// <inheritdoc />
  public override bool IsConnected => !_disconnected;

  /// <summary>获取当前是否已被标记为断开（子类用于判断"首次断开"）。</summary>
  protected bool IsMarkedDisconnected => _disconnected;

  /// <summary>标记已连接：清空残留接收缓冲、执行 <see cref="OnConnectedCore" />、派发已连接通知。</summary>
  /// <remarks>先清空缓冲再启动接收，避免旧连接的残帧被当作新帧解析；<see cref="OnConnectedCore" /> 抛异常时回退为断开状态且不派发通知。</remarks>
  protected void MarkConnected()
  {
    _disconnected = false;
    ClearBuffer();

    try
    {
      OnConnectedCore();
    }
    catch
    {
      _disconnected = true;
      throw;
    }

    ConnectStateChanged(this, true);
  }

  /// <summary>标记已断开：执行 <see cref="OnDisconnectedCore" /> 并派发断开通知；已处于断开状态时直接返回，不重复通知。</summary>
  /// <remarks>真正发生"连接态 → 断开态"时同时作废仲裁中在飞的连接 / 重连：链路已断，其结果不再可信。</remarks>
  protected void MarkDisconnected()
  {
    if (_disconnected)
    {
      return;
    }

    _disconnected = true;

    // 链路已断：作废在飞连接 / 重连，之后从断开通知里发起的 Connect 会开启新一代而不是合并到旧操作
    Gate.InvalidateInFlight("链路已断开");

    try
    {
      OnDisconnectedCore();
    }
    finally
    {
      // 关介质抛异常时仍要派发断开通知，否则上层永远不知道链路已断
      ConnectStateChanged(this, false);
    }
  }

  /// <summary>
  ///   静默复位为断开状态（不派发任何通知）。供 <c>Init</c> / 重建介质使用：
  ///   此时不存在对使用者有意义的"连接状态变化"，且介质可能已失效。
  /// </summary>
  protected void ResetToDisconnected()
  {
    _disconnected = true;
    ResetState(TransportState.Disconnected);
  }

  /// <summary>连接成功后的动作（启动接收等）。默认无操作。</summary>
  protected virtual void OnConnectedCore()
  {
  }

  /// <summary>断开时的清理动作（停止接收、关闭介质等）。默认无操作。</summary>
  protected virtual void OnDisconnectedCore()
  {
  }
}

/// <summary>流式传输基类：在 <see cref="ConnectedTransportBase" /> 之上共享后台读循环与 CTS 生命周期，适用于由 <see cref="Stream" /> 驱动接收的传输。</summary>
public abstract class StreamTransportBase : ConnectedTransportBase
{
  private CancellationTokenSource? _readCts;
  private Task? _readLoopTask;

  // 读循环代次：每次启动 / 停止递增。旧循环据此在退出时判断自己是否已被取代。
  private int _loopGeneration;

  /// <summary>读循环使用的流；未初始化时为 <see langword="null" />。</summary>
  protected abstract Stream? ReadStream { get; }

  /// <summary>读循环缓冲区大小（字节），默认 4096。</summary>
  protected virtual int ReadBufferSize => 4096;

  /// <summary>测试钩子（InternalsVisibleTo）：当前读循环任务，用于验证 Dispose 有界等待已真正退出。</summary>
  internal Task? ReadLoopTaskForTest => Volatile.Read(ref _readLoopTask);

  /// <summary>同步 Dispose 等待读循环退出的上限（毫秒，默认 1000；0 不等待）。</summary>
  /// <remarks>UI 线程等场景宜设 0 并用 <see cref="BaseTransport.DisposeAsync" />；等待靠轮询 <see cref="Task.IsCompleted" />，不用 <see cref="Task.Wait(int)" />（完成竞态下可能以未处理 <see cref="IOException" /> 终止进程）。</remarks>
  public int ReadLoopStopWaitMs { get; set; } = 1000;

  /// <summary>启动读循环（幂等：先停止已有循环）。由 <see cref="OnConnectedCore" /> 调用。</summary>
  /// <remarks>循环捕获启动时的流与代次，之后不再读取 <see cref="ReadStream" />；被下一次启动或停止取代的旧循环静默退出。</remarks>
  protected void StartReadLoop()
  {
    StopReadLoop();
    var generation = Interlocked.Increment(ref _loopGeneration);
    var cts = new CancellationTokenSource();
    var stream = ReadStream;
    _readCts = cts;
    _readLoopTask = ReadLoopAsync(cts, stream, generation);
  }

  /// <summary>停止读循环（只取消，不等待）。</summary>
  /// <remarks>
  ///   递增代次使当前循环在退出时不再触发 <see cref="OnStreamEnded" />（链路状态由新的循环 / 显式断开接管）。
  ///   读循环标记断开时会回调此方法，就地等待会自等待死锁，等待只在 Dispose 路径做；CTS 留给读循环 finally 在退出后释放，避免注册存续期间的 Dispose 竞态。
  /// </remarks>
  protected void StopReadLoop()
  {
    Interlocked.Increment(ref _loopGeneration);
    var cts = Interlocked.Exchange(ref _readCts, null);
    try
    {
      cts?.Cancel();
    }
    catch (ObjectDisposedException)
    {
      // 已由读循环 finally 释放
    }
    catch (Exception ex)
    {
      // 取消回调（读流/同步原语在介质关闭后）可能抛任意异常：停止路径不向调用方抛异常，读循环退出路径由 OnStreamEnded 兜底。
      SbLogger.Instance.Logger?.ZLogWarning(ex, $"Cancel read loop failed [{Name} {GetTransportInfo()}]");
    }

    // 保留 _readLoopTask 引用供 Dispose 等待；下一次 StartReadLoop 会覆盖，此处不等待
  }

  /// <summary>有界等待读循环退出：供 Dispose 路径在释放读流、取消之后调用，不抛异常。</summary>
  /// <remarks>刻意不用 <see cref="Task.Wait(int)" />，由 <c>WaitBounded</c> 轮询 <see cref="Task.IsCompleted" />，避免在目标任务上注册完成动作（竞态见类型备注）。</remarks>
  protected void WaitReadLoopForDispose()
  {
    var task = _readLoopTask;

    if (task is null)
    {
      return;
    }

    if (task.IsCompleted)
    {
      TransportDisposeWait.ObserveFault(task);
      return;
    }

    var timeoutMs = ReadLoopStopWaitMs;

    if (timeoutMs <= 0)
    {
      return;
    }

    if (!TransportDisposeWait.WaitBounded(task, timeoutMs))
    {
      SbLogger.Instance.Logger?.ZLogWarning(
        $"Read loop did not stop within {timeoutMs}ms on dispose [{Name} {GetTransportInfo()}]");
    }
  }

  /// <summary>连接成功后的动作：启动读循环。</summary>
  protected override void OnConnectedCore() => StartReadLoop();

  /// <summary>断开时的动作：停止读循环（只取消；等待留给 Dispose，避免自等待）。</summary>
  protected override void OnDisconnectedCore() => StopReadLoop();

  /// <summary>
  ///   同步释放兜底：取消读循环并做有界等待（派生类释放读流后须调用 <see cref="WaitReadLoopForDispose" />，
  ///   否则阻塞在"不响应取消令牌"的读流上时只能等满上限）。需要无阻塞等待请用 <see cref="BaseTransport.DisposeAsync" />。
  /// </summary>
  protected override void OnDispose()
  {
    StopReadLoop();
    WaitReadLoopForDispose();
  }

  /// <summary>
  ///   异步释放：同步 Dispose（取消 + 释放读流，唤醒读循环）之后，有界等待读循环真正退出。
  /// </summary>
  protected override async ValueTask OnDisposedAsync()
  {
    var task = _readLoopTask;

    if (task is null || task.IsCompleted)
    {
      return;
    }

    var timeoutMs = ReadLoopStopWaitMs;

    if (timeoutMs <= 0)
    {
      return;
    }

    try
    {
      await task.WaitAsync(TimeSpan.FromMilliseconds(timeoutMs)).ConfigureAwait(false);
    }
    catch (TimeoutException)
    {
      SbLogger.Instance.Logger?.ZLogWarning(
        $"Read loop did not stop within {timeoutMs}ms on DisposeAsync [{Name} {GetTransportInfo()}]");
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogDebug(ex, $"Read loop faulted on DisposeAsync [{Name} {GetTransportInfo()}]");
    }
  }

  /// <summary>读循环结束（EOF / 异常 / 取消）时的处理，默认标记断开。</summary>
  /// <remarks>需要保留服务端管道等语义的子类可覆盖；<c>MarkDisconnected</c> 已保证仅在由连接态转入断开时执行一次清理与通知。</remarks>
  protected virtual void OnStreamEnded() => MarkDisconnected();

  /// <summary>读循环：持续读取启动时捕获的流，直到 EOF、取消、异常或被新一代循环取代。</summary>
  /// <param name="cts">循环持有的取消源，退出时释放。</param>
  /// <param name="stream">启动时捕获的读流；之后不再重新读取 <see cref="ReadStream" />。</param>
  /// <param name="generation">本循环的代次；与当前代次不一致时立即静默退出。</param>
  private async Task ReadLoopAsync(CancellationTokenSource cts, Stream? stream, int generation)
  {
    var ct = cts.Token;
    var buffer = HwArrayPool.Rent(ReadBufferSize);
    try
    {
      while (stream is not null
             && !ct.IsCancellationRequested
             && Volatile.Read(ref _loopGeneration) == generation)
      {
        var n = await stream.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false);

        // 读取期间可能已重连 / 停止：旧循环不得把数据写进新连接的接收环。
        if (Volatile.Read(ref _loopGeneration) != generation)
        {
          break;
        }

        if (n <= 0)
        {
          break; // EOF：对端关闭
        }

        ReceiveData(buffer.AsSpan(0, n));
      }
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
      // 正常停止
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogDebug(ex, $"Read loop ended [{Name} {GetTransportInfo()}]");
    }
    finally
    {
      // 循环完全退出后释放该次启动创建的 CTS（与 StopReadLoop 的 Cancel 互斥安全）
      cts.Dispose();
      HwArrayPool.Return(buffer);
    }

    // 已被新一代循环或显式 StopReadLoop 取代：旧循环静默退出，不改变链路状态。
    if (Volatile.Read(ref _loopGeneration) != generation)
    {
      return;
    }

    // 退出路径不能向线程池抛异常：后台线程上逃逸的异常会终止进程。OnStreamEnded 经 MarkDisconnected 到子类清理与用户处理器，任一步都可能因并发 Dispose 释放介质而抛 ODE/IOException。
    // 此处统一记录后吞掉，不改变通知语义（正常路径仍会派发断开通知）。
    try
    {
      OnStreamEnded();
    }
    catch (ObjectDisposedException ex)
    {
      SbLogger.Instance.Logger?.ZLogDebug(
        ex, $"Stream ended handler observed a disposed resource [{Name} {GetTransportInfo()}]");
    }
    catch (IOException ex)
    {
      SbLogger.Instance.Logger?.ZLogWarning(
        ex, $"Stream ended handler failed on I/O [{Name} {GetTransportInfo()}]");
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogError(
        ex, $"Stream ended handler threw an exception [{Name} {GetTransportInfo()}]");
    }
  }
}

/// <summary>同步释放路径的有界等待工具，刻意不用 <see cref="Task.Wait(int)" />。</summary>
/// <remarks><see cref="Task.Wait(int)" /> 会向目标任务注册完成动作，竞态下访问已释放句柄并抛无法捕获的 <see cref="IOException" />、终止进程；轮询 <see cref="Task.IsCompleted" /> 无此问题，仅用于 Dispose/Disconnect 收尾。</remarks>
internal static class TransportDisposeWait
{
  /// <summary>轮询间隔（毫秒）：读循环被关闭介质唤醒后通常 &lt;1ms 退出，1ms 粒度足够。</summary>
  private const int PollIntervalMs = 1;

  /// <summary>在 <paramref name="timeoutMs" /> 内轮询等待 <paramref name="task" /> 完成，不抛异常。</summary>
  /// <param name="task">待等待的任务；其异常不在此处抛出。</param>
  /// <param name="timeoutMs">上限（毫秒）；&lt;= 0 表示不等待。</param>
  /// <returns>任务已完成返回 <see langword="true" />；超时返回 <see langword="false" />。</returns>
  internal static bool WaitBounded(Task task, int timeoutMs)
  {
    if (task.IsCompleted)
    {
      ObserveFault(task);
      return true;
    }

    if (timeoutMs <= 0)
    {
      return false;
    }

    var stopwatch = Stopwatch.StartNew();
    while (!task.IsCompleted && stopwatch.ElapsedMilliseconds < timeoutMs)
    {
      // 收尾等待的节奏控制；不使用 Task.Wait/同步原语，避免完成方回调到已释放的等待句柄。
      Thread.Sleep(PollIntervalMs);
    }

    if (!task.IsCompleted)
    {
      return false;
    }

    ObserveFault(task);
    return true;
  }

  /// <summary>
  ///   观察已完成任务的异常（避免未观察异常在 GC 终结时再次抛出）；后台循环内部已记录过错误。
  /// </summary>
  /// <param name="task">已完成（或可能已完成）任务；<see langword="null" /> 时无操作。</param>
  internal static void ObserveFault(Task? task)
  {
    if (task is { IsFaulted: true })
    {
      _ = task.Exception;
    }
  }
}
