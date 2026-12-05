using System.Diagnostics;

using SbModbus.Compatibility;

namespace SbModbus.Transports.NetCore;

/// <summary>
///   基于系统单调时钟与 <see cref="Task.Delay(TimeSpan, CancellationToken)" /> 的默认时间源。
/// </summary>
internal sealed class SystemTimeSource : ITimeSource
{
  /// <summary>共享实例（无状态，可安全复用）。</summary>
  public static SystemTimeSource Instance { get; } = new();

  private SystemTimeSource()
  {
  }

  /// <inheritdoc />
  /// <remarks>
  ///   由 <see cref="Stopwatch.GetTimestamp" /> 换算成毫秒：单调递增、不受系统时钟调整影响，
  ///   且在 netstandard2.0 上同样可用（<c>Environment.TickCount64</c> 在该目标下不可用）。
  /// </remarks>
  public long GetTimestampMs() => (long)(Stopwatch.GetTimestamp() * (1000.0 / Stopwatch.Frequency));

  /// <inheritdoc />
  public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) =>
    delay <= TimeSpan.Zero
      ? default
      : new ValueTask(Task.Delay(delay, cancellationToken));
}
