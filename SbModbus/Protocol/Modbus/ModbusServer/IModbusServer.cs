using SbModbus.Transports;

using SbModbus.Compatibility;

namespace SbModbus.Protocol.Modbus.ModbusServer;

/// <summary>
///   Modbus 服务器 — 管理多个传输层会话，共享数据存储和写事件处理器
/// </summary>
public interface IModbusServer : IDisposable
{
  /// <summary>
  ///   所有活跃会话的只读列表
  /// </summary>
  public IReadOnlyList<ITransport> Sessions { get; }

  /// <summary>
  ///   服务器是否正在运行
  /// </summary>
  public bool IsRunning { get; }

  /// <summary>
  ///   线圈
  /// </summary>
  public ModbusCoils Coils { get; }

  /// <summary>
  ///   离散输入
  /// </summary>
  public ModbusCoils DiscreteInputs { get; }

  /// <summary>
  ///   保持寄存器（读/写）
  /// </summary>
  public ModbusRegisters HoldingRegisters { get; }

  /// <summary>
  ///   输入寄存器（只读）
  /// </summary>
  public ModbusRegisters InputRegisters { get; }

  /// <summary>
  ///   站号列表
  /// </summary>
  public SortedSet<byte> UnitIdentifier { get; }

  /// <summary>启动服务器并绑定传输层服务器：注册站号（含广播地址 0）、订阅会话连接与断开事件、启动帧处理循环。</summary>
  /// <param name="server">Modbus 传输层服务器（TCP/RTU 等）。</param>
  /// <param name="ct">取消令牌。</param>
  /// <remarks>停止（<c>StopAsync</c>）或释放（<c>Dispose</c>）解除绑定，但不释放传输服务器，其生命周期由创建方管理。</remarks>
  public Task StartAsync(IModbusTransportServer server, CancellationToken ct = default);

  /// <summary>
  ///   停止服务器
  /// </summary>
  public Task StopAsync(CancellationToken ct = default);

  /// <summary>
  ///   会话连接时触发
  /// </summary>
  public event Action<ITransport>? OnSessionConnected;

  /// <summary>
  ///   会话断开时触发
  /// </summary>
  public event Action<ITransport>? OnSessionDisconnected;

  /// <summary>
  ///   注册线圈写事件
  /// </summary>
  public void AddHandler(ModbusCoilsWriteHandler handler);

  /// <summary>
  ///   取消线圈写事件
  /// </summary>
  public void RemoveHandler(ModbusCoilsWriteHandler handler);

  /// <summary>
  ///   注册寄存器写事件
  /// </summary>
  public void AddHandler(ModbusRegistersWriteHandler handler);

  /// <summary>
  ///   取消寄存器写事件
  /// </summary>
  public void RemoveHandler(ModbusRegistersWriteHandler handler);
}
