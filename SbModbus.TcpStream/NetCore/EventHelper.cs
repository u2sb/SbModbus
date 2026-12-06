using Microsoft.Extensions.Logging;

using SbModbus.Compatibility;

namespace SbModbus.TcpStream.NetCore;

internal static class EventHelper
{
  /// <summary>日志实例：每次读取 <see cref="SbLogger.Logger" />（未初始化时为 null）。</summary>
  /// <remarks>动态读取，<c>SbLogger.Instance.Initialize</c> 调用后立即生效。</remarks>
  public static ILogger? Logger => SbLogger.Instance.Logger;

  /// <summary>处理器异常观察点：EventHelper 捕获处理器异常后触发，宿主可接入监控或告警。</summary>
  /// <remarks>处理器抛异常不中断同一事件的其余处理器；本事件订阅者抛异常只记 Debug，不影响派发。</remarks>
  internal static event Action<Exception, object?>? HandlerError;

  internal static void Fire(EventHandler? handler, object sender)
  {
    if (handler is null)
    {
      return;
    }

#if NET10_0_OR_GREATER
    // 零分配枚举（struct enumerator）；netstandard2.0 走下面的 GetInvocationList 分支
    foreach (var h in Delegate.EnumerateInvocationList(handler))
#else
    foreach (EventHandler h in handler.GetInvocationList())
#endif
    {
      try
      {
        h.Invoke(sender, EventArgs.Empty);
      }
      catch (Exception ex)
      {
        ReportHandlerError(ex, sender);
      }
    }
  }

  internal static void Fire<T>(EventHandler<T>? handler, object sender, T args)
  {
    if (handler is null)
    {
      return;
    }

#if NET10_0_OR_GREATER
    foreach (var h in Delegate.EnumerateInvocationList(handler))
#else
    foreach (EventHandler<T> h in handler.GetInvocationList())
#endif
    {
      try
      {
        h.Invoke(sender, args);
      }
      catch (Exception ex)
      {
        ReportHandlerError(ex, sender);
      }
    }
  }

  /// <summary>
  ///   派发到不可变处理器快照数组（快照可被写路径无锁读取；逐处理器独立 catch，互不影响）。
  /// </summary>
  internal static void Fire<T>(EventHandler<T>[] handlers, object sender, T args)
  {
    foreach (var h in handlers)
    {
      try
      {
        h.Invoke(sender, args);
      }
      catch (Exception ex)
      {
        ReportHandlerError(ex, sender);
      }
    }
  }

  /// <summary>派发并返回首个处理器异常；其余处理器仍全部执行。</summary>
  /// <remarks>异常按 Error 记录并触发 <see cref="HandlerError" />。与 <c>Fire&lt;T&gt;</c> 的区别是回传异常，供调用方判断处理器失败并决定数据保留策略（推送派发中处理器失败不能当作已消费而丢弃整窗数据）。</remarks>
  /// <returns>首个处理器异常；全部成功时为 <see langword="null" />。</returns>
  internal static Exception? FireWithFault<T>(EventHandler<T>? handler, object sender, T args)
  {
    if (handler is null)
    {
      return null;
    }

    Exception? firstFault = null;
#if NET10_0_OR_GREATER
    foreach (var h in Delegate.EnumerateInvocationList(handler))
#else
    foreach (EventHandler<T> h in handler.GetInvocationList())
#endif
    {
      try
      {
        h.Invoke(sender, args);
      }
      catch (Exception ex)
      {
        firstFault ??= ex;
        ReportHandlerError(ex, sender);
      }
    }

    return firstFault;
  }

  /// <summary>处理器异常上报：Error 日志（带异常对象，保留堆栈）+ <see cref="HandlerError" /> 观察点（观察者异常不影响派发）。</summary>
  private static void ReportHandlerError(Exception exception, object? sender)
  {
    Logger.ZLogError(exception, $"Event handler threw on {sender?.GetType().Name ?? "unknown"}");

    try
    {
      HandlerError?.Invoke(exception, sender);
    }
    catch (Exception observerEx)
    {
      Logger.ZLogDebug($"HandlerError observer threw: {observerEx.Message}");
    }
  }
}
