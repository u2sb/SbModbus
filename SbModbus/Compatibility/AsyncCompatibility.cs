using global::System;
using global::System.Threading;
using global::System.Threading.Tasks;

namespace SbModbus.Compatibility;

/// <summary>创建已完成的 ValueTask（移植自 Best.Extensions 的 Compatibility 层，仅保留 SbModbus 用到的部分）。</summary>
public static class ValueTaskCompat
{
  /// <summary>创建已完成的 <see cref="ValueTask{T}" />。</summary>
  public static ValueTask<T> FromResult<T>(T value)
  {
#if NETSTANDARD2_0 || NETSTANDARD2_1
    return new ValueTask<T>(value);
#else
    return ValueTask.FromResult(value);
#endif
  }

  /// <summary>获取已完成的 <see cref="ValueTask" />。</summary>
  public static ValueTask CompletedTask
  {
    get
    {
#if NETSTANDARD2_0 || NETSTANDARD2_1
      return default;
#else
      return ValueTask.CompletedTask;
#endif
    }
  }
}

#if NETSTANDARD2_0 || NETSTANDARD2_1
/// <summary>Task.WaitAsync 的旧 TFM 实现（netstandard2.0/2.1 无内建 WaitAsync）。</summary>
public static class TaskCompat
{
  /// <summary>带取消的等待。</summary>
  public static async Task WaitAsync(this Task task, CancellationToken ct)
  {
    if (task.IsCompleted || !ct.CanBeCanceled)
    {
      await task.ConfigureAwait(false);
      return;
    }

    var cancelled = new TaskCompletionSource<bool>();
    using (ct.Register(static state => ((TaskCompletionSource<bool>)state!).TrySetResult(true), cancelled))
    {
      if (await Task.WhenAny(task, cancelled.Task).ConfigureAwait(false) != task)
      {
        throw new OperationCanceledException(ct);
      }
    }

    await task.ConfigureAwait(false);
  }

  /// <summary>带超时的等待。</summary>
  public static async Task WaitAsync(this Task task, TimeSpan timeout)
  {
    if (task.IsCompleted || timeout == Timeout.InfiniteTimeSpan)
    {
      await task.ConfigureAwait(false);
      return;
    }

    if (await Task.WhenAny(task, Task.Delay(timeout)).ConfigureAwait(false) != task)
    {
      throw new TimeoutException();
    }

    await task.ConfigureAwait(false);
  }

  /// <summary>带超时与取消的等待。</summary>
  public static async Task WaitAsync(this Task task, TimeSpan timeout, CancellationToken ct)
  {
    if (task.IsCompleted || timeout == Timeout.InfiniteTimeSpan)
    {
      await task.ConfigureAwait(false);
      return;
    }

    if (await Task.WhenAny(task, Task.Delay(timeout, ct)).ConfigureAwait(false) != task)
    {
      throw new TimeoutException();
    }

    await task.ConfigureAwait(false);
  }

  /// <summary>带取消的等待。</summary>
  public static async Task<T> WaitAsync<T>(this Task<T> task, CancellationToken ct)
  {
    if (task.IsCompleted || !ct.CanBeCanceled)
    {
      return await task.ConfigureAwait(false);
    }

    var cancelled = new TaskCompletionSource<bool>();
    using (ct.Register(static state => ((TaskCompletionSource<bool>)state!).TrySetResult(true), cancelled))
    {
      if (await Task.WhenAny(task, cancelled.Task).ConfigureAwait(false) != task)
      {
        throw new OperationCanceledException(ct);
      }
    }

    return await task.ConfigureAwait(false);
  }

  /// <summary>带超时与取消的等待。</summary>
  public static async Task<T> WaitAsync<T>(this Task<T> task, TimeSpan timeout, CancellationToken ct)
  {
    if (task.IsCompleted || timeout == Timeout.InfiniteTimeSpan)
    {
      return await task.ConfigureAwait(false);
    }

    if (await Task.WhenAny(task, Task.Delay(timeout, ct)).ConfigureAwait(false) != task)
    {
      throw new TimeoutException();
    }

    return await task.ConfigureAwait(false);
  }
}
#endif

#if !NET8_0_OR_GREATER
/// <summary>CancellationTokenSource.CancelAsync 的旧 TFM 实现（CancelAsync 为 .NET 8 引入）。</summary>
public static class CancellationCompat
{
  /// <summary>同步取消并返回已完成任务。</summary>
  public static Task CancelAsync(this CancellationTokenSource cts)
  {
    cts.Cancel();
    return Task.CompletedTask;
  }
}
#endif
