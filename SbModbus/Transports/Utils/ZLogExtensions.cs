using Microsoft.Extensions.Logging;

using SbModbus.Utils;

namespace SbModbus.Transports.Utils;

/// <summary>日志扩展（Microsoft.Extensions.Logging 后端）：提供 <c>ZLog*</c> 形式的调用点
/// （<c>logger?.ZLogError(ex, $"...")</c>），内部按级别过滤后走 <see cref="ILogger.Log" />。</summary>
/// <remarks>插值字符串在调用点求值（非零分配），热点路径请配合 <see cref="SbLogger.IsDebugEnabled" /> /
/// <see cref="SbLogger.IsTraceEnabled" /> 短路。</remarks>
internal static class ZLogExtensions
{
  public static void ZLogTrace(this ILogger? logger, string message)
  {
    if (logger is null || !logger.IsEnabled(LogLevel.Trace))
    {
      return;
    }

    logger.Log(LogLevel.Trace, message);
  }

  public static void ZLogTrace(this ILogger? logger, Exception? exception, string message)
  {
    if (logger is null || !logger.IsEnabled(LogLevel.Trace))
    {
      return;
    }

    logger.Log(LogLevel.Trace, exception, message);
  }

  public static void ZLogDebug(this ILogger? logger, string message)
  {
    if (logger is null || !logger.IsEnabled(LogLevel.Debug))
    {
      return;
    }

    logger.Log(LogLevel.Debug, message);
  }

  public static void ZLogDebug(this ILogger? logger, Exception? exception, string message)
  {
    if (logger is null || !logger.IsEnabled(LogLevel.Debug))
    {
      return;
    }

    logger.Log(LogLevel.Debug, exception, message);
  }

  public static void ZLogInformation(this ILogger? logger, string message)
  {
    logger?.Log(LogLevel.Information, message);
  }

  public static void ZLogInformation(this ILogger? logger, Exception? exception, string message)
  {
    logger?.Log(LogLevel.Information, exception, message);
  }

  public static void ZLogWarning(this ILogger? logger, string message)
  {
    logger?.Log(LogLevel.Warning, message);
  }

  public static void ZLogWarning(this ILogger? logger, Exception? exception, string message)
  {
    logger?.Log(LogLevel.Warning, exception, message);
  }

  public static void ZLogError(this ILogger? logger, string message)
  {
    logger?.Log(LogLevel.Error, message);
  }

  public static void ZLogError(this ILogger? logger, Exception? exception, string message)
  {
    logger?.Log(LogLevel.Error, exception, message);
  }

  // ── 反序重载：(消息, 异常) ──

  public static void ZLogTrace(this ILogger? logger, string message, Exception? exception)
  {
    logger.ZLogTrace(exception, message);
  }

  public static void ZLogDebug(this ILogger? logger, string message, Exception? exception)
  {
    logger.ZLogDebug(exception, message);
  }

  public static void ZLogInformation(this ILogger? logger, string message, Exception? exception)
  {
    logger.ZLogInformation(exception, message);
  }

  public static void ZLogWarning(this ILogger? logger, string message, Exception? exception)
  {
    logger.ZLogWarning(exception, message);
  }

  public static void ZLogError(this ILogger? logger, string message, Exception? exception)
  {
    logger.ZLogError(exception, message);
  }
}
