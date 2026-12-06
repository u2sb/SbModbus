using System.Buffers;
using System.Collections.Concurrent;
using System.Threading.Channels;
using Sb.Extensions.System.Buffers;
using SbModbus.Transports;
using SbModbus.Transports.Utils;

using SbModbus.Compatibility;

namespace SbModbus.Protocol.Modbus;

/// <summary>
///   Modbus 帧路由器：在传输接收环的只读窗口上解析完整帧，并按 UnitId 路由到已注册的 Channel，统一 TCP / UDP / 串口服务器的帧处理逻辑。
///   调用方（主动读取循环）用 <see cref="RingBufferMemory{T}" /> 视图调用本类，再按返回的消费字节数推进 Head；
///   未注册任何站号时既不解析也不返回消费量，字节原样留在环里，注册后从当前 Head 无缝续接。
/// </summary>
public static class ModbusFrameRouter
{
  /// <summary>
  ///   在连续窗口上解析完整帧，并按 <see cref="ModbusFrameMessage.UnitId" /> 路由到对应的 ChannelWriter。
  /// </summary>
  /// <param name="transport">触发路由的传输会话（写入 <see cref="ModbusFrameMessage.Session" /> 供响应路由）。</param>
  /// <param name="data">从接收环 Head 起的只读窗口（最多两段）。</param>
  /// <param name="parser">帧解析委托（TCP 或 RTU）。</param>
  /// <param name="stationWriters">站号到帧 Channel Writer 的映射。</param>
  /// <returns>已解析消费的字节数；未注册站号、解析条件不足或数据为残帧时为 0，调用方据此决定是否推进 Head。</returns>
  /// <remarks>
  ///   已消费的字节由调用方通过 <c>Advance</c> 提交；数据不足的残帧不消费，保留在环里等待下一批数据；
  ///   格式错误的坏帧（如 CRC 校验失败）会被跳过，其后的完整帧继续解析。
  /// </remarks>
  public static int Route(ITransport transport, in RingBufferMemory<byte> data,
    TryParseFrameDelegate parser, ConcurrentDictionary<byte, ChannelWriter<ModbusFrameMessage>> stationWriters)
  {
    // 站号 Channel 只在协议 Server Start/Running 时注册；未注册任何站号即视为 Server 未启动：
    // 不解析、不消费，原样保留该批字节，避免用错误或默认解析器按帧消费而破坏传输字节流结构。
    if (parser is null || stationWriters.IsEmpty || data.IsEmpty)
    {
      return 0;
    }

    // 常用解析器有零拷贝多段版本；自定义解析器退回连续窗口解析（必要时池化拉平一次）。
    var sequenceParser = Protocol.Modbus.FrameParser.GetSequenceParser(parser);
    if (sequenceParser is not null)
    {
      return Route(transport, data, sequenceParser, stationWriters);
    }

    if (data.Second.IsEmpty)
    {
      return ParseSpanLoop(transport, data.First.Span, parser, stationWriters);
    }

    var rented = HwArrayPool.Rent(data.Length);
    try
    {
      CopyWindow(data, rented);
      return ParseSpanLoop(transport, rented.AsSpan(0, data.Length), parser, stationWriters);
    }
    finally
    {
      HwArrayPool.Return(rented);
    }
  }

  /// <summary>
  ///   序列版路由：在可能绕圈的多段 <see cref="ReadOnlySequence{T}" /> 上解析，其余语义与 span 版一致（未注册站号则不解析、不消费）。
  /// </summary>
  /// <param name="transport">触发路由的传输会话。</param>
  /// <param name="data">从接收环 Head 起的只读窗口（最多两段）。</param>
  /// <param name="parser">序列版帧解析委托。</param>
  /// <param name="stationWriters">站号到帧 Channel Writer 的映射。</param>
  /// <returns>已解析消费的字节数。</returns>
  public static int Route(ITransport transport, in RingBufferMemory<byte> data,
    TryParseSequenceFrameDelegate parser, ConcurrentDictionary<byte, ChannelWriter<ModbusFrameMessage>> stationWriters)
  {
    if (parser is null || stationWriters.IsEmpty || data.IsEmpty)
    {
      return 0;
    }

    var remaining = data.ToReadOnlySequence(data.Length);
    var consumedTotal = 0;

    while (remaining.Length > 0)
    {
      bool parsed;
      ModbusFrameMessage message;
      int consumed;
      try
      {
        parsed = parser(transport, remaining, out message, out consumed);
      }
      catch (Exception ex)
      {
        // 兜底：解析器抛异常时丢弃剩余数据，防止坏帧永久卡在缓冲区头部导致会话路由失效
        SbLogger.Instance.Logger?.ZLogError(ex,
          $"Sequence frame parser threw on {remaining.Length} bytes, discarding remaining window");
        return consumedTotal + (int)remaining.Length;
      }

      if (consumed <= 0)
      {
        break;
      }

      var step = Math.Min(consumed, (int)remaining.Length);
      remaining = remaining.Slice(step);
      consumedTotal += step;

      if (parsed && stationWriters.TryGetValue(message.UnitId, out var writer))
      {
        writer.TryWrite(message);
      }
    }

    return consumedTotal;
  }

  /// <summary>在连续内存片段上解析完整帧并路由到对应 Channel，返回消费的字节数。</summary>
  private static int ParseSpanLoop(ITransport transport, ReadOnlySpan<byte> span,
    TryParseFrameDelegate parser, ConcurrentDictionary<byte, ChannelWriter<ModbusFrameMessage>> stationWriters)
  {
    var remaining = span;
    var len = remaining.Length;

    while (true)
    {
      var before = remaining.Length;
      bool parsed;
      ModbusFrameMessage message;
      try
      {
        parsed = parser(transport, ref remaining, out message);
      }
      catch (Exception ex)
      {
        // 兜底：解析器抛异常（未来改动引入的越界等）时丢弃剩余数据，
        // 防止坏帧永久卡在缓冲区头部导致会话路由失效
        SbLogger.Instance.Logger?.ZLogError(ex,
          $"Frame parser threw on {remaining.Length} bytes, discarding remaining window");
        return len;
      }

      if (parsed)
      {
        if (stationWriters.TryGetValue(message.UnitId, out var writer))
        {
          writer.TryWrite(message);
        }

        continue;
      }

      // 解析失败但解析器推进了缓冲区（跳过了坏帧），继续解析后续帧；
      // 否则为数据不足（残帧），停止解析并保留残帧等待下一批数据。
      if (remaining.Length < before)
      {
        continue;
      }

      break;
    }

    return len - remaining.Length;
  }

  /// <summary>把两段窗口复制到连续目标缓冲。</summary>
  private static void CopyWindow(in RingBufferMemory<byte> data, byte[] destination)
  {
    data.First.Span.CopyTo(destination);
    data.Second.Span.CopyTo(destination.AsSpan(data.First.Length));
  }
}
