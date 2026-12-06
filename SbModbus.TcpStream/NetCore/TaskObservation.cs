using Microsoft.Extensions.Logging;

using SbModbus.Compatibility;

namespace SbModbus.TcpStream.NetCore;

/// <summary>fire-and-forget 任务的故障观察。</summary>
/// <remarks>清理、补发、生命周期回调里的 <c>_ = SomeAsync()</c> 若以异常结束，异常会随 Task 进入 <see cref="System.Threading.Tasks.TaskScheduler.UnobservedTaskException" />（进程级事件，通常无人订阅，故障不可见）。
/// 该类给这些任务挂一个仅故障的延续：不阻塞发起方、不改变返回值，只把异常记到日志；取消视为正常、不记录，避免重连/收敛路径刷日志。</remarks>
internal static class TaskObservation
{
  /// <summary>观察任务故障（若已完成且 faulted 立即记录；否则挂仅故障延续）。</summary>
  internal static void Observe(Task task, ILogger? logger, string operation)
  {
    if (task.IsCompleted)
    {
      if (task.IsFaulted)
      {
        logger.ZLogError($"{operation} failed: {task.Exception?.GetBaseException().Message}");
      }

      return;
    }

    _ = task.ContinueWith(
      static (t, state) =>
      {
        try
        {
          var (log, op) = ((ILogger? Logger, string Operation))state!;
          log.ZLogError($"{op} failed: {t.Exception?.GetBaseException().Message}");
        }
        catch
        {
          // 观察器自身不能把故障二次抛出，否则延续任务会变成新的 UnobservedTaskException。
        }
      },
      (logger, operation),
      CancellationToken.None,
      TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
      TaskScheduler.Default);
  }
}
