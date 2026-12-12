using System.Diagnostics;
using SbModbus.Tool.Configuration;

namespace SbModbus.Tool.Frames;

/// <summary>报文总线：把一次收发写入共享区，并分发给所有订阅。</summary>
/// <remarks>
///   发布路径只做一次 memcpy 与若干次无锁 <c>TryWrite</c>，不会等待 UI 或磁盘。
///   订阅是独立的，视图与落盘互不影响；某个订阅跟不上时丢自己的帧。
/// </remarks>
public sealed class FrameBus
{
  private readonly FrameArena _arena;

  private readonly FrameOptions _options;

  private readonly Lock _publishLock = new();

  private FrameSubscription[] _subscriptions = [];

  private long _sequence;

  private long _published;

  /// <summary>创建报文总线。</summary>
  /// <param name="options">报文配置。</param>
  public FrameBus(FrameOptions options)
  {
    _options = options;
    _arena = new FrameArena(options.ArenaBytes);
  }

  /// <summary>payload 缓冲区。</summary>
  public FrameArena Arena => _arena;

  /// <summary>已发布帧数。</summary>
  public long Published => Interlocked.Read(ref _published);

  /// <summary>创建订阅。</summary>
  /// <param name="name">订阅名。</param>
  /// <param name="capacity">通道容量。</param>
  /// <returns>订阅实例；释放即取消订阅。</returns>
  public FrameSubscription Subscribe(string name, int capacity)
  {
    var subscription = new FrameSubscription(name, Math.Clamp(capacity, 64, 1 << 20));
    var current = _subscriptions;

    lock (_publishLock)
    {
      var next = new FrameSubscription[current.Length + 1];
      current.CopyTo(next, 0);
      next[^1] = subscription;
      Volatile.Write(ref _subscriptions, next);
    }

    return subscription;
  }

  /// <summary>发布一帧。</summary>
  /// <param name="payload">payload；超过单帧上限时截断。</param>
  /// <param name="direction">方向。</param>
  /// <param name="channelKey">通道键。</param>
  /// <param name="flags">标志。</param>
  public void Publish(ReadOnlySpan<byte> payload, FrameDirection direction, ushort channelKey,
    FrameFlags flags = FrameFlags.None)
  {
    if (!_options.Capture)
    {
      return;
    }

    var limit = _options.MaxFrameBytes;
    if (payload.Length > limit)
    {
      payload = payload[..limit];
      flags |= FrameFlags.Truncated;
    }

    var end = _arena.Write(payload);
    var record = new FrameRecord
    {
      Sequence = Interlocked.Increment(ref _sequence),
      TimestampTicks = Stopwatch.GetTimestamp(),
      PayloadEnd = end,
      Length = payload.Length,
      ChannelKey = channelKey,
      Direction = direction,
      Flags = flags
    };

    var subscriptions = Volatile.Read(ref _subscriptions);
    foreach (var subscription in subscriptions)
    {
      subscription.Offer(record);
    }

    Interlocked.Increment(ref _published);
  }
}
