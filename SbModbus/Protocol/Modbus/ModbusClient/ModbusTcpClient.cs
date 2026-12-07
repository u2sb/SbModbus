using System.Buffers;
using Sb.Extensions.System;
using SbModbus.Transports;
using SbModbus.Transports.Utils;
using CommunityToolkit.HighPerformance;

using SbModbus.Compatibility;

namespace SbModbus.Protocol.Modbus.ModbusClient;

/// <summary>
///   Modbus TCP 客户端（partial，辅助方法）：TCP 帧构造与校验逻辑。
/// </summary>
/// <remarks>事务 ID（TID）为 2 字节大端写入 MBAP 头（与读侧解析一致），由 <c>Interlocked.Increment</c> 生成并自然回绕到 0（协议允许 TID=0，不跳过 0）。</remarks>
public partial class ModbusTcpClient(ITransport transport) : BaseModbusClient(transport), IModbusClient
{
  // 事务标识符：每次请求自增，用于匹配请求与响应；自然回绕，65535 之后为 0，不跳过 0。
  private int _transactionsId;

  /// <summary>按网络字节序写入 2 字节事务标识符（MBAP 全字段大端）。</summary>
  private static void WriteTransactionId(ArrayBufferWriter<byte> buffer, ushort tid)
  {
    var span = buffer.GetSpan(2);
    span[0] = (byte)(tid >> 8);
    span[1] = (byte)tid;
    buffer.Advance(2);
  }

  /// <summary>
  ///   构造 TCP 请求帧：事务ID + 协议ID + 长度(占位) + 单元ID + 功能码 + 起始地址 + 扩展帧头 + 数据。
  ///   长度字段由调用方在帧构造完毕后回填。
  /// </summary>
  private ArrayBufferWriter<byte> CreateFrame(int unitIdentifier, ModbusFunctionCode functionCode,
    int startingAddress, ReadOnlySpan<byte> data, Action<ArrayBufferWriter<byte>>? extendFrame = null)
  {
    var buffer = new ArrayBufferWriter<byte>(256);
    var tid = (ushort)Interlocked.Increment(ref _transactionsId);
    WriteTransactionId(buffer, tid);
    buffer.Write("\0\0"u8); // 协议标识符 (0x0000)
    buffer.Write("\0\0"u8); // 长度占位，后续填充
    buffer.Write(ConvertByte(unitIdentifier));
    buffer.Write(functionCode);
    buffer.Write(ConvertUshort(startingAddress).WithEndianness(true));
    extendFrame?.Invoke(buffer);
    if (!data.IsEmpty)
    {
      buffer.Write(data);
    }

    return buffer;
  }

  /// <summary>
  ///   构造 TCP 请求帧（非托管泛型数据版）。
  /// </summary>
  private ArrayBufferWriter<byte> CreateFrame<T>(int unitIdentifier, ModbusFunctionCode functionCode,
    int startingAddress, T data, Action<ArrayBufferWriter<byte>>? extendFrame = null) where T : unmanaged
  {
    var buffer = new ArrayBufferWriter<byte>(256);
    var tid = (ushort)Interlocked.Increment(ref _transactionsId);
    WriteTransactionId(buffer, tid);
    buffer.Write("\0\0"u8);
    buffer.Write("\0\0"u8);
    buffer.Write(ConvertByte(unitIdentifier));
    buffer.Write(functionCode);
    buffer.Write(ConvertUshort(startingAddress).WithEndianness(true));
    extendFrame?.Invoke(buffer);
    buffer.Write(data);
    return buffer;
  }

  /// <summary>
  ///   校验 TCP 响应帧：长度、事务ID、协议标识符、单元ID、功能码，并处理异常响应。
  /// </summary>
  /// <param name="data">响应帧数据（只读 span，供引擎零拷贝校验）。</param>
  /// <param name="tid">期望的事务标识符。</param>
  /// <param name="expectedUnitId">期望的单元标识符。</param>
  /// <param name="expectedFunctionCode">期望的功能码。</param>
  /// <exception cref="ModbusException">校验失败时抛出。</exception>
  private static void VerifyFrame(ReadOnlySpan<byte> data, ushort tid, byte expectedUnitId,
    ModbusFunctionCode expectedFunctionCode)
  {
    if (data.Length < 9)
    {
      SbLogger.Instance.Logger?.ZLogError($"TCP VerifyFrame: response too short ({data.Length} bytes), expected at least 9");
      throw ModbusException.Throw("The response message length is invalid.");
    }

    // MBAP 全字段网络字节序：TID 高字节在前
    var actualTid = (ushort)((data[0] << 8) | data[1]);
    if (actualTid != tid)
    {
      SbLogger.Instance.Logger?.ZLogError(
        $"TCP VerifyFrame: transaction ID mismatch, expected={tid}, actual={actualTid}");
      throw ModbusException.Throw("The response TransactionsId is invalid.");
    }

    if (data[2] != 0 || data[3] != 0)
    {
      SbLogger.Instance.Logger?.ZLogError($"TCP VerifyFrame: protocol identifier invalid (expected 0x0000)");
      throw ModbusException.Throw("The protocol identifier is invalid.");
    }

    // MBAP 长度字段覆盖"单元标识 + PDU"：帧总长必须与之一致，否则说明帧边界算错（多读/少读）
    var declaredLength = (data[4] << 8) | data[5];
    if (data.Length != 6 + declaredLength)
    {
      SbLogger.Instance.Logger?.ZLogError(
        $"TCP VerifyFrame: frame length mismatch, MBAP declares {declaredLength} (total {6 + declaredLength}), actual {data.Length}");
      throw ModbusException.Throw("The response message length is invalid.");
    }

    if (data[6] != expectedUnitId)
    {
      SbLogger.Instance.Logger?.ZLogError(
        $"TCP VerifyFrame: unit identifier mismatch, expected={expectedUnitId}, actual={data[6]}");
      throw ModbusException.Throw("The response unit identifier does not match the request.");
    }

    if ((data[7] & 0x7F) != (byte)expectedFunctionCode)
    {
      SbLogger.Instance.Logger?.ZLogError(
        $"TCP VerifyFrame: function code mismatch, expected=0x{(int)expectedFunctionCode:X2}, actual=0x{data[7]:X2}");
      throw ModbusException.Throw("The response function code does not match the request.");
    }

    // 读功能响应的数据字节数必须与 byteCount、帧长三者自洽（动态定长的前提）；
    // 异常响应（FC bit7=1）的 data[8] 是异常码，不参与该校验
    if ((data[7] & 0x80) == 0
        && (data[7] & 0x7F) is 0x01 or 0x02 or 0x03 or 0x04
        && data[8] != data.Length - 9)
    {
      SbLogger.Instance.Logger?.ZLogError(
        $"TCP VerifyFrame: byte count mismatch, declared={data[8]}, frame data={data.Length - 9}");
      throw ModbusException.Throw("The response message length is invalid.");
    }

    // 检查错误标志位（bit 7）
    if ((data[7] & 0x80) != 0)
    {
      SbLogger.Instance.Logger?.ZLogWarning(
        $"TCP exception response: unit={data[6]}, function=0x{data[7]:X2}, exceptionCode=0x{data[8]:X2}");
      throw ModbusException.Throw((ModbusFunctionCode)(data[7] & 0x7F), (ModbusExceptionCode)data[8]);
    }
  }
}
