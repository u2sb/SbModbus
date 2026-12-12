using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace SbModbus.Tool.Frames;

/// <summary>合成帧源：把指定数量的帧在持续时间内灌入总线，用于吞吐与 UI 刷新验证。</summary>
/// <param name="bus">报文总线。</param>
public sealed class SyntheticFrameSource(FrameBus bus)
{
  /// <summary>模拟的通道数。</summary>
  private const int ChannelCount = 4;

  private readonly byte[] _payload = new byte[64];

  /// <summary>运行一轮。</summary>
  /// <param name="count">要发布的总帧数。</param>
  /// <param name="duration">持续时间；零或负数时立即发完。</param>
  /// <param name="parallelism">并发发布协程数（1-16）。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>实际发布的帧数。</returns>
  public async Task<long> RunAsync(int count, TimeSpan duration, int parallelism, CancellationToken ct = default)
  {
    count = Math.Max(0, count);
    parallelism = Math.Clamp(parallelism, 1, 16);

    for (var i = 0; i < _payload.Length; i++)
    {
      _payload[i] = (byte)(i + 1);
    }

    if (count == 0)
    {
      return 0;
    }

    var workers = Math.Min(parallelism, count);
    var startTimestamp = Stopwatch.GetTimestamp();

    // 按 workers 等分帧数，各协程按时间进度推进自己的区间，总量不受调度影响。
    var tasks = new Task<long>[workers];
    var offset = 0L;
    for (var w = 0; w < workers; w++)
    {
      var own = count / workers + (w < count % workers ? 1 : 0);
      tasks[w] = RunRangeAsync(offset, own, startTimestamp, duration, ct);
      offset += own;
    }

    await Task.WhenAll(tasks).ConfigureAwait(false);

    long sent = 0;
    foreach (var task in tasks)
    {
      sent += task.Result;
    }

    return sent;
  }

  /// <summary>在时间进度内发布一段连续帧；提前到达取消时只返回已完成部分。</summary>
  /// <param name="startIndex">帧序号起点（决定 payload 与通道分布）。</param>
  /// <param name="count">本区间帧数。</param>
  /// <param name="startTimestamp">本轮起始的 Stopwatch 时间戳。</param>
  /// <param name="duration">持续时间。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>实际发布的帧数。</returns>
  private async Task<long> RunRangeAsync(long startIndex, long count, long startTimestamp, TimeSpan duration,
    CancellationToken ct)
  {
    long sent = 0;

    while (sent < count && !ct.IsCancellationRequested)
    {
      var progress = duration <= TimeSpan.Zero
        ? 1.0
        : Math.Min(1.0, (Stopwatch.GetTimestamp() - startTimestamp) / (double)duration.Ticks);
      var expected = (long)Math.Ceiling(progress * count);

      while (sent < expected)
      {
        PublishFrame(startIndex + sent);
        sent++;
      }

      if (sent >= count)
      {
        break;
      }

      try
      {
        await Task.Delay(1, ct).ConfigureAwait(false);
      }
      catch (OperationCanceledException)
      {
        break;
      }
    }

    return sent;
  }

  /// <summary>发布一帧；payload 首两字节带帧序号，通道与方向按序号轮转。</summary>
  /// <param name="index">帧序号。</param>
  private void PublishFrame(long index)
  {
    _payload[0] = (byte)(index & 0xFF);
    _payload[1] = (byte)((index >> 8) & 0xFF);
    var key = (ushort)(9001 + index % ChannelCount);
    bus.Publish(_payload, index % 2 == 0 ? FrameDirection.Tx : FrameDirection.Rx, key);
  }
}

/// <summary>报文导出：把视图中的帧写成可读文本。</summary>
public static class FrameExporter
{
  /// <summary>导出当前视图。</summary>
  /// <param name="view">视图。</param>
  /// <param name="writer">文本写入。</param>
  /// <param name="channelName">通道名解析。</param>
  /// <returns>导出的行数。</returns>
  public static int ExportText(FrameView view, TextWriter writer, Func<ushort, string> channelName)
  {
    var slots = view.Slots
      .Where(slot => slot.HasData)
      .OrderBy(slot => slot.Sequence)
      .ToArray();

    var buffer = new byte[4096];
    var count = 0;

    foreach (var slot in slots)
    {
      var length = Math.Min(slot.PayloadLength, buffer.Length);
      if (!view.TryCopyPayload(slot, buffer.AsSpan(0, length)))
      {
        continue;
      }

      writer.Write(slot.TimeText);
      writer.Write(" [");
      writer.Write(slot.DirectionText);
      writer.Write("] [");
      writer.Write(channelName(slot.ChannelKey));
      writer.Write("] L=");
      writer.Write(slot.PayloadLength.ToString(CultureInfo.InvariantCulture));
      writer.Write(' ');
      writer.WriteLine(FormatHex(buffer.AsSpan(0, length)));

      count++;
    }

    return count;
  }

  /// <summary>把字节格式化为大写十六进制，空格分隔。</summary>
  /// <param name="data">数据。</param>
  /// <returns>文本。</returns>
  public static string FormatHex(ReadOnlySpan<byte> data)
  {
    if (data.IsEmpty)
    {
      return string.Empty;
    }

    var builder = new StringBuilder(data.Length * 3 - 1);
    for (var i = 0; i < data.Length; i++)
    {
      if (i > 0)
      {
        builder.Append(' ');
      }

      builder.Append(data[i].ToString("X2"));
    }

    return builder.ToString();
  }
}
