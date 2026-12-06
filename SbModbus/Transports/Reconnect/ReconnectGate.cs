using SbModbus.Transports.Utils;
using CommunityToolkit.Diagnostics;

using SbModbus.Compatibility;

namespace SbModbus.Transports.Reconnect;

/// <summary>
///   重连仲裁门：每个 <see cref="BaseTransport" /> 实例一个，把多个调用方（共享同一条传输的多台设备、
///   多个协议客户端）的 Reconnect 收敛成单飞操作。
/// </summary>
/// <remarks>
///   <para>
///     规则：
///     <list type="bullet">
///       <item>
///         <description>只管重连：Connect / Disconnect 是正常操作，由 <see cref="BaseTransport" /> 直接执行核心，不进入门；</description>
///       </item>
///       <item>
///         <description>单飞：已有在飞重连时，后来的 Reconnect 不进入核心，等待同一结果；</description>
///       </item>
///       <item>
///         <description>所有权：第一个进入的调用方是 owner，其取消令牌进入核心；等待者只用自己的令牌约束等待；</description>
///       </item>
///       <item>
///         <description>
///           强制取消（Connect / Disconnect / 链路已断开）：取消 owner 令牌、递增代次、等待者立即得到 <see langword="false" />；
///           旧操作迟到完成只做补偿清理，不发布 <see langword="true" />；
///         </description>
///       </item>
///       <item>
///         <description>取消路径不等待在飞重连：事件回调内调用 Connect / Disconnect 也直接执行，因此不存在自等待。</description>
///       </item>
///     </list>
///   </para>
///   <para>
///     每个在飞操作只有一个完成信号（<see cref="TaskCompletionSource{TResult}" />）和一个链接取消源，
///     状态只用 <see cref="IsBusy" /> 表达（判断 <see cref="_current" /> 即可，不维护状态枚举）。
///     本类型不缓存连接态（<c>IsConnected</c> 一律现查）、不改写也不吞 <see cref="TransportState" /> 事件；
///     状态事件仍由各传输 / 内部网络实现发布。
///   </para>
/// </remarks>
internal sealed class ReconnectGate
{
  private readonly Func<CancellationToken, ValueTask> _compensatingDisconnect;
  private readonly Func<bool> _isConnected;
  private readonly Func<CancellationToken, ValueTask<bool>> _reconnectCore;

  /// <summary>门锁：保护 <see cref="_current" /> / <see cref="_generation" /> / <see cref="_disposed" /> / 补偿开关。</summary>
  private readonly Lock _sync = new();

  /// <summary>作废后旧操作迟到完成时是否补偿断开（强制断开 / 链路已断为 true，强制连接为 false）。</summary>
  private bool _compensateStaleCompletion;

  private Operation? _current;
  private bool _disposed;
  private long _generation;

  /// <summary>创建重连仲裁门。</summary>
  /// <param name="reconnectCore">重连核心（"先拆后连"语义由核心自己保持；禁止再调公开的 Connect / Disconnect / Reconnect）。</param>
  /// <param name="isConnected">现查连接态（门不缓存）。</param>
  /// <param name="compensatingDisconnect">
  ///   补偿断开（= 传输的断开核心）：只用于"旧重连迟到完成却把链路留成连接态"的收尾，
  ///   不是 Disconnect 操作本身（Disconnect 由 <see cref="BaseTransport" /> 直接执行核心）。
  /// </param>
  internal ReconnectGate(
    Func<CancellationToken, ValueTask<bool>> reconnectCore,
    Func<bool> isConnected,
    Func<CancellationToken, ValueTask> compensatingDisconnect)
  {
    Guard.IsNotNull(reconnectCore);
    Guard.IsNotNull(isConnected);
    Guard.IsNotNull(compensatingDisconnect);

    _reconnectCore = reconnectCore;
    _isConnected = isConnected;
    _compensatingDisconnect = compensatingDisconnect;
  }

  /// <summary>是否有在飞的重连（<c>Init</c> 等"绕过仲裁"的入口据此拒绝）。</summary>
  internal bool IsBusy
  {
    get
    {
      lock (_sync)
      {
        return _current is not null;
      }
    }
  }

  /// <summary>是否已进入释放（诊断 / 测试用）：释放后不再接受新的重连。</summary>
  internal bool IsDisposed
  {
    get
    {
      lock (_sync)
      {
        return _disposed;
      }
    }
  }

  /// <summary>代次（诊断 / 测试用，不是公开契约）：每次作废在飞重连或释放递增。</summary>
  internal long Generation => Volatile.Read(ref _generation);

  /// <summary>
  ///   重连：即便已连接也执行一次强制重连（保留"先拆后连"语义）；已有在飞重连时等待同一结果。
  /// </summary>
  /// <param name="ct">调用方取消令牌（owner 进入核心，等待者只约束自己的等待）。</param>
  /// <returns>重连后是否已连接。</returns>
  /// <exception cref="OperationCanceledException">调用方取消，或 owner 操作被强制取消 / 释放。</exception>
  internal ValueTask<bool> ReconnectAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();

    Operation? existing;
    Operation? started = null;

    lock (_sync)
    {
      if (_disposed)
      {
        SbLogger.Instance.Logger?.ZLogDebug($"传输正在释放，忽略重连请求");
        return ValueTaskCompat.FromResult(false);
      }

      existing = _current;
      if (existing is null)
      {
        // Reconnect 即便已连接也保留"先拆后连"语义：不像 Connect 那样现查短路
        started = new Operation(ct, _generation);
        _current = started;
      }
    }

    if (started is null)
    {
      return WaitWaiterAsync(existing!, ct);
    }

    // 顺序很重要：owner 的等待任务先在核心启动前建立（令牌注册在同步段完成），
    // 否则同步完成的核心会先结算并释放链接 CTS。
    var ownerWait = WaitOwnerAsync(started);

    // 核心在锁外启动：同步完成的核心不会在持锁时重入本门
    _ = RunCoreAsync(started);

    return new ValueTask<bool>(ownerWait);
  }

  /// <summary>作废在飞重连：owner 取消、等待者立即 <see langword="false" />、代次递增；不等待在飞操作。</summary>
  /// <remarks>
  ///   由强制入口调用：<see cref="BaseTransport.ConnectAsync" /> / <see cref="BaseTransport.DisconnectAsync" />
  ///   进入前作废，<see cref="ConnectedTransportBase.MarkDisconnected" /> 在链路已断时作废。
  ///   没有在飞重连时是空操作（不递增代次）。
  /// </remarks>
  /// <param name="reason">作废原因（日志用）。</param>
  /// <param name="compensateStaleCompletion">
  ///   旧操作迟到完成却把链路留成连接态时是否补偿断开：强制断开 / 链路已断为 <see langword="true" />；
  ///   强制连接为 <see langword="false" />（连接本来就希望链路可用，补偿断开反而会拆掉刚建立的链路）。
  /// </param>
  internal void CancelInFlight(string reason, bool compensateStaleCompletion)
  {
    var invalidated = false;

    lock (_sync)
    {
      _compensateStaleCompletion = compensateStaleCompletion;

      var current = _current;
      if (current is not null)
      {
        Invalidate(current);
        invalidated = true;
      }
    }

    if (invalidated)
    {
      SbLogger.Instance.Logger?.ZLogDebug($"传输仲裁：{reason}，作废在飞的重连操作");
    }
  }

  /// <summary>
  ///   传输侧报告"链路已断开"：作废在飞重连（其结果不再可信），下一次 Reconnect 开启新一代。
  /// </summary>
  /// <remarks>
  ///   典型场景：重连核心在校验/启动读循环期间又观察到对端断开（如命名管道服务端刚连上就 EOF），
  ///   此时从断开通知里发起的新操作不应与已经作废的操作合并，否则会得到一个"假成功"且再无人等待新客户端。
  ///   没有在飞重连时是空操作。由 <see cref="ConnectedTransportBase.MarkDisconnected" /> 调用；
  ///   等价于 <see cref="CancelInFlight" /> 并开启迟到完成补偿（链路已被判定断开，旧操作把链路拉起必须拆掉）。
  /// </remarks>
  /// <param name="reason">断开原因（日志用）。</param>
  internal void InvalidateInFlight(string reason) => CancelInFlight(reason, true);

  /// <summary>标记释放中：在飞重连作废（owner 取消、等待者 <c>false</c>），此后不再接受新的重连。</summary>
  /// <remarks>由 <see cref="BaseTransport.Dispose" /> 调用；不在此处调用断开核心（释放路径由传输自身清理）。</remarks>
  internal void MarkDisposing()
  {
    lock (_sync)
    {
      if (_disposed)
      {
        return;
      }

      _disposed = true;

      var current = _current;
      if (current is not null)
      {
        Invalidate(current);
      }
    }
  }

  /// <summary>owner 等待：用自己的链接令牌，强制取消 / 释放时以取消结束，正常结算返回共享结果。</summary>
  private static async Task<bool> WaitOwnerAsync(Operation op)
  {
    var connected = await op.Completion.Task.WaitAsync(op.Token).ConfigureAwait(false);

    // 取消归属优先于共享结果：核心可能因取消而以 false 结算（甚至与结算同刻完成），
    // 但 owner 侧必须按"取消 / OCE"呈现（矩阵：owner 取消 / 强制断开 → OCE）。
    op.Token.ThrowIfCancellationRequested();

    return connected;
  }

  /// <summary>等待者等待：只用自己的令牌约束等待，只结束自己，不影响 owner 与核心。</summary>
  private static async ValueTask<bool> WaitWaiterAsync(Operation op, CancellationToken ct) =>
    await op.Completion.Task.WaitAsync(ct).ConfigureAwait(false);

  private async Task RunCoreAsync(Operation op)
  {
    var connected = false;

    try
    {
      connected = await _reconnectCore(op.Token).ConfigureAwait(false);
    }
    catch (OperationCanceledException)
    {
      // owner 取消 / 强制取消：核心观察到取消即按失败结算（owner 自身由等待的令牌抛 OCE）
      connected = false;
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogError(ex, $"传输重连核心失败");
      connected = false;
    }
    finally
    {
      try
      {
        Settle(op, connected);
      }
      catch (Exception ex)
      {
        // 结算异常不能变成未观察的 Task 异常（核心 Task 无人 await）
        SbLogger.Instance.Logger?.ZLogError(ex, $"传输仲裁结算失败");
      }
    }
  }

  /// <summary>结算一次重连：发布共享结果、释放在飞标记、必要时做迟到完成的补偿断开。</summary>
  /// <remarks>代次已变（被强制取消 / 释放作废）时不发布成功；核心迟到完成却把链路留成已连接时补偿断开一次。</remarks>
  private void Settle(Operation op, bool connected)
  {
    var compensate = false;

    lock (_sync)
    {
      if (ReferenceEquals(_current, op))
      {
        _current = null;
      }

      var stale = op.Generation != _generation;
      if (stale)
      {
        // 旧操作迟到完成：不发布成功（等待者早已在强制取消时拿到 false）
        connected = false;
      }

      op.Completion.TrySetResult(connected);

      // 迟到完成却把链路留成已连接：补偿断开；新一代已接管、释放中或强制连接已接管则不越权
      compensate = stale && _compensateStaleCompletion && !_disposed && _current is null && _isConnected();
    }

    // 链接 CTS 到这里才释放：进入核心前 owner 的等待注册已建立，核心退出后不再使用令牌
    op.DisposeCts();

    if (compensate)
    {
      ScheduleCompensatingDisconnect();
    }
  }

  /// <summary>作废一次在飞操作（须持有 <see cref="_sync" />）：递增代次、owner 取消、等待者立即 false。</summary>
  private void Invalidate(Operation op)
  {
    _generation++;

    if (ReferenceEquals(_current, op))
    {
      _current = null;
    }

    // 先取消 owner 令牌（owner 以取消结束），再发布 false（等待者立即返回）。
    // 顺序不能反：若先完成共享结果，owner 的等待可能先拿到 false 而看不到取消。
    op.CancelOwner();
    op.Completion.TrySetResult(false);
  }

  /// <summary>旧操作迟到的补偿断开（线程池执行，不阻塞结算路径）。</summary>
  private void ScheduleCompensatingDisconnect()
  {
    _ = Task.Run(async () =>
    {
      try
      {
        lock (_sync)
        {
          // 新一代已接管（或有新操作在飞）时不越权改动链路；释放中由传输自身清理
          if (_disposed || _current is not null || !_isConnected())
          {
            return;
          }
        }

        await _compensatingDisconnect(CancellationToken.None).ConfigureAwait(false);
      }
      catch (Exception ex)
      {
        SbLogger.Instance.Logger?.ZLogError(ex, $"传输仲裁补偿断开失败");
      }
    });
  }

  /// <summary>一次在飞的重连操作：一个完成信号 + 一个链接取消源。</summary>
  private sealed class Operation
  {
    private readonly CancellationTokenSource _cts;

    internal Operation(CancellationToken callerToken, long generation)
    {
      Generation = generation;

      // owner 的调用方令牌链入核心令牌：owner 取消、强制取消、释放都经这一个令牌被核心观察到
      _cts = CancellationTokenSource.CreateLinkedTokenSource(callerToken);
      Token = _cts.Token;
      Completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>创建时捕获的代次；与门当前代次不一致即为过期操作。</summary>
    internal long Generation { get; }

    /// <summary>共享结果（只共享该 Task，不共享 ValueTask / 令牌）。</summary>
    internal TaskCompletionSource<bool> Completion { get; }

    /// <summary>核心令牌（= owner 调用方令牌 + 强制取消 / 释放取消）；创建时捕获，CTS 释放后仍可安全读取状态。</summary>
    internal CancellationToken Token { get; }

    internal void CancelOwner()
    {
      try
      {
        _cts.Cancel();
      }
      catch (Exception ex)
      {
        // 取消回调抛出的异常不能阻断仲裁流程
        SbLogger.Instance.Logger?.ZLogWarning(ex, $"传输仲裁：取消 owner 令牌失败");
      }
    }

    internal void DisposeCts()
    {
      try
      {
        _cts.Dispose();
      }
      catch (Exception ex)
      {
        SbLogger.Instance.Logger?.ZLogDebug(ex, $"传输仲裁：释放操作 CTS 失败");
      }
    }
  }
}
