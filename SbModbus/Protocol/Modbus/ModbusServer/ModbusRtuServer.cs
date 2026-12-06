using SbModbus.Transports;
using SbModbus.Transports.Utils;
using CommunityToolkit.HighPerformance;

using SbModbus.Compatibility;

namespace SbModbus.Protocol.Modbus.ModbusServer;

/// <summary>
///   Modbus RTU Server — 串口协议，使用 CRC16 校验
/// </summary>
public class ModbusRtuServer : BaseModbusServer
{
  /// <inheritdoc />
  protected override TryParseFrameDelegate FrameParser => Modbus.FrameParser.TryParseRtu;

  /// <inheritdoc />
  protected override async ValueTask SendResponseFrameAsync(
    ITransport.LockedTransport stream, ushort tid, byte unitId,
    ModbusFunctionCode functionCode, ReadOnlyMemory<byte> pduBody, CancellationToken ct)
  {
    using var buffer = new PooledBufferWriter(256);

    buffer.Write(unitId);
    buffer.Write(functionCode);
    if (!pduBody.IsEmpty)
    {
      buffer.Write(pduBody.Span);
    }

    buffer.WriteCrc16();

    await stream.WriteAsync(buffer.WrittenMemory, ct).ConfigureAwait(false);
  }

  /// <inheritdoc />
  protected override async ValueTask SendErrorResponseFrameAsync(
    ITransport.LockedTransport stream, ushort tid, byte unitId,
    ModbusFunctionCode functionCode, ModbusExceptionCode exceptionCode, CancellationToken ct)
  {
    using var buffer = new PooledBufferWriter(16);

    buffer.Write(unitId);
    buffer.Write((byte)((byte)functionCode | 0x80));
    buffer.Write((byte)exceptionCode);
    buffer.WriteCrc16();

    await stream.WriteAsync(buffer.WrittenMemory, ct).ConfigureAwait(false);

    SbLogger.Instance.Logger?.ZLogWarning(
      $"RTU error response: unit={unitId}, FC=0x{(int)functionCode:X2}, EC=0x{(int)exceptionCode:X2}");
  }
}
