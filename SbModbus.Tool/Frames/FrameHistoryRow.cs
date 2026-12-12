using System.ComponentModel;
using System.Globalization;

namespace SbModbus.Tool.Frames;

/// <summary>历史帧行：来自帧日志文件，payload 内联保存，不依赖运行时环形区。</summary>
/// <remarks>日志行只有时间/通道/方向/长度/HEX，没有错误标志，故 <see cref="IsError" /> 恒为 false。</remarks>
public sealed class FrameHistoryRow : IFrameRow, INotifyPropertyChanged
{
  /// <summary>预览显示的字节数上限。</summary>
  private const int PreviewBytes = 24;

  private FramePreviewFormatter _previewFormatter = FramePreviewFormat.Hex;

  /// <summary>创建历史行。</summary>
  /// <param name="timestamp">本地时间。</param>
  /// <param name="channel">通道显示名。</param>
  /// <param name="direction">方向。</param>
  /// <param name="payload">完整 payload。</param>
  public FrameHistoryRow(DateTime timestamp, string channel, FrameDirection direction, byte[] payload)
  {
    Timestamp = timestamp;
    ChannelText = channel;
    Direction = direction;
    Payload = payload;
  }

  /// <inheritdoc />
  public event PropertyChangedEventHandler? PropertyChanged;

  /// <summary>本地时间。</summary>
  public DateTime Timestamp { get; }

  /// <summary>方向。</summary>
  public FrameDirection Direction { get; }

  /// <summary>完整 payload。</summary>
  public byte[] Payload { get; }

  /// <summary>完整 HEX（大写、空格分隔）。</summary>
  public string Hex => FormatHex(Payload);

  /// <inheritdoc />
  public string TimeText => Timestamp.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);

  /// <inheritdoc />
  public string ChannelText { get; }

  /// <inheritdoc />
  public string DirectionText => Direction switch
  {
    FrameDirection.Tx => "TX",
    FrameDirection.Rx => "RX",
    _ => "INFO"
  };

  /// <inheritdoc />
  public string LengthText => Payload.Length.ToString(CultureInfo.InvariantCulture);

  /// <inheritdoc />
  public string PreviewText => Payload.Length == 0
    ? string.Empty
    : _previewFormatter(Payload.AsSpan(0, Math.Min(Payload.Length, PreviewBytes)));

  /// <inheritdoc />
  public bool IsError => false;

  /// <inheritdoc />
  public bool HasData => true;

  /// <summary>换用预览格式化器；只刷新预览，不重写数据。</summary>
  /// <param name="formatter">格式化器。</param>
  internal void UsePreviewFormatter(FramePreviewFormatter formatter)
  {
    if (ReferenceEquals(_previewFormatter, formatter))
    {
      return;
    }

    _previewFormatter = formatter;
    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PreviewText)));
  }

  /// <summary>把字节格式化为大写十六进制，空格分隔。</summary>
  /// <param name="data">数据。</param>
  /// <returns>十六进制文本。</returns>
  public static string FormatHex(ReadOnlySpan<byte> data)
  {
    if (data.IsEmpty)
    {
      return string.Empty;
    }

    return string.Create(data.Length * 3 - 1, data.ToArray(), static (span, bytes) =>
    {
      const string digits = "0123456789ABCDEF";
      var index = 0;

      for (var i = 0; i < bytes.Length; i++)
      {
        if (i > 0)
        {
          span[index++] = ' ';
        }

        span[index++] = digits[bytes[i] >> 4];
        span[index++] = digits[bytes[i] & 0x0F];
      }
    });
  }
}
