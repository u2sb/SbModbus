using System.Threading.Channels;

namespace SbModbus.Tool.Frames;

/// <summary>帧订阅：一条有界通道，满时丢新帧并计数。</summary>
public sealed class FrameSubscription : IDisposable
{
  private readonly Channel<FrameRecord> _channel;

  private long _dropped;

  private bool _disposed;

  internal FrameSubscription(string name, int capacity)
  {
    Name = name;

    _channel = Channel.CreateBounded<FrameRecord>(new BoundedChannelOptions(capacity)
    {
      // 用 Wait 而非 DropWrite：当前运行时 DropWrite 的 TryWrite 满时也返回 true，
      // 只有用 Wait 才能让 Offer 通过返回值感知满并计数
      FullMode = BoundedChannelFullMode.Wait,
      SingleReader = false,
      SingleWriter = false
    });
  }

  /// <summary>订阅名（用于诊断）。</summary>
  public string Name { get; }

  /// <summary>通道读取端。</summary>
  public ChannelReader<FrameRecord> Reader => _channel.Reader;

  /// <summary>因通道满而丢弃的帧数。</summary>
  public long Dropped => Interlocked.Read(ref _dropped);

  /// <inheritdoc />
  public void Dispose()
  {
    if (_disposed)
    {
      return;
    }

    _disposed = true;
    _channel.Writer.TryComplete();
  }

  internal void Offer(in FrameRecord record)
  {
    if (!_channel.Writer.TryWrite(record))
    {
      Interlocked.Increment(ref _dropped);
    }
  }
}
