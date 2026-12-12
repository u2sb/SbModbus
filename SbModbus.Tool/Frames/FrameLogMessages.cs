using Microsoft.Extensions.Logging;
using ZLogger;

namespace SbModbus.Tool.Frames;

/// <summary>帧日志的生成方法：ZLogger 源生成器负责 UTF8 直写，避免装箱与格式化分配。</summary>
internal static partial class FrameLogMessages
{
  /// <summary>记一行帧日志（整行已按 TAB 规则拼好，文件空前缀，行即可解析）。</summary>
  /// <param name="logger">日志。</param>
  /// <param name="line">完整行：时间 TAB 通道 TAB 方向 TAB 长度 TAB HEX。</param>
  [ZLoggerMessage(LogLevel.Information, "{line}")]
  public static partial void Line(this ILogger logger, string line);
}
