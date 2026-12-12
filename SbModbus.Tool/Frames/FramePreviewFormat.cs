using System.Text;

namespace SbModbus.Tool.Frames;

/// <summary>把 payload 的前若干字节格式化成一行预览文本。</summary>
/// <param name="data">payload 字节。</param>
/// <returns>预览文本。</returns>
public delegate string FramePreviewFormatter(ReadOnlySpan<byte> data);

/// <summary>报文预览格式：十六进制，或按指定编码解码的字符串。</summary>
public static class FramePreviewFormat
{
  /// <summary>格式化为大写十六进制，字节间以空格分隔。</summary>
  /// <param name="data">数据。</param>
  /// <returns>十六进制文本。</returns>
  public static string Hex(ReadOnlySpan<byte> data)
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

  /// <summary>创建字符串格式化器。</summary>
  /// <param name="encoding">解码使用的编码。</param>
  /// <returns>预览格式化器。</returns>
  public static FramePreviewFormatter Text(Encoding encoding) => data => Decode(encoding, data);

  /// <summary>按编码解码，并把控制字符转成可见文本，保证长文本只占一行。</summary>
  /// <param name="encoding">解码使用的编码。</param>
  /// <param name="data">数据。</param>
  /// <returns>字符串文本。</returns>
  public static string Decode(Encoding encoding, ReadOnlySpan<byte> data)
  {
    if (data.IsEmpty)
    {
      return string.Empty;
    }

    var text = encoding.GetString(data);
    var builder = new StringBuilder(text.Length);

    foreach (var value in text)
    {
      switch (value)
      {
        case '\r':
          builder.Append("\\r");
          break;

        case '\n':
          builder.Append("\\n");
          break;

        case '\t':
          builder.Append("\\t");
          break;

        default:
          // 换行会让一条报文撑成多行，其他控制字符同样没有可见字形，统一用点占位。
          builder.Append(char.IsControl(value) ? '.' : value);
          break;
      }
    }

    return builder.ToString();
  }
}
