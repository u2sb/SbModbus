using System.Buffers;
using SbModbus.Transports.Utils.Checks;

using SbModbus.Compatibility;

namespace SbModbus.Transports.Utils;

/// <summary>
///   硬件库内部的 <see cref="byte" /> 数组池，使用专用实例避免与
///   <see cref="ArrayPool{T}.Shared" /> 竞争。
/// </summary>
internal static class HwArrayPool
{
  private static readonly ArrayPool<byte> _pool = ArrayPool<byte>.Create();

  public static byte[] Rent(int minimumLength) => minimumLength <= 0 ? [] : _pool.Rent(minimumLength);

  public static void Return(byte[]? array)
  {
    if (array is not null && array.Length > 0)
    {
      _pool.Return(array);
    }
  }
}

/// <summary>
///   池化的 <see cref="IBufferWriter{T}" /> 实现，使用专用数组池避免与 Shared 池竞争。
///   Dispose 时自动归还数组到池。
/// </summary>
public sealed class PooledBufferWriter(int minimumLength = 1024) : IBufferWriter<byte>, IDisposable
{
  /// <summary>
  ///   已写入的数据（只读内存视图）。
  /// </summary>
  public ReadOnlyMemory<byte> WrittenMemory => RawBuffer.AsMemory(0, WrittenCount);

  /// <summary>
  ///   已写入的数据（只读 Span 视图）。
  /// </summary>
  public ReadOnlySpan<byte> WrittenSpan => RawBuffer.AsSpan(0, WrittenCount);

  /// <summary>
  ///   已写入的字节数。
  /// </summary>
  public int WrittenCount { get; private set; }

  /// <summary>
  ///   底层原始缓冲区（来自数组池）。
  /// </summary>
  public byte[] RawBuffer { get; private set; } = HwArrayPool.Rent(minimumLength);

  /// <summary>推进已写入字节数。</summary>
  /// <param name="count">写入的字节数。</param>
  public void Advance(int count) => WrittenCount += count;

  /// <summary>获取一段可写内存，容量至少为 <paramref name="sizeHint" />。</summary>
  /// <param name="sizeHint">期望的最小容量。</param>
  /// <returns>可写内存。</returns>
  public Memory<byte> GetMemory(int sizeHint = 0)
  {
    EnsureCapacity(sizeHint);
    return RawBuffer.AsMemory(WrittenCount);
  }

  /// <summary>获取一段可写 Span，容量至少为 <paramref name="sizeHint" />。</summary>
  /// <param name="sizeHint">期望的最小容量。</param>
  /// <returns>可写 Span。</returns>
  public Span<byte> GetSpan(int sizeHint = 0)
  {
    EnsureCapacity(sizeHint);
    return RawBuffer.AsSpan(WrittenCount);
  }

  /// <summary>
  ///   归还底层缓冲区到数组池。
  /// </summary>
  public void Dispose()
  {
    if (RawBuffer != null!)
    {
      HwArrayPool.Return(RawBuffer);
      RawBuffer = null!;
    }
  }

  /// <summary>
  ///   计算已写入数据的 CRC16 校验并追加到缓冲区末尾（低字节在前）。
  /// </summary>
  public void WriteCrc16()
  {
    var crc = ModbusCrc16.CalculateCrc16(WrittenSpan);
    var crcBytes = GetSpan(2);
    crcBytes[0] = (byte)crc;
    crcBytes[1] = (byte)(crc >> 8);
    Advance(2);
  }

  private void EnsureCapacity(int sizeHint)
  {
    var required = WrittenCount + Math.Max(sizeHint, 1);
    if (required <= RawBuffer.Length)
    {
      return;
    }

    var newSize = Math.Max(RawBuffer.Length * 2, required);
    var newBuffer = HwArrayPool.Rent(newSize);
    RawBuffer.AsSpan(0, WrittenCount).CopyTo(newBuffer);
    HwArrayPool.Return(RawBuffer);
    RawBuffer = newBuffer;
  }
}
