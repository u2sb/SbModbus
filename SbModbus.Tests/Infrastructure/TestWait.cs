using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace SbModbus.Tests;

/// <summary>有界等待统一入口（测试基础设施）。</summary>
/// <remarks>禁止 <see cref="Thread.Sleep(int)" /> 与把 <c>Task.Delay</c> 当同步手段；轮询状态只用 <see cref="WaitUntilAsync" />。后台任务、读循环、事件、Dispose 的等待都必须有超时，默认 2s，超时抛 <see cref="TimeoutException" />。</remarks>
internal static class TestWait
{
  /// <summary>默认有界等待上限（2s）。</summary>
  public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(2);

  /// <summary>条件轮询的默认间隔（10ms）：只用于 <see cref="WaitUntilAsync" /> 内部。</summary>
  public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromMilliseconds(10);

  /// <summary>有界等待一个 <see cref="Task" />（超时抛 <see cref="TimeoutException" />）。</summary>
  /// <param name="task">被等待的任务。</param>
  /// <param name="timeout">上限，默认 <see cref="DefaultTimeout" />。</param>
  /// <param name="description">诊断描述；省略时由调用点表达式自动填充。</param>
  public static async Task WaitAsync(Task task,
    TimeSpan? timeout = null,
    [CallerArgumentExpression(nameof(task))] string? description = null)
  {
    var limit = timeout ?? DefaultTimeout;

    try
    {
      await task.WaitAsync(limit).ConfigureAwait(false);
    }
    catch (TimeoutException ex)
    {
      throw new TimeoutException($"有界等待超时（{limit.TotalMilliseconds:0}ms）：{description ?? "任务"}", ex);
    }
  }

  /// <summary>有界等待一个 <see cref="Task{TResult}" /> 并返回结果。</summary>
  /// <param name="task">被等待的任务。</param>
  /// <param name="timeout">上限，默认 <see cref="DefaultTimeout" />。</param>
  /// <param name="description">诊断描述；省略时由调用点表达式自动填充。</param>
  public static async Task<T> WaitAsync<T>(Task<T> task,
    TimeSpan? timeout = null,
    [CallerArgumentExpression(nameof(task))] string? description = null)
  {
    var limit = timeout ?? DefaultTimeout;

    try
    {
      return await task.WaitAsync(limit).ConfigureAwait(false);
    }
    catch (TimeoutException ex)
    {
      throw new TimeoutException($"有界等待超时（{limit.TotalMilliseconds:0}ms）：{description ?? "任务"}", ex);
    }
  }

  /// <summary>有界等待一个 <see cref="ValueTask" />。</summary>
  /// <param name="task">被等待的任务。</param>
  /// <param name="timeout">上限，默认 <see cref="DefaultTimeout" />。</param>
  /// <param name="description">诊断描述；省略时由调用点表达式自动填充。</param>
  public static Task WaitAsync(ValueTask task,
    TimeSpan? timeout = null,
    [CallerArgumentExpression(nameof(task))] string? description = null) =>
    WaitAsync(task.AsTask(), timeout, description);

  /// <summary>有界等待一个条件成立（轮询间隔 <see cref="DefaultPollInterval" />）；条件不成立时抛 <see cref="TimeoutException" />。</summary>
  /// <param name="condition">条件（应为幂等、无副作用的观察）。</param>
  /// <param name="timeout">上限，默认 <see cref="DefaultTimeout" />。</param>
  /// <param name="pollInterval">轮询间隔，默认 <see cref="DefaultPollInterval" />。</param>
  /// <param name="description">诊断描述；省略时由调用点表达式自动填充。</param>
  /// <param name="ct">外部取消。</param>
  public static async Task WaitUntilAsync(Func<bool> condition,
    TimeSpan? timeout = null,
    TimeSpan? pollInterval = null,
    [CallerArgumentExpression(nameof(condition))] string? description = null,
    CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(condition);

    var limit = timeout ?? DefaultTimeout;
    var interval = pollInterval ?? DefaultPollInterval;

    if (condition())
    {
      return;
    }

    var stopwatch = Stopwatch.StartNew();

    while (!condition())
    {
      if (stopwatch.Elapsed >= limit)
      {
        throw new TimeoutException($"条件等待超时（{limit.TotalMilliseconds:0}ms）：{description ?? "条件"} 始终不成立");
      }

      // 轮询间隔用 Task.Delay 是"等待自身节奏"，不是同步手段；所有同步都经由本 helper 的有界循环。
      await Task.Delay(interval, ct).ConfigureAwait(false);
    }
  }

  /// <summary>同步有界条件等待；超时抛 <see cref="TimeoutException" />。</summary>
  /// <param name="condition">条件。</param>
  /// <param name="timeout">上限，默认 <see cref="DefaultTimeout" />。</param>
  /// <param name="description">诊断描述；省略时由调用点表达式自动填充。</param>
  public static void WaitUntil(Func<bool> condition,
    TimeSpan? timeout = null,
    [CallerArgumentExpression(nameof(condition))] string? description = null)
  {
    ArgumentNullException.ThrowIfNull(condition);

    var limit = timeout ?? DefaultTimeout;

    if (!SpinWait.SpinUntil(condition, limit))
    {
      throw new TimeoutException($"条件等待超时（{limit.TotalMilliseconds:0}ms）：{description ?? "条件"} 始终不成立");
    }
  }
}
