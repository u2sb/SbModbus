namespace SbModbus.Tool.Frames;

/// <summary>报文行显示契约：实时槽位与历史行共用，列表、详情与复制都只依赖本接口。</summary>
public interface IFrameRow
{
  /// <summary>本地时间文本（HH:mm:ss.fff）。</summary>
  string TimeText { get; }

  /// <summary>通道显示名。</summary>
  string ChannelText { get; }

  /// <summary>方向文本（TX / RX / INFO）。</summary>
  string DirectionText { get; }

  /// <summary>字节数文本。</summary>
  string LengthText { get; }

  /// <summary>报文预览文本（十六进制或字符串，由视图的格式化器决定）。</summary>
  string PreviewText { get; }

  /// <summary>是否错误帧。</summary>
  bool IsError { get; }

  /// <summary>是否携带数据。</summary>
  bool HasData { get; }
}
