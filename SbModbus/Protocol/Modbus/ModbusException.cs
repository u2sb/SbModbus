using System.Diagnostics.CodeAnalysis;

using SbModbus.Compatibility;

namespace SbModbus.Protocol.Modbus;

/// <summary>
///   Modbus 协议异常。
///   包含异常码 <see cref="ModbusExceptionCode" /> 和工厂方法 <c>Throw</c>。
/// </summary>
public class ModbusException : Exception, IProtocolException
{
  /// <inheritdoc />
  public string? RawFrame { get; init; }

  /// <summary>
  ///   构造内部异常（无特定异常码，ExceptionCode 为 255）。
  /// </summary>
  /// <param name="message">异常消息。</param>
  /// <param name="isRetryable">是否为可重试错误（如 CRC 校验失败）。</param>
  internal ModbusException(string message, bool isRetryable = false) : base(message)
  {
    ExceptionCode = (ModbusExceptionCode)255;
    IsRetryable = isRetryable;
  }

  /// <summary>
  ///   构造带异常码的 Modbus 异常。
  /// </summary>
  /// <param name="exceptionCode">Modbus 异常码。</param>
  /// <param name="message">异常消息。</param>
  public ModbusException(ModbusExceptionCode exceptionCode, string message) : base(message)
  {
    ExceptionCode = exceptionCode;
  }

  /// <summary>
  ///   The Modbus exception code. A value of 255 indicates that there is no specific exception code.
  /// </summary>
  public ModbusExceptionCode ExceptionCode { get; }

  /// <summary>
  ///   是否为可重试的传输性错误（如 RTU CRC 校验失败）：数据在链路上损坏，重发同一请求可能恢复。
  ///   协议性错误（非法地址、异常响应等）不可重试，重发必然得到相同结果。
  ///   客户端是否对可重试错误自动重发由 <c>BaseModbusClient.RetryOnCrcError</c> 控制（默认关闭）。
  /// </summary>
  public bool IsRetryable { get; }

  /// <summary>
  ///   抛出内部 Modbus 异常（无特定异常码）。
  ///   返回 <see cref="Exception" /> 以配合 <c>throw</c> 关键字使用。
  /// </summary>
  /// <param name="message">异常消息。</param>
  [DoesNotReturn]
  internal static Exception Throw(string message) => throw new ModbusException(message);

  /// <summary>
  ///   抛出可重试的 Modbus 异常（CRC 校验失败等传输性错误）；客户端开启 <c>RetryOnCrcError</c> 时将在 <c>RetryCount</c> 内重发同一请求。
  /// </summary>
  /// <param name="message">异常消息。</param>
  [DoesNotReturn]
  internal static Exception ThrowRetryable(string message) => throw new ModbusException(message, true);

  /// <summary>
  ///   Modbus 异常工厂方法：根据功能码和异常码抛出对应的 <see cref="ModbusException" />。
  ///   返回 <see cref="Exception" /> 以配合 <c>throw</c> 关键字使用；不同功能码对同一异常码（如 IllegalDataValue）会生成不同的错误消息。
  /// </summary>
  /// <param name="functionCode">触发异常的功能码。</param>
  /// <param name="exceptionCode">服务端返回的 Modbus 异常码。</param>
  [DoesNotReturn]
  public static Exception Throw(ModbusFunctionCode functionCode, ModbusExceptionCode exceptionCode)
  {
    throw exceptionCode switch
    {
      ModbusExceptionCode.IllegalFunction => new ModbusException(exceptionCode,
        ModbusErrorMessages.ModbusClient_0x01_IllegalFunction),
      ModbusExceptionCode.IllegalDataAddress => new ModbusException(exceptionCode,
        ModbusErrorMessages.ModbusClient_0x02_IllegalDataAddress),
      ModbusExceptionCode.IllegalDataValue => functionCode switch
      {
        ModbusFunctionCode.WriteMultipleRegisters => new ModbusException(exceptionCode,
          ModbusErrorMessages.ModbusClient_0x03_IllegalDataValue_0x7B),
        ModbusFunctionCode.ReadHoldingRegisters or ModbusFunctionCode.ReadInputRegisters => new ModbusException(
          exceptionCode, ModbusErrorMessages.ModbusClient_0x03_IllegalDataValue_0x7D),
        ModbusFunctionCode.ReadCoils or ModbusFunctionCode.ReadDiscreteInputs => new ModbusException(exceptionCode,
          ModbusErrorMessages.ModbusClient_0x03_IllegalDataValue_0x7D0),
        _ => new ModbusException(exceptionCode, ModbusErrorMessages.ModbusClient_0x03_IllegalDataValue)
      },
      ModbusExceptionCode.ServerDeviceFailure => new ModbusException(exceptionCode,
        ModbusErrorMessages.ModbusClient_0x04_ServerDeviceFailure),
      ModbusExceptionCode.Acknowledge => new ModbusException(exceptionCode,
        ModbusErrorMessages.ModbusClient_0x05_Acknowledge),
      ModbusExceptionCode.ServerDeviceBusy => new ModbusException(exceptionCode,
        ModbusErrorMessages.ModbusClient_0x06_ServerDeviceBusy),
      ModbusExceptionCode.MemoryParityError => new ModbusException(exceptionCode,
        ModbusErrorMessages.ModbusClient_0x08_MemoryParityError),
      ModbusExceptionCode.GatewayPathUnavailable => new ModbusException(exceptionCode,
        ModbusErrorMessages.ModbusClient_0x0A_GatewayPathUnavailable),
      ModbusExceptionCode.GatewayTargetDeviceFailedToRespond => new ModbusException(exceptionCode,
        ModbusErrorMessages.ModbusClient_0x0B_GatewayTargetDeviceFailedToRespond),
      _ => new ModbusException(exceptionCode,
        string.Format(ModbusErrorMessages.ModbusClient_Unknown_Error, (int)exceptionCode))
    };
  }
}

/// <summary>
///   Modbus 错误消息常量。
///   包含所有标准化 Modbus 异常的中文描述。
/// </summary>
public static class ModbusErrorMessages
{
  // ReSharper disable InconsistentNaming

  /// <summary>
  ///   异常码 0x01（非法功能码 IllegalFunction）的错误描述。
  /// </summary>
  public const string ModbusClient_0x01_IllegalFunction =
    "接收到的功能码对服务器是不可执行的操作。这可能是因为功能码仅适用于较新设备，而所选单元未实现该功能。也可能表明服务器处于错误状态无法处理此类请求，例如服务器未配置时被要求返回寄存器值。";


  /// <summary>
  ///   异常码 0x02（非法数据地址 IllegalDataAddress）的错误描述。
  /// </summary>
  public const string ModbusClient_0x02_IllegalDataAddress = "查询中接收的数据地址对服务器是不可允许的地址。具体来说，参考编号和传输长度的组合无效。";

  /// <summary>
  ///   异常码 0x03（非法数据值 IllegalDataValue）的错误描述。
  /// </summary>
  public const string ModbusClient_0x03_IllegalDataValue = "查询数据字段中包含的值对服务器是不可允许的值。这表明复杂请求的其余部分存在结构错误，例如隐式长度不正确。";

  /// <summary>
  ///   异常码 0x03（非法数据值）——寄存器数量超出 0x7B(123) 上限的错误描述。
  /// </summary>
  public const string ModbusClient_0x03_IllegalDataValue_0x7B =
    "寄存器数量超出范围(1..123)。请确保至少请求一个寄存器。如果使用通用重载方法，请注意单个寄存器由2个字节组成。例如，如果请求1个int32值，这将导致读取2个寄存器的操作。";

  /// <summary>
  ///   异常码 0x03（非法数据值）——寄存器数量超出 0x7D(125) 上限的错误描述。
  /// </summary>
  public const string ModbusClient_0x03_IllegalDataValue_0x7D =
    "寄存器数量超出范围(1..125)。请确保至少请求一个寄存器。如果使用通用重载方法，请注意单个寄存器由2个字节组成。例如，如果请求1个int32值，这将导致读取2个寄存器的操作。";

  /// <summary>
  ///   异常码 0x03（非法数据值）——线圈数量超出 0x7D0(2000) 上限的错误描述。
  /// </summary>
  public const string ModbusClient_0x03_IllegalDataValue_0x7D0 = "线圈数量超出范围(1..2000)。";

  /// <summary>
  ///   异常码 0x04（服务器设备故障 ServerDeviceFailure）的错误描述。
  /// </summary>
  public const string ModbusClient_0x04_ServerDeviceFailure = "服务器尝试执行请求操作时发生不可恢复的错误。";

  /// <summary>
  ///   异常码 0x05（确认 Acknowledge）的错误描述。
  /// </summary>
  public const string ModbusClient_0x05_Acknowledge = "服务器已接受请求并在处理中，但需要较长时间才能完成。";

  /// <summary>
  ///   异常码 0x06（服务器设备忙 ServerDeviceBusy）的错误描述。
  /// </summary>
  public const string ModbusClient_0x06_ServerDeviceBusy = "服务器正忙于处理长时间的程序命令。";

  /// <summary>
  ///   异常码 0x08（内存奇偶校验错误 MemoryParityError）的错误描述。
  /// </summary>
  public const string ModbusClient_0x08_MemoryParityError = "服务器尝试读取记录文件时，检测到内存奇偶校验错误。";

  /// <summary>
  ///   异常码 0x0A（网关路径不可用 GatewayPathUnavailable）的错误描述。
  /// </summary>
  public const string ModbusClient_0x0A_GatewayPathUnavailable = "网关无法为处理请求分配从输入端口到输出端口的内部通信路径。";

  /// <summary>
  ///   异常码 0x0B（网关目标设备无响应 GatewayTargetDeviceFailedToRespond）的错误描述。
  /// </summary>
  public const string ModbusClient_0x0B_GatewayTargetDeviceFailedToRespond = "未从目标设备获得响应";

  /// <summary>
  ///   数组长度必须等于两个字节的错误描述。
  /// </summary>
  public const string ModbusClient_ArrayLengthMustBeEqualToTwo = "数组长度必须等于两个字节。";

  /// <summary>
  ///   数组长度必须大于两个字节且为偶数的错误描述。
  /// </summary>
  public const string ModbusClient_ArrayLengthMustBeGreaterThanTwoAndEven = "数组长度必须大于两个字节且为偶数。";

  /// <summary>
  ///   从服务器接收的异常代码无效的错误描述。
  /// </summary>
  public const string ModbusClient_InvalidExceptionCode = "从服务器接收的异常代码无效。";

  /// <summary>
  ///   协议标识符无效的错误描述。
  /// </summary>
  public const string ModbusClient_InvalidProtocolIdentifier = "协议标识符无效。";

  /// <summary>
  ///   响应功能码无效的错误描述。
  /// </summary>
  public const string ModbusClient_InvalidResponseFunctionCode = "响应的功能代码无效。";

  /// <summary>
  ///   响应消息长度无效的错误描述。
  /// </summary>
  public const string ModbusClient_InvalidResponseMessageLength = "响应消息长度无效。";

  /// <summary>
  ///   单元标识符无效的错误描述（客户端，允许 0 广播）。
  /// </summary>
  public const string ModbusClient_InvalidUnitIdentifier = "单元标识符无效。有效节点地址范围为0-247。使用地址'0'可向所有可用服务器广播写入命令。";

  /// <summary>
  ///   数量必须为正整数的错误描述。
  /// </summary>
  public const string ModbusClient_QuantityMustBePositiveInteger = "数量必须是正整数。请选择'count'参数使其请求偶数个字节。";

  /// <summary>
  ///   TCP 连接意外关闭的错误描述。
  /// </summary>
  public const string ModbusClient_TcpConnectionClosedUnexpectedly = "TCP连接意外关闭。";

  /// <summary>
  ///   TCP 连接超时的错误描述。
  /// </summary>
  public const string ModbusClient_TcpConnectTimeout = "无法在指定时间内连接。";

  /// <summary>
  ///   未知 Modbus 错误的错误描述模板（{0} 为异常码）。
  /// </summary>
  public const string ModbusClient_Unknown_Error = "接收到未知的{0} Modbus错误。";

  /// <summary>
  ///   单元标识符无效的错误描述（服务器，有效范围 1-247）。
  /// </summary>
  public const string ModbusServer_InvalidUnitIdentifier = "单元标识符无效。有效节点地址范围为1-247。";

  /// <summary>
  ///   未找到指定单元标识符的错误描述。
  /// </summary>
  public const string ModbusServer_UnitIdentifierNotFound = "未找到指定单元标识符对应的单元。";

  /// <summary>
  ///   TCP 请求处理器无可用有效请求的错误描述。
  /// </summary>
  public const string ModbusTcpRequestHandler_NoValidRequestAvailable = "没有可用的有效请求。";

  /// <summary>
  ///   广播使用无效的错误描述（单元标识符 0 仅用于写操作）。
  /// </summary>
  public const string Modbus_InvalidUseOfBroadcast = "广播使用无效：单元标识符'0'只能用于写操作。";

  /// <summary>
  ///   ushort 取值无效的错误描述（有效范围 0-65535）。
  /// </summary>
  public const string Modbus_InvalidValueUShort = "该值无效。有效值范围是0-65535。";
  // ReSharper restore InconsistentNaming
}
