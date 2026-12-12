using System.Globalization;
using System.Text;

namespace SbModbus.Tool.Frames;

/// <summary>历史帧读取结果。</summary>
/// <param name="Rows">按时间升序的行（最多请求条数，保留最新的尾部）。</param>
/// <param name="FileCount">参与读取的文件数。</param>
/// <param name="SkippedLines">无法解析而跳过的行数。</param>
public readonly record struct FrameHistoryLoadResult(IReadOnlyList<FrameHistoryRow> Rows, int FileCount, long SkippedLines);

/// <summary>帧日志文件：按连接分文件写入与读取。</summary>
/// <remarks>
///   目录由构造参数指定（应用为 <c>/Logs/Frames</c> 的系统绝对路径）。
///   一行一帧、TAB 分隔：<c>yyyy-MM-dd HH:mm:ss.fff\t通道名\tTX|RX\t长度\tHEX</c>；
///   文件名 <c>{净化通道名}-{连接标识}-{yyyyMMdd}-{index:D3}.log</c>，连接标识取档案 Id 前 8 位（打开时才分配的运行时通道键不稳定，不能用于跨会话的历史文件）。
///   读取对坏行、空行、被占用文件容错：坏行跳过、占用文件跳过，不抛给调用方。
/// </remarks>
public sealed class FrameHistoryStore
{
  /// <summary>日志文件扩展名。</summary>
  private const string Extension = ".log";

  /// <summary>单行 HEX 允许的最大 payload 字节数（防坏行撑爆内存）。</summary>
  private const int MaxPayloadBytes = 64 * 1024;

  private readonly string _rootDirectory;

  private readonly int _retentionDays;

  /// <summary>创建历史帧存储。</summary>
  /// <param name="rootDirectory">帧日志根目录（系统绝对路径）。</param>
  /// <param name="retentionDays">保留天数（至少 1 天）。</param>
  public FrameHistoryStore(string rootDirectory, int retentionDays)
  {
    _rootDirectory = rootDirectory;
    _retentionDays = Math.Max(1, retentionDays);
  }

  /// <summary>帧日志根目录（系统绝对路径）。</summary>
  public string RootDirectory => _rootDirectory;

  /// <summary>保留天数。</summary>
  public int RetentionDays => _retentionDays;

  /// <summary>连接在文件名中的稳定标识：档案 Id 前 8 位十六进制。</summary>
  /// <param name="profileId">通道档案标识。</param>
  /// <returns>8 位小写十六进制。</returns>
  public static string BuildToken(Guid profileId) => profileId.ToString("N")[..8];

  /// <summary>构造文件前缀：净化后的通道名 + 连接标识（连接名可重名/改名，标识保证唯一）。</summary>
  /// <param name="channelName">通道显示名。</param>
  /// <param name="profileId">通道档案标识；为空表示无法归属连接（合成帧等）。</param>
  /// <returns>文件名前缀（不含日期与序号）。</returns>
  public static string BuildFilePrefix(string channelName, Guid? profileId)
  {
    var name = SanitizeFileName(channelName);
    return profileId is { } id ? $"{name}-{BuildToken(id)}" : name;
  }

  /// <summary>构造滚动文件名。</summary>
  /// <param name="prefix">文件前缀。</param>
  /// <param name="date">日期（按日滚动）。</param>
  /// <param name="index">同日大小滚动序号。</param>
  /// <returns>文件名（不含目录）。</returns>
  public static string BuildFileName(string prefix, DateTime date, int index) =>
    $"{prefix}-{date:yyyyMMdd}-{index:D3}{Extension}";

  /// <summary>读取历史帧。</summary>
  /// <param name="profileId">连接档案标识；<see langword="null" /> 表示全部连接。</param>
  /// <param name="maxRows">最多返回行数（保留最新）。</param>
  /// <returns>读取结果；目录不存在或没有匹配文件时返回空结果。</returns>
  public FrameHistoryLoadResult Load(Guid? profileId, int maxRows)
  {
    maxRows = Math.Clamp(maxRows, 1, 100_000);
    var rows = new Queue<FrameHistoryRow>(Math.Min(maxRows, 4096));
    long skipped = 0;
    var fileCount = 0;

    if (!Directory.Exists(_rootDirectory))
    {
      return new FrameHistoryLoadResult([], 0, 0);
    }

    var token = profileId is { } id ? $"-{BuildToken(id)}-" : null;

    List<string> paths;
    try
    {
      paths = Directory.EnumerateFiles(_rootDirectory, "*" + Extension, SearchOption.TopDirectoryOnly).ToList();
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
      return new FrameHistoryLoadResult([], 0, 0);
    }

    // 只读取本版本的“按连接分文件”命名（含日期与滚动序号）；旧版单文件日志不参与历史解析。
    var candidates = new List<(string Path, DateTime Date, int Index)>();
    foreach (var path in paths)
    {
      if (token is not null && !Path.GetFileName(path).Contains(token, StringComparison.OrdinalIgnoreCase))
      {
        continue;
      }

      if (TryParseFileOrder(path, out var date, out var index))
      {
        candidates.Add((path, date, index));
      }
    }

    foreach (var item in candidates.OrderBy(candidate => candidate.Date).ThenBy(candidate => candidate.Index))
    {
      var path = item.Path;
      fileCount++;

      try
      {
        // 只读打开且允许写方继续持有：日志正在写入时也能读；仍失败则跳过该文件。
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
          FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.SequentialScan);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

        while (reader.ReadLine() is { } line)
        {
          if (line.Length == 0)
          {
            continue;
          }

          if (TryParseLine(line, out var row) && row is not null)
          {
            rows.Enqueue(row);
            while (rows.Count > maxRows)
            {
              rows.Dequeue();
            }
          }
          else
          {
            skipped++;
          }
        }
      }
      catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
      {
        // 文件被独占占用 / 读取中损坏：跳过，其余文件继续。
      }
    }

    return new FrameHistoryLoadResult(rows.ToArray(), fileCount, skipped);
  }

  /// <summary>删除超过保留天数的日志文件。</summary>
  /// <returns>删除的文件数。</returns>
  public int CleanupOldFiles()
  {
    if (!Directory.Exists(_rootDirectory))
    {
      return 0;
    }

    var cutoff = DateTime.Today.AddDays(-(_retentionDays - 1));
    var removed = 0;

    List<string> paths;
    try
    {
      paths = Directory.EnumerateFiles(_rootDirectory, "*" + Extension, SearchOption.TopDirectoryOnly).ToList();
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
      return 0;
    }

    foreach (var path in paths)
    {
      if (ParseFileOrder(path).Date >= cutoff)
      {
        continue;
      }

      try
      {
        File.Delete(path);
        removed++;
      }
      catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
      {
        // 正在写入或被占用：下个启动周期再清。
      }
    }

    return removed;
  }

  /// <summary>解析一行帧日志。</summary>
  /// <param name="line">文件行。</param>
  /// <param name="row">解析结果；失败为 <see langword="null" />。</param>
  /// <returns>解析成功返回 <see langword="true" />。</returns>
  public static bool TryParseLine(string line, out FrameHistoryRow? row)
  {
    row = null;

    // 末段 HEX 可能不含制表符，用 count=5 让最后一段吃掉剩余内容。
    var parts = line.Split('\t', 5);
    if (parts.Length < 5)
    {
      return false;
    }

    if (!DateTime.TryParseExact(parts[0], "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture,
          DateTimeStyles.None, out var timestamp))
    {
      return false;
    }

    var channel = parts[1];
    if (channel.Length == 0)
    {
      return false;
    }

    FrameDirection direction;
    switch (parts[2])
    {
      case "TX":
        direction = FrameDirection.Tx;
        break;
      case "RX":
        direction = FrameDirection.Rx;
        break;
      case "INFO":
        direction = FrameDirection.Info;
        break;
      default:
        return false;
    }

    if (!int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var declaredLength)
        || declaredLength < 0)
    {
      return false;
    }

    if (!TryParseHex(parts[4], out var payload) || payload.Length != declaredLength)
    {
      // 长度字段与 HEX 字节数不一致说明该行被截断或损坏，按坏行跳过。
      return false;
    }

    row = new FrameHistoryRow(timestamp, channel, direction, payload);
    return true;
  }

  /// <summary>解析空格分隔的十六进制文本；空文本表示零长度。</summary>
  private static bool TryParseHex(string hex, out byte[] payload)
  {
    payload = [];

    var compact = new StringBuilder(hex.Length);
    foreach (var ch in hex)
    {
      if (ch is ' ' or '\r' or '\n')
      {
        continue;
      }

      if (!Uri.IsHexDigit(ch))
      {
        return false;
      }

      compact.Append(ch);
    }

    if (compact.Length == 0)
    {
      return true;
    }

    if (compact.Length % 2 != 0 || compact.Length / 2 > MaxPayloadBytes)
    {
      return false;
    }

    try
    {
      payload = Convert.FromHexString(compact.ToString());
      return true;
    }
    catch (FormatException)
    {
      return false;
    }
  }

  /// <summary>从文件名解析排序键（日期 + 滚动序号）；不符合本版本命名时返回 false。</summary>
  private static bool TryParseFileOrder(string path, out DateTime date, out int index)
  {
    date = DateTime.MinValue;
    index = 0;

    var stem = Path.GetFileNameWithoutExtension(path);
    var parts = stem.Split('-');

    return parts.Length >= 2
           && DateTime.TryParseExact(parts[^2], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None,
             out date)
           && int.TryParse(parts[^1], NumberStyles.Integer, CultureInfo.InvariantCulture, out index);
  }

  /// <summary>从文件名解析排序键；无法解析时用最后写入时间（清理旧版单文件日志用）。</summary>
  private static (DateTime Date, int Index) ParseFileOrder(string path)
  {
    if (TryParseFileOrder(path, out var date, out var index))
    {
      return (date, index);
    }

    try
    {
      return (File.GetLastWriteTime(path), 0);
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
      return (DateTime.MinValue, 0);
    }
  }

  /// <summary>净化文件名片段：去掉路径分隔符等非法字符，空白与制表符折叠为下划线。</summary>
  private static string SanitizeFileName(string name)
  {
    if (string.IsNullOrWhiteSpace(name))
    {
      return "channel";
    }

    var builder = new StringBuilder(name.Length);
    foreach (var ch in name.Trim())
    {
      if (ch is '\t' or '\r' or '\n' or '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|')
      {
        builder.Append('_');
      }
      else
      {
        builder.Append(ch);
      }
    }

    var result = builder.ToString().Trim();
    return result.Length == 0 ? "channel" : result;
  }
}
