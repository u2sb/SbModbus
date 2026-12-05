using SbModbus.Compatibility;

namespace SbModbus.Protocol;

/// <summary>协议异常公共诊断面。</summary>
/// <remarks>
///   不引入统一异常基类：各协议异常类型独立，调用方可精确捕获（如 <c>catch (SbiException)</c>）。
///   <see cref="RawFrame" /> 为出错时的原始诊断串：二进制协议为紧凑大写十六进制，文本协议为原始行文本；帧不可得时（如纯超时、连接失败）为 <c>null</c>，只在错误路径构造异常时生成。
/// </remarks>
public interface IProtocolException
{
  /// <summary>
  ///   原始帧诊断串：二进制协议为紧凑大写 hex，文本协议为原始行文本；不可得时为 <c>null</c>。
  /// </summary>
  public string? RawFrame { get; }
}
