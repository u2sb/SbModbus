using Microsoft.Extensions.Logging;

using Sb.Extensions.Singletons;

namespace SbModbus.Utils;

/// <summary>SbModbus 日志单例：全局唯一的日志实例 + Microsoft.Extensions.Logging 后端，
/// 未初始化时 <see cref="Logger" /> 为 <see langword="null" />，所有日志调用为空操作。</summary>
/// <remarks>由 <c>[Singleton]</c> 源生成器提供 <see cref="Instance" />；不产生 <c>Lazy&lt;T&gt;</c> 与锁成员。
/// <see cref="Logger" /> 读写线程安全（<see cref="Volatile" />）；重复 <see cref="Initialize" /> 只替换引用、
/// 不自动释放旧实例（可能仍有在途调用），其生命周期由创建/传入方控制。</remarks>
[Singleton(Lazy = false, GenerateLocks = false)]
public sealed partial class SbLogger
{
  private ILogger? _logger;

  private SbLogger()
  {
  }

  /// <summary>
  ///   日志实例（未初始化时为 <see langword="null" />；线程安全读取）。
  /// </summary>
  public ILogger? Logger => Volatile.Read(ref _logger);

  /// <summary>初始化日志系统；传 <see langword="null" /> 即恢复空操作。不调用也可，默认即空操作。</summary>
  /// <remarks>线程安全：并发调用只替换引用、后写者生效；旧实例不自动释放（见类型备注）。</remarks>
  public void Initialize(ILogger? logger) => Volatile.Write(ref _logger, logger);

  /// <summary>
  ///   重置为未初始化（日志恢复空操作）。仅供测试恢复全局状态，生产代码不应调用。
  /// </summary>
  internal void Reset() => Volatile.Write(ref _logger, null);

  /// <summary>
  ///   Debug 级别是否开启：用于在格式化十六进制串之前短路（插值参数会先求值，级别过滤救不了）。
  /// </summary>
  public bool IsDebugEnabled => Logger?.IsEnabled(LogLevel.Debug) == true;

  /// <summary>
  ///   Trace 级别是否开启：用于在格式化逐帧十六进制/解析细节之前短路（插值参数会先求值，级别过滤救不了）。
  /// </summary>
  public bool IsTraceEnabled => Logger?.IsEnabled(LogLevel.Trace) == true;

  /// <summary>
  ///   将字节数据格式化为十六进制字符串。
  /// </summary>
  public string ToHexString(ReadOnlySpan<byte> data)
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
