using SbModbus.Protocol.Modbus.ModbusClient;

using SbModbus.Compatibility;

namespace SbModbus.Protocol.Modbus;

/// <summary>
///   ModbusClient 和 Sid 的组合
/// </summary>
public record ModbusClientAndSid(IModbusClient ModbusClient, byte Sid = 1);
