using SbModbus.Compatibility;

namespace SbModbus.Protocol;

/// <summary>帧校验严格度开关。</summary>
/// <remarks>默认 <see cref="Strict" /> 为 <see langword="false" />，即 warn-only：坏帧按各协议既有语义记录日志或计数后丢弃或跳过。置 <see langword="true" /> 时帧校验失败点抛对应协议异常，便于现场暴露坏帧与噪声；该开关为进程级全局配置，仅应在受控调试或专项排查时开启。已接入严格模式的失败点：Modbus TCP 协议标识非法或 PDU 长度越界、Modbus RTU CRC 不匹配或写多寄存器 byteCount 不匹配、MT-SICS 应答行格式非法；其余协议保持 warn-only 计数语义。</remarks>
public static class ProtocolFrameValidation
{
  /// <summary>
  ///   是否对帧校验失败抛异常；默认 <see langword="false" />（warn-only，兼容旧行为）。
  /// </summary>
  public static bool Strict { get; set; }

  /// <summary>
  ///   文档名别名：等价于 <see cref="Strict" />（`StrictFrameValidation=false`/warn-only 即指本项）。
  /// </summary>
  public static bool StrictFrameValidation
  {
    get => Strict;
    set => Strict = value;
  }

  /// <summary>
  ///   严格模式抛 <paramref name="exception" />；非严格模式返回（调用方继续 warn/drop）。
  /// </summary>
  /// <param name="exception">与失败点对应的协议异常。</param>
  public static void ThrowIfStrict(Exception exception)
  {
    if (Strict)
    {
      throw exception;
    }
  }
}

/// <summary>协议层默认上限：统一跨协议“连续跳过帧或行”的上限，集中一处便于文档与测试对齐。</summary>
internal static class ProtocolDefaultLimits
{
  /// <summary>
  ///   连续跳过/丢弃的帧或行上限（统一值）：SBI <c>MaxSkippedLines</c> 与 xBPI <c>MaxSkippedFrames</c> 共用。
  ///   取两者原值上限 64（SBI 原 64 不变；xBPI 由 32 放宽到 64，方向更保守/容忍）。
  /// </summary>
  internal const int MaxSkippedFrames = 64;
}
