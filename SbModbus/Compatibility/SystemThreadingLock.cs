// 同步锁 Lock 的 polyfill（移植自 BestLib src/Shared/SystemThreadingLock.cs，public 版）：
// 仅在 < net9.0 目标编译，net9.0+ 目标为空（BCL 自带 System.Threading.Lock）。
// 经 csproj 的全局 Using 别名（Alias="Lock"）参与名称解析，代码里直接写 `Lock`。
#if !NET9_0_OR_GREATER
using System.Runtime.CompilerServices;
using System;
using System.Threading;

namespace SbModbus.Threading;

/// <summary>供 <c>netstandard2.0</c> / <c>netstandard2.1</c> / <c>net6.0</c> / <c>net8.0</c> 等旧目标使用的 <c>System.Threading.Lock</c> polyfill：对自身监视器的薄封装，可与 <c>lock (x)</c> 互操作且可重入。</summary>
/// <remarks>仅在 <c>net9.0</c> 以下目标编译；实现最终走 <see cref="Monitor" />，没有 BCL 的进入/退出优化。</remarks>
public sealed class Lock
{
  /// <summary>创建实例。与 BCL 版本一致，可直接 <c>new Lock()</c>。</summary>
  public Lock()
  {
  }

  /// <summary>当前线程是否持有此锁。</summary>
  public bool IsHeldByCurrentThread => Monitor.IsEntered(this);

  /// <summary>进入锁；若已被其它线程持有则阻塞等待。</summary>
  [MethodImpl(MethodImplOptions.AggressiveInlining)]
  public void Enter() => Monitor.Enter(this);

  /// <summary>尝试立即进入锁。</summary>
  /// <returns>成功进入返回 <see langword="true" />；否则返回 <see langword="false" />。</returns>
  [MethodImpl(MethodImplOptions.AggressiveInlining)]
  public bool TryEnter() => Monitor.TryEnter(this);

  /// <summary>在指定超时内尝试进入锁；成功返回 <see langword="true" />。</summary>
  /// <param name="timeout">等待时长；<c>-1</c> 毫秒表示无限等待。</param>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout" /> 为负且不等于无限等待。</exception>
  [MethodImpl(MethodImplOptions.AggressiveInlining)]
  public bool TryEnter(TimeSpan timeout) => Monitor.TryEnter(this, timeout);

  /// <summary>在指定毫秒超时内尝试进入锁；成功返回 <see langword="true" />。</summary>
  /// <param name="millisecondsTimeout">等待毫秒数；<c>-1</c> 表示无限等待。</param>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="millisecondsTimeout" /> 为负且不等于无限等待。</exception>
  [MethodImpl(MethodImplOptions.AggressiveInlining)]
  public bool TryEnter(int millisecondsTimeout) => Monitor.TryEnter(this, millisecondsTimeout);

  /// <summary>退出锁。</summary>
  /// <exception cref="SynchronizationLockException">当前线程未持有此锁。</exception>
  [MethodImpl(MethodImplOptions.AggressiveInlining)]
  public void Exit() => Monitor.Exit(this);

  /// <summary>进入锁并返回 <see cref="Scope" />；其 <c>Dispose</c> 退出锁，配合 <c>using</c> 使用。</summary>
  /// <remarks><c>Thread.Abort</c> 可能在 <c>Monitor.Enter</c> 与返回之间中断线程，故先记 <c>lockTaken</c>、异常时补偿退出（.NET Framework 上只能尽力保证）。</remarks>
  public Scope EnterScope()
  {
    var lockTaken = false;
    try
    {
      Monitor.Enter(this, ref lockTaken);
      return new Scope(this);
    }
    catch (ThreadAbortException)
    {
      if (lockTaken)
      {
        Monitor.Exit(this);
      }

      throw;
    }
  }

  /// <summary>由 <see cref="EnterScope" /> 返回的可释放结构；释放时退出锁。</summary>
  /// <param name="lock">所属锁。</param>
  public readonly ref struct Scope(Lock @lock)
  {
    /// <summary>退出锁。递归持有时只退出一次。</summary>
    /// <exception cref="SynchronizationLockException">当前线程未持有此锁。</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly void Dispose() => @lock.Exit();
  }
}
#endif
