using System.Text;

namespace SbModbus.Tool.Infrastructure;

/// <summary>帧日志行：一次收或发。</summary>
public sealed class FrameLog
{
  public FrameLog(byte[] content, bool isSent, DateTime? time = null)
  {
    Time = time ?? DateTime.Now;
    Content = content;
    IsSent = isSent;
  }

  /// <summary>接收时间。</summary>
  public DateTime Time { get; }

  /// <summary>帧内容。</summary>
  public byte[] Content { get; }

  /// <summary>是否为发送方向（true = TX，false = RX）。</summary>
  public bool IsSent { get; }

  /// <summary>方向标记。</summary>
  public string Direction => IsSent ? "TX" : "RX";

  /// <summary>时间戳文本。</summary>
  public string TimeString => $"{Time:HH:mm:ss.fff}";

  /// <summary>HEX 文本（空格分隔的大写字节）。</summary>
  public string HexString => FormatHex(Content);

  /// <summary>UTF-8 文本。</summary>
  public string TextString => Encoding.UTF8.GetString(Content);

  /// <summary>把字节序列格式化为空格分隔的大写 HEX。</summary>
  public static string FormatHex(ReadOnlySpan<byte> data)
  {
    if (data.IsEmpty)
    {
      return string.Empty;
    }

    Span<char> chars = data.Length * 3 - 1 <= 1024
      ? stackalloc char[data.Length * 3 - 1]
      : new char[data.Length * 3 - 1];

    for (var i = 0; i < data.Length; i++)
    {
      if (i > 0)
      {
        chars[i * 3 - 1] = ' ';
      }

      data[i].TryFormat(chars[(i * 3)..], out _, "X2");
    }

    return new string(chars);
  }
}

/// <summary>帧记录器：把收发帧追加写入日志文件（logs/frame-yyyyMMdd.log）。</summary>
public sealed class FrameRecorder : IDisposable
{
  private readonly Lock _gate = new();
  private StreamWriter? _writer;
  private DateTime _writerDate;

  /// <summary>日志目录。</summary>
  public static string LogDirPath => Path.Combine(AppContext.BaseDirectory, "logs");

  /// <summary>记录一帧（无通道名）。</summary>
  public void Write(byte[] content, bool isSent) => Write("-", content, isSent);

  /// <summary>记录一帧（带通道名）。</summary>
  public void Write(string channel, byte[] content, bool isSent)
  {
    try
    {
      lock (_gate)
      {
        var now = DateTime.Now;
        if (_writer is null || _writerDate != now.Date)
        {
          _writer?.Dispose();
          Directory.CreateDirectory(LogDirPath);
          _writer = new StreamWriter(
            Path.Combine(LogDirPath, $"frame-{now:yyyyMMdd}.log"), append: true, Encoding.UTF8);
          _writerDate = now.Date;
        }

        _writer.WriteLine(
          $"{now:yyyy-MM-dd HH:mm:ss.fff}\t{channel}\t{(isSent ? "TX" : "RX")}\t{content.Length}\t{FrameLog.FormatHex(content)}");
        _writer.Flush();
      }
    }
    catch
    {
      // 落盘失败不影响运行
    }
  }

  public void Dispose()
  {
    lock (_gate)
    {
      _writer?.Dispose();
      _writer = null;
    }
  }
}
