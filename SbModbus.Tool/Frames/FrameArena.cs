namespace SbModbus.Tool.Frames;

/// <summary>
///   帧 payload 的共享环形区：发布时写入一次，视图与落盘按绝对位置回读。
/// </summary>
/// <remarks>
///   容量向上取 2 的幂，写满后覆盖最旧数据。回读方必须先用 <see cref="Contains" /> 判断 payload
///   是否已被覆盖，判定依据是"距离当前写位置不超过一圈"。
/// </remarks>
public sealed class FrameArena
{
  private readonly byte[] _buffer;

  private readonly int _mask;

  private readonly Lock _writeLock = new();

  private long _written;

  /// <summary>创建环形区。</summary>
  /// <param name="bytes">期望容量（字节），向上取 2 的幂。</param>
  public FrameArena(int bytes)
  {
    var size = 1024;
    while (size < bytes)
    {
      size <<= 1;
    }

    _buffer = new byte[size];
    _mask = size - 1;
  }

  /// <summary>容量（字节）。</summary>
  public int Capacity => _buffer.Length;

  /// <summary>已写入的总字节数（含被覆盖部分）。</summary>
  public long Written => Interlocked.Read(ref _written);

  /// <summary>写入一段 payload。</summary>
  /// <param name="payload">数据；超出容量时只保留尾部。</param>
  /// <returns>写入后的绝对结束位置。</returns>
  public long Write(ReadOnlySpan<byte> payload)
  {
    lock (_writeLock)
    {
      var position = _written;

      if (payload.Length > _buffer.Length)
      {
        payload = payload[^_buffer.Length..];
      }

      var start = (int)(position & _mask);
      var first = Math.Min(payload.Length, _buffer.Length - start);
      payload[..first].CopyTo(_buffer.AsSpan(start));
      payload[first..].CopyTo(_buffer);

      _written = position + payload.Length;
      return _written;
    }
  }

  /// <summary>判断 payload 是否仍在缓冲区内。</summary>
  /// <param name="end">绝对结束位置。</param>
  /// <param name="length">长度。</param>
  /// <returns>仍然有效返回 <see langword="true" />。</returns>
  public bool Contains(long end, int length)
  {
    if (length <= 0)
    {
      return end >= 0;
    }

    var written = Interlocked.Read(ref _written);
    return end >= length && end <= written && written - end <= _buffer.Length - length;
  }

  /// <summary>把 payload 复制到目标缓冲。</summary>
  /// <param name="end">绝对结束位置。</param>
  /// <param name="length">长度。</param>
  /// <param name="destination">目标缓冲，长度必须不小于 <paramref name="length" />。</param>
  /// <returns>复制成功返回 <see langword="true" />。</returns>
  public bool TryCopy(long end, int length, Span<byte> destination)
  {
    if (!Contains(end, length) || destination.Length < length)
    {
      return false;
    }

    var start = end - length;
    var index = (int)(start & _mask);
    var first = Math.Min(length, _buffer.Length - index);
    _buffer.AsSpan(index, first).CopyTo(destination);
    _buffer.AsSpan(0, length - first).CopyTo(destination[first..]);
    return true;
  }
}
