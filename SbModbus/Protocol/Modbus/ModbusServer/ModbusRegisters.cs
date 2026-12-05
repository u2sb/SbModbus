using System.Runtime.InteropServices;
using Sb.Extensions.System;

using SbModbus.Compatibility;

namespace SbModbus.Protocol.Modbus.ModbusServer;

/// <summary>
///   Modbus 寄存器存储
/// </summary>
public class ModbusRegisters
{
  // 寄存器地址空间 0..65535（65536 个），每个 2 字节
  private readonly byte[] _data = new byte[(ushort.MaxValue + 1) * 2];
  private readonly Lock _lock = new();

  /// <summary>
  ///   获取寄存器数据的独占锁；句柄释放时解锁。
  /// </summary>
  /// <returns>已锁定的寄存器访问句柄，使用后需释放</returns>
  /// <remarks>临界区是纯内存操作，用同步锁；句柄必须与获取在同一线程上释放，不要跨 await 持有。</remarks>
  public LockedModbusRegisters Lock()
  {
#if NET9_0_OR_GREATER
    _lock.Enter();
#else
    Monitor.Enter(_lock);
#endif
    return new LockedModbusRegisters(_data, _lock);
  }

  /// <summary>
  ///   已锁定的寄存器访问句柄，释放时解锁。
  /// </summary>
  public readonly struct LockedModbusRegisters : IDisposable
  {
    private readonly Lock? _owner;
    private readonly byte[] _data;

    internal LockedModbusRegisters(byte[] data, Lock owner)
    {
      _data = data;
      _owner = owner;
    }

    /// <summary>
    ///   释放锁。
    /// </summary>
    public void Dispose()
    {
#if NET9_0_OR_GREATER
      _owner?.Exit();
#else
      Monitor.Exit(_owner!);
#endif
    }

    /// <summary>
    ///   寄存器数据的字节视图。
    /// </summary>
    public Span<byte> Data => _data.AsSpan();

    /// <summary>按寄存器索引获取或设置 16 位寄存器值。</summary>
    /// <param name="index">寄存器索引。</param>
    /// <returns>寄存器值。</returns>
    /// <remarks>应用端便利 API，按本机字节序（小端）读写数值；通信层不经过此索引器，对寄存器数据零字节序处理、原样传输。需与设备按特定字节序交换数据时直接操作 <see cref="Data" /> 原始字节。</remarks>
    public ushort this[int index]
    {
      get => Data[(index * 2)..].ToUInt16();
      set
      {
        var temp = value;
#if NET7_0_OR_GREATER
        MemoryMarshal.Write(Data[(index * 2)..], in temp);
#else
        MemoryMarshal.Write(Data[(index * 2)..], ref temp);
#endif
      }
    }
  }
}

/// <summary>
///   Modbus 寄存器写事件参数
/// </summary>
public readonly struct ModbusRegistersHandlerArgs
{
  /// <summary>
  ///   创建寄存器写事件参数并保存写入前的旧数据快照。
  /// </summary>
  /// <param name="data">已锁定的寄存器数据</param>
  /// <param name="offset">写入起始寄存器偏移</param>
  /// <param name="count">写入的寄存器数量</param>
  public ModbusRegistersHandlerArgs(ModbusRegisters.LockedModbusRegisters data, int offset, int count)
  {
    Data = data;
    _oldData = data.Data.Slice(offset * 2, count * 2).ToArray();
  }

  private readonly byte[] _oldData;

  /// <summary>
  ///   旧数据（字节视图，已做偏移，索引 0 对应寄存器 offset）
  /// </summary>
  public ReadOnlySpan<byte> OldData => _oldData;

  /// <summary>
  ///   当前锁定的寄存器数据
  /// </summary>
  public ModbusRegisters.LockedModbusRegisters Data { get; }
}

/// <summary>
///   ModbusRegisters 写事件处理器
/// </summary>
public class ModbusRegistersWriteHandler(int start, int count, Action<ModbusRegistersHandlerArgs> action)
{
  /// <summary>
  ///   监听的起始寄存器地址。
  /// </summary>
  public int Start { get; init; } = start;

  /// <summary>
  ///   监听的寄存器数量。
  /// </summary>
  public int Count { get; init; } = count;

  /// <summary>
  ///   寄存器写入时触发的回调。
  /// </summary>
  public Action<ModbusRegistersHandlerArgs> Action { get; init; } = action;
}
