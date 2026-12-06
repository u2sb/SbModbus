using System.Buffers;
using System.Buffers.Binary;
using SbModbus.Transports;
using SbModbus.Transports.Utils;
using SbModbus.Transports.Utils.Checks;

using SbModbus.Compatibility;

namespace SbModbus.Protocol.Modbus;

/// <summary>
///   Modbus 帧解析器 — 从字节流中解析出完整的请求帧
/// </summary>
public static class FrameParser
{
  /// <summary>序列版解析时栈上最多复制的字节数（TCP 最大帧 6 + 253，RTU 最大帧 &lt; 300）。</summary>
  private const int MaxSequenceFrameLength = 512;

  /// <summary>序列版定长所需的最大头部字节数（TCP 6、RTU 7，取 16 留余量）。</summary>
  private const int MaxSequenceHeaderLength = 16;

  /// <summary>FC15 / FC16 数据区字节数上限：1968 个线圈或 123 个寄存器均为 246 字节（不是 250）。</summary>
  public const int MaxWriteMultipleByteCount = 246;

  /// <summary>RTU 整帧最大字节数（串行链路限制；超过即视为错位，滑窗重同步）。</summary>
  public const int MaxRtuFrameLength = 256;

  /// <summary>
  ///   未知功能码时是否把当前字节当噪声丢弃、逐字节滑窗重同步。
  ///   默认 <see langword="false" />：按固定 6 字节解析成帧，由服务端回 <c>IllegalFunction</c>；
  ///   置 <see langword="true" /> 后未知功能码不会产生帧，只记 Warning 并重同步。
  /// </summary>
  public static bool ResyncUnknownFunctionCodes { get; set; }

  /// <summary>
  ///   尝试解析 TCP / MBAP 帧：成功返回 true 并产出消息；失败返回 false（数据不足或格式错误）。
  /// </summary>
  /// <remarks>MBAP 事务 ID 按小端读取（<c>ReadUInt16LittleEndian</c>），与写侧 <c>ModbusTcpClient.CreateFrame</c> 的小端写入一致。</remarks>
  public static bool TryParseTcp(ITransport session, ref ReadOnlySpan<byte> buffer, out ModbusFrameMessage message)
  {
    message = default;

    if (buffer.Length < 6)
    {
      return false; // MBAP 头
    }

    var protocolId = BinaryPrimitives.ReadUInt16BigEndian(buffer.Slice(2, 2));
    if (protocolId != 0)
    {
      SbLogger.Instance.Logger?.ZLogError($"TCP protocol identifier invalid: 0x{protocolId:X4}");
      ProtocolFrameValidation.ThrowIfStrict(
        new ModbusException($"Modbus TCP 协议标识非法：0x{protocolId:X4}（严格帧校验模式）。"));
      buffer = default;
      return false;
    }

    var length = BinaryPrimitives.ReadUInt16BigEndian(buffer.Slice(4, 2));

    if (length is < 2 or > 253)
    {
      SbLogger.Instance.Logger?.ZLogError($"TCP PDU length out of range: {length}");
      ProtocolFrameValidation.ThrowIfStrict(
        new ModbusException($"Modbus TCP PDU 长度越界：{length}（严格帧校验模式）。"));
      buffer = default;
      return false;
    }

    var totalLength = 6 + length;

    if (buffer.Length < totalLength)
    {
      return false;
    }

    var frame = buffer[..totalLength];

    var tid = BinaryPrimitives.ReadUInt16LittleEndian(frame[..2]);
    var pdu = frame.Slice(6, length);

    var unitId = pdu[0];
    var rawFc = pdu[1];
    var functionCode = (ModbusFunctionCode)(rawFc & 0x7F);

    // PDU 字段边界校验：MBAP length 合法（[2,253]）不代表 PDU 各字段齐全，
    // 越界帧按坏帧处理（跳过推进，与 RTU CRC 错误语义一致），否则解析器抛异常会使坏帧永久卡在缓冲区头部
    var isBadFrame = functionCode switch
    {
      ModbusFunctionCode.ReadCoils or ModbusFunctionCode.ReadDiscreteInputs
        or ModbusFunctionCode.ReadHoldingRegisters or ModbusFunctionCode.ReadInputRegisters
        or ModbusFunctionCode.WriteSingleCoil or ModbusFunctionCode.WriteSingleRegister
        => pdu.Length < 6, // unit(1) + fc(1) + addr(2) + qty/value(2)

      ModbusFunctionCode.WriteMultipleCoils or ModbusFunctionCode.WriteMultipleRegisters
        => IsBadWriteMultiplePdu(pdu, functionCode), // byteCount 上限 246 且必须与 quantity 匹配

      _ => pdu.Length < 4 // 未知功能码：至少要有单元标识 + FC + 地址两字节，否则下面读地址越界
    };

    if (isBadFrame)
    {
      SbLogger.Instance.Logger?.ZLogWarning(
        $"TCP malformed PDU from device: FC=0x{(byte)functionCode:X2}, pduLength={pdu.Length}, byteCount={(pdu.Length > 6 ? pdu[6] : -1)}, skipping frame");
      buffer = buffer[totalLength..];
      return false;
    }

    var startingAddress = BinaryPrimitives.ReadUInt16BigEndian(pdu.Slice(2, 2));

    ushort quantity = 0;
    var data = ReadOnlyMemory<byte>.Empty;

    switch (functionCode)
    {
      case ModbusFunctionCode.ReadCoils:
      case ModbusFunctionCode.ReadDiscreteInputs:
      case ModbusFunctionCode.ReadHoldingRegisters:
      case ModbusFunctionCode.ReadInputRegisters:
        quantity = BinaryPrimitives.ReadUInt16BigEndian(pdu.Slice(4, 2));
        break;

      case ModbusFunctionCode.WriteSingleCoil:
      case ModbusFunctionCode.WriteSingleRegister:
        quantity = 1;
        data = pdu.Slice(4, 2).ToArray();
        break;

      case ModbusFunctionCode.WriteMultipleCoils:
      case ModbusFunctionCode.WriteMultipleRegisters:
        quantity = BinaryPrimitives.ReadUInt16BigEndian(pdu.Slice(4, 2));
        var byteCount = pdu[6];
        data = pdu.Slice(6, 1 + byteCount).ToArray();
        break;
    }

    message = new ModbusFrameMessage
    {
      Session = session,
      Tid = tid,
      UnitId = unitId,
      FunctionCode = functionCode,
      StartingAddress = startingAddress,
      Quantity = quantity,
      Data = data
    };

    buffer = buffer[totalLength..];
    return true;
  }

  /// <summary>校验 FC15 / FC16 的 quantity / byteCount 一致性：上限 246，且 byteCount 必须等于由数量推出的字节数。</summary>
  private static bool IsBadWriteMultiplePdu(ReadOnlySpan<byte> pdu, ModbusFunctionCode functionCode)
  {
    if (pdu.Length < 7)
    {
      return true;
    }

    var quantity = BinaryPrimitives.ReadUInt16BigEndian(pdu.Slice(4, 2));
    var byteCount = pdu[6];

    if (byteCount > MaxWriteMultipleByteCount || 7 + byteCount > pdu.Length)
    {
      return true;
    }

    var expected = functionCode == ModbusFunctionCode.WriteMultipleCoils
      ? (quantity + 7) / 8
      : quantity * 2;

    return byteCount != expected;
  }

  /// <summary>
  ///   尝试解析 RTU/CRC 帧。
  /// </summary>
  public static bool TryParseRtu(ITransport session, ref ReadOnlySpan<byte> buffer, out ModbusFrameMessage message)
  {
    message = default;

    if (buffer.Length < 4)
    {
      return false;
    }

    var slaveId = buffer[0];
    var rawFc = buffer[1];
    var functionCode = (ModbusFunctionCode)(rawFc & 0x7F);
    var startingAddress = BinaryPrimitives.ReadUInt16BigEndian(buffer.Slice(2, 2));

    int totalLength;

    switch (functionCode)
    {
      case ModbusFunctionCode.ReadCoils:
      case ModbusFunctionCode.ReadDiscreteInputs:
      case ModbusFunctionCode.ReadHoldingRegisters:
      case ModbusFunctionCode.ReadInputRegisters:
        totalLength = 4 + 2 + 2; // header + quantity(2) + CRC(2)
        break;

      case ModbusFunctionCode.WriteSingleCoil:
      case ModbusFunctionCode.WriteSingleRegister:
        totalLength = 4 + 2 + 2; // header + data(2) + CRC(2)
        break;

      case ModbusFunctionCode.WriteMultipleCoils:
      case ModbusFunctionCode.WriteMultipleRegisters:
        if (buffer.Length < 7)
        {
          return false;
        }

        var pduQuantity = BinaryPrimitives.ReadUInt16BigEndian(buffer.Slice(4, 2));
        var byteCnt = buffer[6];
        var expectedByteCnt = functionCode == ModbusFunctionCode.WriteMultipleCoils
          ? (pduQuantity + 7) / 8
          : pduQuantity * 2;

        // byteCount 上限 246 且必须与 quantity 匹配；不符按坏帧滑窗重同步（不信任长度字段）
        if (byteCnt > MaxWriteMultipleByteCount || byteCnt != expectedByteCnt)
        {
          SbLogger.Instance.Logger?.ZLogDebug(
            $"RTU malformed PDU from device: FC=0x{(rawFc & 0x7F):X2}, quantity={pduQuantity}, byteCount={byteCnt}, resyncing");
          ProtocolFrameValidation.ThrowIfStrict(
            new ModbusException($"Modbus RTU PDU byteCount 与 quantity 不匹配：FC=0x{(rawFc & 0x7F):X2}, quantity={pduQuantity}, byteCount={byteCnt}（严格帧校验模式）。"));
          buffer = buffer[1..];
          return false;
        }

        totalLength = 4 + 2 + 1 + byteCnt + 2; // header + quantity + byteCount + data + CRC
        break;

      default:
        if (ResyncUnknownFunctionCodes)
        {
          if (SbLogger.Instance.IsTraceEnabled)
          {
            SbLogger.Instance.Logger?.ZLogTrace($"RTU unknown function code 0x{rawFc:X2}, resyncing one byte");
          }

          buffer = buffer[1..];
          return false;
        }

        SbLogger.Instance.Logger?.ZLogDebug(
          $"RTU unknown function code 0x{rawFc:X2}, parsed as fixed 6-byte frame (set FrameParser.ResyncUnknownFunctionCodes=true to resync)");
        totalLength = 4 + 2; // header + CRC
        break;
    }

    if (totalLength > MaxRtuFrameLength)
    {
      if (SbLogger.Instance.IsTraceEnabled)
      {
        SbLogger.Instance.Logger?.ZLogTrace($"RTU frame length {totalLength} exceeds {MaxRtuFrameLength}, resyncing");
      }

      buffer = buffer[1..];
      return false;
    }

    if (buffer.Length < totalLength)
    {
      return false;
    }

    var frame = buffer[..totalLength];
    var crc = ModbusCrc16.CalculateCrc16(frame[..(totalLength - 2)]);
    var receivedCrc = BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(totalLength - 2, 2));
    if (crc != receivedCrc)
    {
      SbLogger.Instance.Logger?.ZLogWarning(
        $"RTU CRC error: calculated=0x{crc:X4}, received=0x{receivedCrc:X4}, resyncing one byte");
      ProtocolFrameValidation.ThrowIfStrict(
        new ModbusException($"Modbus RTU CRC 校验失败：期望 0x{crc:X4}，实际 0x{receivedCrc:X4}（严格帧校验模式）。",
          isRetryable: true));
      // 滑窗重同步：不整帧跳过（长度字段可能已被噪声破坏），只丢 1 字节重新对齐；
      // 尾部保留（可能含跨读段的 CRC 或下一帧），由下一轮解析继续拼接。
      buffer = buffer[1..];
      return false;
    }

    ushort quantity = 0;
    var data = ReadOnlyMemory<byte>.Empty;

    switch (functionCode)
    {
      case ModbusFunctionCode.ReadCoils:
      case ModbusFunctionCode.ReadDiscreteInputs:
      case ModbusFunctionCode.ReadHoldingRegisters:
      case ModbusFunctionCode.ReadInputRegisters:
        quantity = BinaryPrimitives.ReadUInt16BigEndian(frame.Slice(4, 2));
        break;

      case ModbusFunctionCode.WriteSingleCoil:
      case ModbusFunctionCode.WriteSingleRegister:
        quantity = 1;
        data = frame.Slice(4, 2).ToArray();
        break;

      case ModbusFunctionCode.WriteMultipleCoils:
      case ModbusFunctionCode.WriteMultipleRegisters:
        quantity = BinaryPrimitives.ReadUInt16BigEndian(frame.Slice(4, 2));
        var rtuByteCount = frame[6];
        data = frame.Slice(6, 1 + rtuByteCount).ToArray();
        break;
    }

    message = new ModbusFrameMessage
    {
      Session = session,
      Tid = 0,
      UnitId = slaveId,
      FunctionCode = functionCode,
      StartingAddress = startingAddress,
      Quantity = quantity,
      Data = data
    };

    buffer = buffer[totalLength..];
    return true;
  }

  /// <summary>
  ///   把常用的 span 解析器映射到对应的序列版解析器；未知或自定义解析器返回 <see langword="null" />，服务器退回 span 路由（必要时池化拉平）。
  /// </summary>
  /// <param name="parser">已配置的 span 解析器。</param>
  public static TryParseSequenceFrameDelegate? GetSequenceParser(TryParseFrameDelegate? parser)
  {
    if (parser is null)
    {
      return null;
    }

    if (parser.Equals((TryParseFrameDelegate)TryParseTcp))
    {
      return TryParseTcpSequence;
    }

    if (parser.Equals((TryParseFrameDelegate)TryParseRtu))
    {
      return TryParseRtuSequence;
    }

    return null;
  }

  /// <summary>
  ///   序列版 TCP 解析：先用最多 16 字节头部判定帧长；帧完全落在第一段时零帧拷贝，跨段时只复制当前帧一次。
  /// </summary>
  /// <param name="session">传输会话。</param>
  /// <param name="buffer">待解析字节序列。</param>
  /// <param name="message">解析出的帧。</param>
  /// <param name="consumed">消费的字节数（成帧或坏帧跳过时大于 0；残帧为 0）。</param>
  public static bool TryParseTcpSequence(ITransport session, in ReadOnlySequence<byte> buffer,
    out ModbusFrameMessage message, out int consumed) =>
    TryParseSequence(session, buffer, true, out message, out consumed);

  /// <summary>
  ///   序列版 RTU 解析：先用最多 16 字节头部判定帧长；帧完全落在第一段时零帧拷贝，跨段时只复制当前帧一次。
  /// </summary>
  /// <param name="session">传输会话。</param>
  /// <param name="buffer">待解析字节序列。</param>
  /// <param name="message">解析出的帧。</param>
  /// <param name="consumed">消费的字节数（成帧或坏帧跳过时大于 0；残帧为 0）。</param>
  public static bool TryParseRtuSequence(ITransport session, in ReadOnlySequence<byte> buffer,
    out ModbusFrameMessage message, out int consumed) =>
    TryParseSequence(session, buffer, false, out message, out consumed);

  /// <summary>
  ///   序列到连续窗口的适配：先读头部判定帧长，帧完全落在 <c>buffer.First</c> 时直接在原内存上调用既有 span 解析器（零帧拷贝），
  ///   否则只把当前帧复制一次到栈上；头部判定不了（头部不足、坏帧、超长）时退回“复制前 512 字节”路径，保持既有坏帧跳过与残帧语义。
  /// </summary>
  private static bool TryParseSequence(ITransport session, in ReadOnlySequence<byte> buffer, bool isTcp,
    out ModbusFrameMessage message, out int consumed)
  {
    message = default;
    consumed = 0;
    if (buffer.IsEmpty)
    {
      return false;
    }

    var parser = isTcp ? (TryParseFrameDelegate)TryParseTcp : TryParseRtu;
    if (!TryGetSequenceFrameLength(buffer, isTcp, out var frameLength)
        || frameLength > MaxSequenceFrameLength)
    {
      return ParseCopiedSequence(session, buffer, parser, out message, out consumed);
    }

    if (buffer.Length < frameLength)
    {
      return false; // 数据不足：残帧保留（不消费）
    }

    var first = buffer.First.Span;
    if (first.Length >= frameLength)
    {
      return ParseFrame(session, first, frameLength, parser, out message, out consumed);
    }

    Span<byte> scratch = stackalloc byte[MaxSequenceFrameLength];
    buffer.Slice(0, frameLength).CopyTo(scratch);
    return ParseFrame(session, scratch, frameLength, parser, out message, out consumed);
  }

  /// <summary>在连续内存上调用既有 span 解析器，并把其前进量换算成消费字节数。</summary>
  private static bool ParseFrame(ITransport session, ReadOnlySpan<byte> memory, int frameLength,
    TryParseFrameDelegate parser, out ModbusFrameMessage message, out int consumed)
  {
    var window = memory[..frameLength];
    var parsed = parser(session, ref window, out message);
    consumed = frameLength - window.Length;
    return parsed;
  }

  /// <summary>判定当前序列起始帧的整帧长度；返回 false 表示交给“复制前 512 字节”路径保持原语义。</summary>
  private static bool TryGetSequenceFrameLength(in ReadOnlySequence<byte> buffer, bool isTcp, out int frameLength)
  {
    frameLength = 0;

    var headerLength = (int)Math.Min(buffer.Length, MaxSequenceHeaderLength);
    var first = buffer.First.Span;
    if (first.Length >= headerLength)
    {
      return TryGetSequenceFrameLength(first[..headerLength], isTcp, out frameLength);
    }

    // 头部跨段：只复制最多 16 字节到栈上
    Span<byte> header = stackalloc byte[MaxSequenceHeaderLength];
    buffer.Slice(0, headerLength).CopyTo(header);
    return TryGetSequenceFrameLength(header[..headerLength], isTcp, out frameLength);
  }

  /// <summary>按帧头判定整帧长度：TCP 为 MBAP 长度字段，RTU 为功能码/字节数规则。</summary>
  private static bool TryGetSequenceFrameLength(ReadOnlySpan<byte> header, bool isTcp, out int frameLength) =>
    isTcp ? TryGetTcpSequenceFrameLength(header, out frameLength)
      : TryGetRtuSequenceFrameLength(header, out frameLength);

  /// <summary>TCP：至少 6 字节，总长 = 6 + MBAP 长度字段（大端）；协议标识或长度非法时交由既有解析器处理。</summary>
  private static bool TryGetTcpSequenceFrameLength(ReadOnlySpan<byte> header, out int frameLength)
  {
    frameLength = 0;

    if (header.Length < 6)
    {
      return false; // 头部不足
    }

    if (BinaryPrimitives.ReadUInt16BigEndian(header.Slice(2, 2)) != 0)
    {
      return false; // 协议标识非法：既有解析器会记录并丢弃剩余窗口
    }

    var length = BinaryPrimitives.ReadUInt16BigEndian(header.Slice(4, 2));
    if (length is < 2 or > 253)
    {
      return false; // 长度越界：交由既有解析器处理
    }

    frameLength = 6 + length;
    return true;
  }

  /// <summary>RTU：按既有 TryParseRtu 的长度规则（异常帧/功能码/字节数）；坏帧与未知功能码重同步交由既有解析器处理。</summary>
  private static bool TryGetRtuSequenceFrameLength(ReadOnlySpan<byte> header, out int frameLength)
  {
    frameLength = 0;

    if (header.Length < 2)
    {
      return false; // 头部不足
    }

    var functionCode = (ModbusFunctionCode)(header[1] & 0x7F);

    switch (functionCode)
    {
      case ModbusFunctionCode.ReadCoils:
      case ModbusFunctionCode.ReadDiscreteInputs:
      case ModbusFunctionCode.ReadHoldingRegisters:
      case ModbusFunctionCode.ReadInputRegisters:
      case ModbusFunctionCode.WriteSingleCoil:
      case ModbusFunctionCode.WriteSingleRegister:
        frameLength = 4 + 2 + 2; // header + quantity/data(2) + CRC(2)
        return true;

      case ModbusFunctionCode.WriteMultipleCoils:
      case ModbusFunctionCode.WriteMultipleRegisters:
        if (header.Length < 7)
        {
          return false; // 头部不足
        }

        var quantity = BinaryPrimitives.ReadUInt16BigEndian(header.Slice(4, 2));
        var byteCount = header[6];
        var expectedByteCount = functionCode == ModbusFunctionCode.WriteMultipleCoils
          ? (quantity + 7) / 8
          : quantity * 2;

        if (byteCount > MaxWriteMultipleByteCount || byteCount != expectedByteCount)
        {
          return false; // 坏帧：既有解析器滑窗重同步
        }

        frameLength = 4 + 2 + 1 + byteCount + 2; // header + quantity + byteCount + data + CRC
        return true;

      default:
        if (ResyncUnknownFunctionCodes)
        {
          return false; // 未知功能码重同步：既有解析器逐字节滑窗
        }

        frameLength = 4 + 2; // header + CRC
        return true;
    }
  }

  /// <summary>
  ///   原路径：复制最多 <see cref="MaxSequenceFrameLength" /> 字节到栈上，复用既有 span 解析器；返回其消费字节数。
  /// </summary>
  private static bool ParseCopiedSequence(ITransport session, in ReadOnlySequence<byte> buffer,
    TryParseFrameDelegate parser, out ModbusFrameMessage message, out int consumed)
  {
    message = default;
    consumed = 0;
    if (buffer.IsEmpty)
    {
      return false;
    }

    var length = (int)Math.Min(buffer.Length, MaxSequenceFrameLength);
    Span<byte> scratch = stackalloc byte[MaxSequenceFrameLength];
    buffer.Slice(0, length).CopyTo(scratch);

    ReadOnlySpan<byte> window = scratch[..length];
    var before = window.Length;
    var parsed = parser(session, ref window, out message);
    consumed = before - window.Length;
    return parsed;
  }
}
