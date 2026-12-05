using Sb.Extensions.System.Buffers;

namespace SbModbus.Transports;

/// <summary>主消费者读取器：先 <see cref="PeekAsync" /> 查看，再 <see cref="Advance" /> 消费。</summary>
/// <remarks>
///   通过 <see cref="BaseTransport.OpenReader" /> 获取，同一传输同一时刻只允许一个；
///   <see cref="PeekAsync" /> 不移动 Head，视图只保证到下一次写入提交前，跨 <c>await</c> 保留前必须复制。
///   长时间不消费会被后续写入覆盖；释放后缓冲数据保留（不丢弃），可交给事件订阅或下一次读取继续消费。
/// </remarks>
public sealed class TransportReader : IDisposable
{
  private readonly BaseTransport _transport;
  private int _disposed;

  internal TransportReader(BaseTransport transport)
  {
    _transport = transport;
  }

  /// <summary>当前接收缓冲中未消费的字节数。</summary>
  public int BufferedBytes => _transport.BufferedBytes;

  /// <summary>查看从 Head 起最多 <paramref name="maxBytes" /> 字节的窗口；无数据时等待新数据。</summary>
  /// <param name="maxBytes">窗口上限（正数）；返回值可能短于该值。</param>
  /// <param name="ct">取消令牌；传输释放时抛 <see cref="ObjectDisposedException" />。</param>
  /// <returns>当前可读窗口，最多两段。</returns>
  public ValueTask<RingBufferMemory<byte>> PeekAsync(int maxBytes, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    return _transport.PeekForReaderAsync(maxBytes, ct);
  }

  /// <summary>等待下一次数据提交、取消或传输释放；不移动 Head。</summary>
  /// <param name="ct">取消令牌；传输释放时抛 <see cref="ObjectDisposedException" />。</param>
  /// <returns>等待任务。</returns>
  /// <remarks>
  ///   用于 Peek 到的残帧不足以组成完整帧时等待后续数据，避免在同一窗口上反复 Peek 空转。
  ///   语义是“等下一次提交”：若调用前已有提交而唤醒信号尚未被消费，本方法立即完成；
  ///   因此返回后应重新 <see cref="PeekAsync" /> 判断，确认窗口仍未增长时再等待。
  /// </remarks>
  public ValueTask WaitForDataAsync(CancellationToken ct = default)
  {
    ThrowIfDisposed();
    return _transport.WaitForDataArrivalAsync(ct);
  }

  /// <summary>消费字节：推进 Head，超过当前可读长度时自动截断。</summary>
  /// <param name="consumed">已消费字节数。</param>
  public void Advance(int consumed)
  {
    ThrowIfDisposed();
    _transport.AdvanceReader(consumed);
  }

  /// <inheritdoc />
  public void Dispose()
  {
    if (Interlocked.Exchange(ref _disposed, 1) == 0)
    {
      _transport.ReleaseReader();
    }
  }

  private void ThrowIfDisposed()
  {
    if (Volatile.Read(ref _disposed) != 0)
    {
      throw new ObjectDisposedException(nameof(TransportReader));
    }
  }
}
