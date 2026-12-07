using Sb.Extensions.System;
using SbModbus.Transports;
using SbModbus.Transports.Utils;
using CommunityToolkit.HighPerformance;

using SbModbus.Compatibility;

namespace SbModbus.Protocol.Modbus.ModbusServer;

/// <summary>
///   Modbus TCP Server — 以太网协议，使用 MBAP 头
/// </summary>
public class ModbusTcpServer : BaseModbusServer
{
  /// <inheritdoc />
  protected override TryParseFrameDelegate FrameParser => Modbus.FrameParser.TryParseTcp;

  /// <inheritdoc />
  protected override async ValueTask SendResponseFrameAsync(
    ITransport.LockedTransport stream, ushort tid, byte unitId,
    ModbusFunctionCode functionCode, ReadOnlyMemory<byte> pduBody, CancellationToken ct)
  {
    var pduLength = (ushort)(1 + 1 + pduBody.Length);
    using var buffer = new PooledBufferWriter(512);

    WriteTransactionId(buffer, tid);
    buffer.Write("\0\0"u8);
    var span = buffer.GetSpan(2);
    pduLength.WriteTo(span, BigAndSmallEndianEncodingMode.ABCD);
    buffer.Advance(2);
    buffer.Write(unitId);
    buffer.Write(functionCode);
    if (!pduBody.IsEmpty)
    {
      buffer.Write(pduBody.Span);
    }

    await stream.WriteAsync(buffer.WrittenMemory, ct).ConfigureAwait(false);
  }

  /// <inheritdoc />
  protected override async ValueTask SendErrorResponseFrameAsync(
    ITransport.LockedTransport stream, ushort tid, byte unitId,
    ModbusFunctionCode functionCode, ModbusExceptionCode exceptionCode, CancellationToken ct)
  {
    using var buffer = new PooledBufferWriter(16);

    WriteTransactionId(buffer, tid);
    buffer.Write("\0\0"u8);
    var span = buffer.GetSpan(2);
    ((ushort)3).WriteTo(span, BigAndSmallEndianEncodingMode.ABCD);
    buffer.Advance(2);
    buffer.Write(unitId);
    buffer.Write((byte)((byte)functionCode | 0x80));
    buffer.Write((byte)exceptionCode);

    await stream.WriteAsync(buffer.WrittenMemory, ct).ConfigureAwait(false);

    SbLogger.Instance.Logger?.ZLogWarning(
      $"TCP error response: tid={tid}, unit={unitId}, FC=0x{(int)functionCode:X2}, EC=0x{(int)exceptionCode:X2}");
  }

  /// <summary>按网络字节序写入 2 字节事务标识符（MBAP 全字段大端）。</summary>
  private static void WriteTransactionId(PooledBufferWriter buffer, ushort tid)
  {
    var span = buffer.GetSpan(2);
    span[0] = (byte)(tid >> 8);
    span[1] = (byte)tid;
    buffer.Advance(2);
  }
}
