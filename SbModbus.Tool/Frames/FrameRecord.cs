namespace SbModbus.Tool.Frames;

/// <summary>帧方向。</summary>
public enum FrameDirection : byte
{
  /// <summary>发送。</summary>
  Tx = 0,

  /// <summary>接收。</summary>
  Rx = 1,

  /// <summary>应用事件（超时、异常、状态）。</summary>
  Info = 2
}

/// <summary>帧标志。</summary>
[Flags]
public enum FrameFlags : byte
{
  /// <summary>无。</summary>
  None = 0,

  /// <summary>CRC 校验失败。</summary>
  CrcError = 1,

  /// <summary>协议异常响应。</summary>
  Exception = 2,

  /// <summary>超出单帧上限被截断。</summary>
  Truncated = 4
}

/// <summary>一帧的元数据；payload 存放在 <see cref="FrameArena" />。</summary>
public readonly struct FrameRecord
{
  /// <summary>全局序号。</summary>
  public long Sequence { get; init; }

  /// <summary>发布时刻的 Stopwatch 时间戳。</summary>
  public long TimestampTicks { get; init; }

  /// <summary>payload 在 arena 中的绝对结束位置。</summary>
  public long PayloadEnd { get; init; }

  /// <summary>payload 字节数。</summary>
  public int Length { get; init; }

  /// <summary>通道键（0 表示应用事件）。</summary>
  public ushort ChannelKey { get; init; }

  /// <summary>方向。</summary>
  public FrameDirection Direction { get; init; }

  /// <summary>标志。</summary>
  public FrameFlags Flags { get; init; }
}
