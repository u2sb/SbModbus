using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace SbModbus.Transports.NetCore;

/// <summary>网络引擎静态日志入口（MEL 后端，与 <see cref="Utils.SbLogger" /> 共享同一实例）。</summary>
/// <remarks>未初始化时 <see cref="Instance" /> 返回 <see cref="NullLogger" />，所有调用为空操作。
/// 初始化用 <see cref="SbModbus.Transports.Utils.SbLogger.Initialize(Microsoft.Extensions.Logging.ILogger?)" />（内部转接本入口）。
/// 读写为 <see cref="Volatile" /> 无锁原子操作：每次日志调用都要读 <see cref="Instance" />，加锁会在这条热路径上产生竞争。</remarks>
internal static class NetLogger
{
  private static ILogger? _logger;

  /// <summary>是否已初始化。</summary>
  public static bool IsInitialized => Volatile.Read(ref _logger) is not null;

  /// <summary>
  ///   当前网络日志实例；未初始化返回 <see cref="NullLogger" />（空操作、不输出）。
  /// </summary>
  public static ILogger Instance => (ILogger?)Volatile.Read(ref _logger) ?? NullLogger.Instance;

  /// <summary>以现成 ILogger 接入。</summary>
  public static void Initialize(ILogger? logger) => Volatile.Write(ref _logger, logger);

  /// <summary>重置为未初始化（日志恢复空操作）。</summary>
  public static void Reset() => Volatile.Write(ref _logger, null);
}
