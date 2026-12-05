using SbModbus.Protocol.Modbus.ModbusClient;

using SbModbus.Compatibility;

namespace SbModbus.Protocol.Modbus;

/// <summary>
///   Modbus 观察帧回调（监听模式）。
/// </summary>
/// <param name="sender">触发事件的监听客户端（如 <see cref="ModbusRtuClient" />）。</param>
/// <param name="response">观察到的帧（<see cref="ModbusResponse" />：请求方向 Status=Requesting，响应方向 Status=Success）。</param>
public delegate void ModbusObservedHandler(ModbusRtuClient sender, ModbusResponse response);
