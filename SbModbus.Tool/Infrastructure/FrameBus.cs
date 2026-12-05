using System.Text;

namespace SbModbus.Tool.Infrastructure;

/// <summary>一帧收发记录（副本，可跨线程持有）。</summary>
public sealed class FrameRecord
{
  public FrameRecord(string channel, DateTime time, bool isSent, byte[] data)
  {
    Channel = channel;
    Time = time;
    IsSent = isSent;
    Data = data;
  }

  /// <summary>通道名。</summary>
  public string Channel { get; }

  /// <summary>时间。</summary>
  public DateTime Time { get; }

  /// <summary>是否发送方向。</summary>
  public bool IsSent { get; }

  /// <summary>帧数据。</summary>
  public byte[] Data { get; }

  /// <summary>方向标记。</summary>
  public string Direction => IsSent ? "TX" : "RX";

  /// <summary>时间文本。</summary>
  public string TimeString => $"{Time:HH:mm:ss.fff}";

  /// <summary>长度。</summary>
  public int Length => Data.Length;

  /// <summary>HEX 文本。</summary>
  public string HexString => FrameLog.FormatHex(Data);

  /// <summary>UTF-8 文本。</summary>
  public string TextString => Encoding.UTF8.GetString(Data);

  /// <summary>帧日志文本行：时间 通道 方向 长度 HEX。</summary>
  public string ToLogLine() => $"{Time:yyyy-MM-dd HH:mm:ss.fff}\t{Channel}\t{Direction}\t{Length}\t{HexString}";
}

/// <summary>全局帧总线：所有通道的收发帧集中发布。</summary>
public sealed class FrameBus
{
  private readonly FrameRecorder _recorder = new();

  /// <summary>单例。</summary>
  public static FrameBus Instance { get; } = new();

  /// <summary>帧到达事件（发布线程上触发，订阅方需自行切线程）。</summary>
  public event Action<FrameRecord>? FrameArrived;

  /// <summary>发布一帧。</summary>
  public void Publish(string channel, bool isSent, ReadOnlySpan<byte> data)
  {
    if (data.IsEmpty)
    {
      return;
    }

    var bytes = data.ToArray();
    var record = new FrameRecord(channel, DateTime.Now, isSent, bytes);
    _recorder.Write(channel, bytes, isSent);

    try
    {
      FrameArrived?.Invoke(record);
    }
    catch
    {
      // 订阅方异常不影响其它订阅者与收发链路
    }
  }
}
