using System.Diagnostics;

namespace SbModbus.Tool.Bootstrap;

/// <summary>启动阶段计时：记录各阶段耗时，汇总为一行日志。</summary>
internal sealed class StartupTimeline
{
  private readonly Stopwatch _stopwatch = Stopwatch.StartNew();

  private readonly List<string> _stages = [];

  /// <summary>记录一个阶段的耗时。</summary>
  /// <param name="stage">阶段名。</param>
  public void Mark(string stage) => _stages.Add($"{stage} {_stopwatch.ElapsedMilliseconds}ms");

  /// <summary>阶段的汇总文本。</summary>
  public string Summary => string.Join(" / ", _stages);
}
