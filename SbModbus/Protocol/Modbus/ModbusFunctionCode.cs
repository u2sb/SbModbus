namespace SbModbus.Protocol.Modbus;

/// <summary>
///   指定请求 Modbus 服务器执行的操作。
/// </summary>
public enum ModbusFunctionCode : byte
{
  // 0 类（一致性等级，数据访问类基础功能）

  /// <summary>
  ///   读保持寄存器：读取远程设备中一段连续保持寄存器的内容。
  /// </summary>
  ReadHoldingRegisters = 0x03, // FC03

  /// <summary>
  ///   写多个寄存器：向远程设备写入一段连续寄存器（1~123 个）。
  /// </summary>
  WriteMultipleRegisters = 0x10, // FC16

  // 1 类
  
  /// <summary>
  ///   读线圈：读取远程设备中 1~2000 个连续线圈的状态。
  /// </summary>
  ReadCoils = 0x01, // FC01

  /// <summary>
  ///   读离散输入：读取远程设备中 1~2000 个连续离散输入的状态。
  /// </summary>
  ReadDiscreteInputs = 0x02, // FC02

  /// <summary>
  ///   读输入寄存器：读取远程设备中 1~125 个连续输入寄存器。
  /// </summary>
  ReadInputRegisters = 0x04, // FC04

  /// <summary>
  ///   写单线圈：把远程设备的一个输出置为 ON 或 OFF。
  /// </summary>
  WriteSingleCoil = 0x05, // FC05

  /// <summary>
  ///   写单个保持寄存器：写入远程设备的一个保持寄存器。
  /// </summary>
  WriteSingleRegister = 0x06, // FC06

  /// <summary>
  ///   读异常状态：读取远程设备的 8 个异常状态输出内容。
  /// </summary>
  ReadExceptionStatus = 0x07, // FC07 (Serial Line only)

  // 2 类

  /// <summary>
  ///   写多个线圈：把远程设备中一组连续线圈强制置为 ON 或 OFF。
  /// </summary>
  WriteMultipleCoils = 0x0F, // FC15

  /// <summary>
  ///   读文件记录（未实现）：执行文件记录读取。
  /// </summary>
  ReadFileRecord = 0x14, // FC20

  /// <summary>
  ///   写文件记录（未实现）：执行文件记录写入。
  /// </summary>
  WriteFileRecord = 0x15, // FC21

  /// <summary>
  ///   掩码写寄存器：用 AND 掩码、OR 掩码与寄存器当前值组合修改指定保持寄存器。
  /// </summary>
  MaskWriteRegister = 0x16, // FC22

  /// <summary>
  ///   读写多个寄存器：在单个事务中组合一次读与一次写，先写后读。
  /// </summary>
  ReadWriteMultipleRegisters = 0x17, // FC23

  /// <summary>
  ///   读 FIFO 队列：读取远程设备中寄存器 FIFO 队列的内容。
  /// </summary>
  ReadFifoQueue = 0x18, // FC24

  /// <summary>
  ///   错误标志：加到其它功能码上表示操作出错。
  /// </summary>
  Error = 0x80 // FC128
}
