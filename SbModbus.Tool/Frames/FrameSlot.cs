using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace SbModbus.Tool.Frames;

/// <summary>报文行：定长槽位，对象复用，只有可见行会真正格式化文本。</summary>
public sealed class FrameSlot : INotifyPropertyChanged, IFrameRow
{
  /// <summary>预览保留的字节数；文本显示需要比 HEX 更多的原始字节。</summary>
  private const int PreviewBytes = 128;

  private readonly byte[] _preview = new byte[PreviewBytes];

  private FramePreviewFormatter _previewFormatter = FramePreviewFormat.Hex;

  private int _previewLength;

  private long _sequence;

  private long _timestampTicks;

  private int _length;

  private ushort _channelKey;

  private FrameDirection _direction;

  private FrameFlags _flags;

  /// <inheritdoc />
  public event PropertyChangedEventHandler? PropertyChanged;

  /// <summary>序号；未使用时为 0。</summary>
  public long Sequence => Interlocked.Read(ref _sequence);

  /// <summary>通道键。</summary>
  public ushort ChannelKey => _channelKey;

  /// <summary>方向。</summary>
  public FrameDirection Direction => _direction;

  /// <summary>是否错误帧。</summary>
  public bool IsError => (_flags & (FrameFlags.CrcError | FrameFlags.Exception)) != 0;

  /// <summary>payload 在 arena 中的绝对结束位置。</summary>
  public long PayloadEnd { get; private set; }

  /// <summary>payload 字节数。</summary>
  public int PayloadLength => _length;

  /// <summary>本地时间文本。</summary>
  public string TimeText => _sequence == 0
    ? string.Empty
    : FrameTimestamp.ToLocal(_timestampTicks).ToString("HH:mm:ss.fff");

  /// <summary>方向文本。</summary>
  public string DirectionText => _direction switch
  {
    FrameDirection.Tx => "TX",
    FrameDirection.Rx => "RX",
    _ => "INFO"
  };

  /// <summary>长度文本。</summary>
  public string LengthText => _length.ToString();

  /// <summary>报文预览（十六进制或字符串，由格式化器决定）。</summary>
  public string PreviewText => _previewLength == 0 ? string.Empty : _previewFormatter(_preview.AsSpan(0, _previewLength));

  /// <summary>通道文本。</summary>
  public string ChannelText { get; private set; } = string.Empty;

  /// <summary>标记该槽位已被使用。</summary>
  public bool HasData => _sequence != 0;

  /// <summary>写入一帧；序号未变化时不做任何通知。</summary>
  /// <param name="record">帧。</param>
  /// <param name="channel">通道名。</param>
  /// <param name="payload">payload 的前若干字节。</param>
  public void Update(in FrameRecord record, string channel, ReadOnlySpan<byte> payload)
  {
    if (_sequence == record.Sequence)
    {
      return;
    }

    _previewLength = Math.Min(payload.Length, _preview.Length);
    payload[.._previewLength].CopyTo(_preview);

    _timestampTicks = record.TimestampTicks;
    _length = record.Length;
    _channelKey = record.ChannelKey;
    _direction = record.Direction;
    _flags = record.Flags;
    PayloadEnd = record.PayloadEnd;
    ChannelText = channel;
    Interlocked.Exchange(ref _sequence, record.Sequence);

    RaiseAll();
  }

  /// <summary>清空槽位。</summary>
  public void Clear()
  {
    if (_sequence == 0)
    {
      return;
    }

    _previewLength = 0;
    _length = 0;
    _channelKey = 0;
    _direction = FrameDirection.Info;
    _flags = FrameFlags.None;
    ChannelText = string.Empty;
    Interlocked.Exchange(ref _sequence, 0);

    RaiseAll();
  }

  /// <summary>换用预览格式化器；仅刷新预览，不重写报文数据。</summary>
  /// <param name="formatter">格式化器。</param>
  internal void UsePreviewFormatter(FramePreviewFormatter formatter)
  {
    if (ReferenceEquals(_previewFormatter, formatter))
    {
      return;
    }

    _previewFormatter = formatter;

    if (_previewLength > 0)
    {
      PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PreviewText)));
    }
  }

  private void RaiseAll()
  {
    if (PropertyChanged is not { } handler)
    {
      return;
    }

    handler(this, new PropertyChangedEventArgs(nameof(Sequence)));
    handler(this, new PropertyChangedEventArgs(nameof(ChannelText)));
    handler(this, new PropertyChangedEventArgs(nameof(Direction)));
    handler(this, new PropertyChangedEventArgs(nameof(IsError)));
    handler(this, new PropertyChangedEventArgs(nameof(TimeText)));
    handler(this, new PropertyChangedEventArgs(nameof(DirectionText)));
    handler(this, new PropertyChangedEventArgs(nameof(LengthText)));
    handler(this, new PropertyChangedEventArgs(nameof(PreviewText)));
    handler(this, new PropertyChangedEventArgs(nameof(HasData)));
  }
}

/// <summary>时间换算：Stopwatch 时间戳与本地时间互转。</summary>
internal static class FrameTimestamp
{
  private static readonly long StartTicks = Stopwatch.GetTimestamp();

  private static readonly DateTimeOffset StartTime = DateTimeOffset.Now;

  /// <summary>把时间戳换算成本地时间。</summary>
  /// <param name="timestampTicks">Stopwatch 时间戳。</param>
  /// <returns>本地时间。</returns>
  public static DateTimeOffset ToLocal(long timestampTicks) =>
    StartTime.AddSeconds((timestampTicks - StartTicks) / (double)Stopwatch.Frequency);
}
