using SbModbus.Compatibility;

namespace SbModbus.Transports.NetCore;

/// <summary>时间源抽象。</summary>
/// <remarks>
///   库内部不直接依赖 <see cref="Task.Delay(TimeSpan, CancellationToken)" /> 与墙钟，避免时钟回拨影响；
///   测试可注入假时间源，把重连退避、空闲超时等场景在毫秒内跑完。默认实现为 <see cref="SystemTimeSource" />。
/// </remarks>
internal interface ITimeSource
{
  /// <summary>
  ///   获取单调递增的毫秒时间戳（不随系统时钟调整而变化）。
  ///   用于计算"距上次活跃过了多久"，只做减法，不做绝对时间比较。
  /// </summary>
  long GetTimestampMs();

  /// <summary>
  ///   异步等待指定时长。
  /// </summary>
  /// <param name="delay">等待时长；小于等于零时立即完成。</param>
  /// <param name="cancellationToken">取消令牌。</param>
  ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default);
}
