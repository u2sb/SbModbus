using Sb.Extensions.System.Buffers;

namespace SbModbus.Transports.Buffers;

/// <summary>字节环形缓冲：<see cref="SpscRingBuffer{T}" /> 的字节默认容量别名。</summary>
/// <remarks>状态机、覆盖、回绕、视图全部由基类承担；读写直接用基类的 Span/Memory 与 TryCommit/TryPeek 接口。</remarks>
public sealed class SpscByteRingBuffer : SpscRingBuffer<byte>
{
  /// <summary>默认容量（64KB）。</summary>
  public const int DefaultCapacity = 64 * 1024;

  /// <summary>创建字节环。</summary>
  /// <param name="capacity">请求容量，向上取整到 2 的幂，最小 8。</param>
  public SpscByteRingBuffer(int capacity = DefaultCapacity) : base(capacity)
  {
  }
}
