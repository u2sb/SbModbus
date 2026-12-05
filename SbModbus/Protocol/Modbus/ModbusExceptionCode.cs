namespace SbModbus.Protocol.Modbus;

/// <summary>
///   指定 Modbus 异常类型。
/// </summary>
public enum ModbusExceptionCode : byte
{
  /// <summary>
  ///   没有错误：仅供服务端使用，表示不向客户端返回异常。
  /// </summary>
  Ok = 0x00,

  /// <summary>
  ///   功能码无效：查询中的功能码不是服务端允许执行的操作。
  /// </summary>
  IllegalFunction = 0x01,

  /// <summary>
  ///   地址无效：查询中的数据地址不是服务端允许的地址。
  /// </summary>
  IllegalDataAddress = 0x02,

  /// <summary>
  ///   数据值无效：查询数据域中的值对服务端无效。
  /// </summary>
  IllegalDataValue = 0x03,

  /// <summary>
  ///   设备故障：服务端执行请求操作时发生不可恢复的错误。
  /// </summary>
  ServerDeviceFailure = 0x04,

  /// <summary>
  ///   已接受：与编程命令配合使用，服务端已接受请求并正在处理，但需要较长时间才能完成。
  /// </summary>
  Acknowledge = 0x05,

  /// <summary>
  ///   设备忙：与编程命令配合使用，服务端正在执行长时长的程序命令。
  /// </summary>
  ServerDeviceBusy = 0x06,

  /// <summary>
  ///   存储奇偶校验错误：与功能码 20/21 及引用类型 6 配合使用，表示扩展文件区未通过一致性检查。
  /// </summary>
  MemoryParityError = 0x8,

  /// <summary>
  ///   网关路径不可用：网关未能为请求分配从输入端口到输出端口的内部通信路径。
  /// </summary>
  GatewayPathUnavailable = 0x0A,

  /// <summary>
  ///   目标设备无响应：网关未获得目标设备的响应。
  /// </summary>
  GatewayTargetDeviceFailedToRespond = 0x0B
}
