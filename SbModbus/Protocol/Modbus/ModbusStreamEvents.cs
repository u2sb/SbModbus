using SbModbus.Protocol.Modbus.ModbusClient;

using SbModbus.Compatibility;

namespace SbModbus.Protocol.Modbus;

/// <summary>
///   表示当通信通道传输数据时触发的回调方法
/// </summary>
/// <param name="sender">触发事件的传输对象</param>
/// <param name="data">接收到的只读数据内存块</param>
public delegate void ModbusClientHandler(IModbusClient sender, ReadOnlyMemory<byte> data);

/// <summary>通信通道传输数据时触发的异步回调。</summary>
/// <param name="sender">触发事件的传输对象。</param>
/// <param name="data">接收到的只读数据内存块。</param>
/// <param name="ct">取消令牌。</param>
/// <returns>异步操作任务。</returns>
public delegate Task ModbusClientAsyncHandler(IModbusClient sender, ReadOnlyMemory<byte> data, CancellationToken ct);

/// <summary>状态改变时触发的回调。</summary>
/// <typeparam name="T">状态类型。</typeparam>
/// <param name="sender">触发事件的传输对象。</param>
/// <param name="state">新状态。</param>
public delegate void ModbusStreamStateHandler<in T>(IModbusClient sender, T state);
