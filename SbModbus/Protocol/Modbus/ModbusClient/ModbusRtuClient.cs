using System.Buffers;
using Sb.Extensions.System;
using SbModbus.Transports;
using SbModbus.Transports.Utils;
using SbModbus.Transports.Utils.Checks;
using CommunityToolkit.HighPerformance;

using SbModbus.Compatibility;

namespace SbModbus.Protocol.Modbus.ModbusClient;

/// <summary>
///   Modbus RTU 客户端（partial，辅助方法）。
///   包含 RTU 帧构造与校验逻辑。
/// </summary>
public partial class ModbusRtuClient(ITransport transport) : BaseModbusClient(transport), IModbusClient
{
  #region 通用方法

  /// <summary>
  ///   构造 RTU 请求帧：地址 + 功能码 + 起始地址 + 扩展帧头 + 数据 + CRC16。
  /// </summary>
  /// <param name="unitIdentifier">从站地址。</param>
  /// <param name="functionCode">功能码。</param>
  /// <param name="startingAddress">起始地址。</param>
  /// <param name="data">数据负载。</param>
  /// <param name="extendFrame">可选的扩展帧头写入回调（如数量字段）。</param>
  /// <returns>含完整帧数据的 <c>ArrayBufferWriter&lt;byte&gt;</c>，T 为 <see langword="byte" />。</returns>
  private static ArrayBufferWriter<byte> CreateFrame(int unitIdentifier, ModbusFunctionCode functionCode,
    int startingAddress, ReadOnlySpan<byte> data, Action<ArrayBufferWriter<byte>>? extendFrame = null)
  {
    var buffer = new ArrayBufferWriter<byte>(256);
    buffer.Write(ConvertByte(unitIdentifier));
    buffer.Write(functionCode);
    buffer.Write(ConvertUshort(startingAddress).WithEndianness(true));
    extendFrame?.Invoke(buffer);
    if (!data.IsEmpty)
    {
      buffer.Write(data);
    }

    buffer.WriteCrc16();
    return buffer;
  }

  /// <summary>
  ///   构造 RTU 请求帧（非托管泛型数据版）。
  /// </summary>
  private static ArrayBufferWriter<byte> CreateFrame<T>(int unitIdentifier, ModbusFunctionCode functionCode,
    int startingAddress, T data, Action<ArrayBufferWriter<byte>>? extendFrame = null) where T : unmanaged
  {
    var buffer = new ArrayBufferWriter<byte>(256);
    buffer.Write(ConvertByte(unitIdentifier));
    buffer.Write(functionCode);
    buffer.Write(ConvertUshort(startingAddress).WithEndianness(true));
    extendFrame?.Invoke(buffer);
    buffer.Write(data);
    buffer.WriteCrc16();
    return buffer;
  }

  /// <summary>
  ///   校验 RTU 响应帧：长度、从站地址、功能码、CRC16，并处理异常响应。
  /// </summary>
  /// <param name="data">响应帧数据（含 CRC；只读 span，供引擎零拷贝校验）。</param>
  /// <param name="expectedSlaveId">期望的从站地址。</param>
  /// <param name="expectedFunctionCode">期望的功能码。</param>
  /// <exception cref="ModbusException">校验失败时抛出。</exception>
  private static void VerifyFrame(ReadOnlySpan<byte> data, byte expectedSlaveId,
    ModbusFunctionCode expectedFunctionCode)
  {
    if (data.Length < 5)
    {
      SbLogger.Instance.Logger?.ZLogError($"RTU VerifyFrame: response too short ({data.Length} bytes), expected at least 5");
      throw ModbusException.Throw("The response message length is invalid.");
    }

    if (data[0] != expectedSlaveId)
    {
      SbLogger.Instance.Logger?.ZLogError(
        $"RTU VerifyFrame: slave address mismatch, expected={expectedSlaveId}, actual={data[0]}");
      throw ModbusException.Throw("The response slave address does not match the request.");
    }

    if ((data[1] & 0x7F) != (byte)expectedFunctionCode)
    {
      SbLogger.Instance.Logger?.ZLogError(
        $"RTU VerifyFrame: function code mismatch, expected=0x{(int)expectedFunctionCode:X2}, actual=0x{data[1]:X2}");
      throw ModbusException.Throw("The response function code does not match the request.");
    }

    // 计算并比较 CRC（响应帧末 2 字节）。
    var crc = ModbusCrc16.CalculateCrc16(data[..^2]);
    if (crc != data[^2..].ToUInt16())
    {
      SbLogger.Instance.Logger?.ZLogError(
        $"RTU VerifyFrame: CRC error, calculated=0x{crc:X4}, received=0x{data[^2..].ToUInt16():X4}");
      // CRC 失败属传输性错误（链路噪声），标记可重试；是否自动重发由 RetryOnCrcError 控制
      throw ModbusException.ThrowRetryable("CRC16 check error");
    }

    // 检查错误标志位（bit 7），处理异常响应
    if ((data[1] & 0x80) != 0)
    {
      SbLogger.Instance.Logger?.ZLogWarning(
        $"RTU exception response: slave={data[0]}, function=0x{data[1]:X2}, exceptionCode=0x{data[2]:X2}");
      ProcessError((ModbusFunctionCode)(data[1] & 0x7F), (ModbusExceptionCode)data[2]);
    }
  }

  /// <summary>RTU 帧最大长度（ADU 上限，字节）；按响应字节数定长时的上限保护。</summary>
  internal const int MaxRtuFrameLength = 256;

  /// <summary>
  ///   校验读响应（FC01/02/03/04）的数据字节数是否满足请求数量。
  ///   设备返回多于请求的数据（现场串口服务器对任意数量都固定回 4 个寄存器）只告警，数据区按响应自报的字节数返回；
  ///   返回少于请求的数据时抛协议异常，避免继续按请求长度等待永远不会到达的字节而误判为超时。
  /// </summary>
  /// <param name="data">已通过 CRC 校验的响应帧（含站号、功能码、字节数与 CRC）。</param>
  /// <param name="request">原始请求帧。</param>
  internal static void VerifyResponseDataLength(ReadOnlySpan<byte> data, ReadOnlySpan<byte> request)
  {
    var function = request[1];
    if (!IsReadFunction(function) || data.Length < 3)
    {
      return; // 写功能响应为 echo 帧，没有“字节数”字段
    }

    var requested = (request[4] << 8) | request[5];
    var expectedBytes = function is (byte)ModbusFunctionCode.ReadCoils
      or (byte)ModbusFunctionCode.ReadDiscreteInputs
        ? (requested + 7) >> 3
        : requested * 2;
    var actualBytes = data[2];

    if (actualBytes >= expectedBytes)
    {
      if (actualBytes > expectedBytes)
      {
        SbLogger.Instance.Logger?.ZLogWarning(
          $"RTU response has more data than requested: slave={data[0]}, function=0x{function:X2}, requested={expectedBytes}B, device={actualBytes}B, returning device byte count");
      }

      return;
    }

    SbLogger.Instance.Logger?.ZLogError(
      $"RTU response has less data than requested: slave={data[0]}, function=0x{function:X2}, requested={expectedBytes}B, device={actualBytes}B");
    throw ModbusException.Throw(
      $"The response data length is shorter than requested ({actualBytes} < {expectedBytes} bytes).");
  }

  /// <summary>
  ///   根据功能码和异常码抛出对应的 <see cref="ModbusException" />。
  /// </summary>
  private static void ProcessError(ModbusFunctionCode functionCode, ModbusExceptionCode exceptionCode)
  {
    // 异常响应已在 VerifyFrame 记录一次，这里只抛协议异常，避免同帧二次 Error
    throw ModbusException.Throw(functionCode, exceptionCode);
  }

  #endregion
}
