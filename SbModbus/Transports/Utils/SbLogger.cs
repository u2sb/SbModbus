using Microsoft.Extensions.Logging;

using SbModbus.Transports.NetCore;

namespace SbModbus.Transports.Utils;

/// <summary>SbModbus 日志记录器（BestLib HwLogger 的 MEL 版）：直接使用 Microsoft.Extensions.Logging，
/// 未初始化时所有日志调用为空操作。</summary>
/// <remarks><see cref="Logger" /> 读写线程安全（<see cref="Volatile" /> / <see cref="Interlocked" />）；
/// 重复 <see cref="Initialize" /> 只替换引用、不自动释放旧实例（可能仍有在途调用），其生命周期由创建/传入方控制。</remarks>
public static class SbLogger
{
  private static ILogger? _logger;

  /// <summary>
  ///   日志实例（初始化后可用；线程安全读取）。
  /// </summary>
  public static ILogger? Logger => Volatile.Read(ref _logger);

  /// <summary>初始化日志系统，须在使用任何日志功能前调用；传 <see langword="null" /> 即恢复空操作。</summary>
  /// <remarks>线程安全：并发调用只替换引用、后写者生效；旧实例不自动释放（见类型备注）。</remarks>
  public static void Initialize(ILogger? logger)
  {
    Interlocked.Exchange(ref _logger, logger);

    // 网络引擎日志走同一实例：未初始化前 NetLogger 为空操作
    NetLogger.Initialize(logger);
  }

  /// <summary>
  ///   重置为未初始化（日志恢复空操作）。仅供测试恢复全局状态，生产代码不应调用。
  /// </summary>
  internal static void Reset()
  {
    Interlocked.Exchange(ref _logger, null);
    NetLogger.Reset();
  }

  /// <summary>
  ///   Debug 级别是否开启：用于在格式化十六进制串之前短路（插值参数会先求值，级别过滤救不了）。
  /// </summary>
  public static bool IsDebugEnabled => Logger?.IsEnabled(LogLevel.Debug) == true;

  /// <summary>
  ///   Trace 级别是否开启：用于在格式化逐帧十六进制/解析细节之前短路（插值参数会先求值，级别过滤救不了）。
  /// </summary>
  public static bool IsTraceEnabled => Logger?.IsEnabled(LogLevel.Trace) == true;

  /// <summary>
  ///   将字节数据格式化为十六进制字符串。
  /// </summary>
  public static string ToHexString(ReadOnlySpan<byte> data)
  {
    if (data.IsEmpty)
    {
      return string.Empty;
    }

#if NETSTANDARD2_0
    var builder = new System.Text.StringBuilder(data.Length * 3);

    for (var i = 0; i < data.Length; i++)
    {
      if (i > 0)
      {
        builder.Append(' ');
      }

      builder.Append(data[i].ToString("X2"));
    }

    return builder.ToString();
#else
    Span<char> chars = data.Length * 3 <= 64 ? stackalloc char[64] : new char[data.Length * 3];
    var written = 0;

    for (var i = 0; i < data.Length; i++)
    {
      if (i > 0)
      {
        chars[written++] = ' ';
      }

      data[i].TryFormat(chars[written..], out var f, "X2");
      written += f;
    }

    return new string(chars[..written]);
#endif
  }
}
