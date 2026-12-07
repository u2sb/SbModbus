using System.Buffers;
using SbModbus.Transports;

using SbModbus.Compatibility;

namespace SbModbus.Protocol.Modbus;

/// <summary>
///   Channel 中传递的已解析 Modbus 请求帧，携带会话引用用于响应路由。
/// </summary>
public readonly struct ModbusFrameMessage
{
  /// <summary>
  ///   会话传输 — 用于发送响应
  /// </summary>
  public ITransport Session { get; init; }

  /// <summary>
  ///   事务 ID（仅 TCP 使用，RTU 为 0）。
  /// </summary>
  /// <remarks>TID 在 MBAP 头中为大端 2 字节（读侧按 <c>ReadUInt16BigEndian</c> 解析，写侧按高字节在前写入）；由客户端每次请求 <c>Interlocked.Increment</c> 生成并自然回绕（65535 之后为 0），协议允许 TID=0，实现不跳过 0。</remarks>
  public ushort Tid { get; init; }

  /// <summary>
  ///   单元标识符 / 从站地址
  /// </summary>
  public byte UnitId { get; init; }

  /// <summary>
  ///   功能码
  /// </summary>
  public ModbusFunctionCode FunctionCode { get; init; }

  /// <summary>
  ///   起始地址（0-based）
  /// </summary>
  public ushort StartingAddress { get; init; }

  /// <summary>
  ///   数量
  /// </summary>
  public ushort Quantity { get; init; }

  /// <summary>
  ///   请求数据体
  /// </summary>
  public ReadOnlyMemory<byte> Data { get; init; }
}

/// <summary>
///   帧解析委托：从字节缓冲区中解析出完整的 Modbus 请求帧。
/// </summary>
/// <remarks><paramref name="message" /> 的 <c>Data</c> 必须是独立拷贝：缓冲区随接收环推进会被覆盖或回收，返回切片会在后续帧到达后读到脏数据。</remarks>
/// <param name="session">触发解析的传输会话。</param>
/// <param name="buffer">待解析的字节缓冲区（成功解析后会进位消费）。</param>
/// <param name="message">解析出的帧消息。</param>
/// <returns>true 表示成功解析一帧；false 表示数据不足。</returns>
public delegate bool TryParseFrameDelegate(ITransport session, ref ReadOnlySpan<byte> buffer,
  out ModbusFrameMessage message);

/// <summary>
///   序列版帧解析委托：从可能由多段组成的 <see cref="ReadOnlySequence{T}" /> 解析一帧，不要求调用方先把环形缓冲拉平成连续内存。
/// </summary>
/// <remarks><paramref name="message" /> 的 <c>Data</c> 必须是独立拷贝：缓冲区直接来自接收环，返回 <c>buffer.First</c> 的切片会在环推进后被后续写入覆盖。</remarks>
/// <param name="session">触发解析的传输会话。</param>
/// <param name="buffer">待解析的字节序列。</param>
/// <param name="message">解析出的帧消息。</param>
/// <param name="consumed">消费的字节数（成帧或跳过坏帧时大于 0；数据不足时为 0）。</param>
/// <returns>true 表示成功解析一帧；false 表示数据不足（<paramref name="consumed" /> 为 0）或坏帧（<paramref name="consumed" /> 大于 0）。</returns>
public delegate bool TryParseSequenceFrameDelegate(ITransport session, in ReadOnlySequence<byte> buffer,
  out ModbusFrameMessage message, out int consumed);
