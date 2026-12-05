using Sb.Extensions.System;

using SbModbus.Compatibility;

namespace SbModbus.Protocol.Modbus.ModbusServer;

/// <summary>
///   Modbus 线圈存储
/// </summary>
public class ModbusCoils
{
  /// <summary>线圈容量（65536 个 = 8192 字节位图）。</summary>
  public const int MaxCount = ushort.MaxValue + 1;

  // 线圈地址空间 0..65535（65536 位），按位存储
  private readonly byte[] _data = new byte[MaxCount / 8];
  private readonly Lock _lock = new();

  /// <summary>
  ///   获取线圈数据的独占锁；句柄释放时解锁。
  /// </summary>
  /// <returns>已锁定的线圈访问句柄，使用后需释放</returns>
  /// <remarks>临界区是纯内存操作，用同步锁；句柄必须与获取在同一线程上释放，不要跨 await 持有。</remarks>
  public LockedModbusCoils Lock()
  {
#if NET9_0_OR_GREATER
    _lock.Enter();
#else
    Monitor.Enter(_lock);
#endif
    return new LockedModbusCoils(_data, _lock);
  }

  /// <summary>
  ///   已锁定的线圈访问句柄，释放时解锁。
  /// </summary>
  public readonly struct LockedModbusCoils : IDisposable
  {
    private readonly Lock? _owner;
    private readonly byte[] _data;

    internal LockedModbusCoils(byte[] data, Lock owner)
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
    ///   线圈数据的位视图（<see cref="BitMemory.Length" /> = <see cref="MaxCount" />，LSB0）。
    ///   零拷贝包装存储 <c>byte[]</c>；仅在持有锁的生命周期内访问。
    /// </summary>
    public BitSpan Data => new(_data, MaxCount);

    /// <summary>
    ///   按位索引获取或设置线圈状态。
    /// </summary>
    /// <param name="index">线圈位索引</param>
    /// <returns>线圈状态</returns>
    public bool this[int index]
    {
      get => Data.Get(index);
      set => Data.Set(index, value);
    }
  }
}

/// <summary>
///   Modbus 线圈写事件参数
/// </summary>
public readonly struct ModbusCoilsHandlerArgs
{
  /// <summary>
  ///   创建线圈写事件参数并保存写入前的旧数据快照。
  /// </summary>
  /// <param name="data">已锁定的线圈数据</param>
  /// <param name="offset">写入起始偏移</param>
  /// <param name="count">写入的线圈数量</param>
  public ModbusCoilsHandlerArgs(ModbusCoils.LockedModbusCoils data, int offset, int count)
  {
    Data = data;
    _count = count;
    _oldData = new byte[(count + 7) >> 3];
    // 位视图 API：源 BitMemory 从 offset 起的 count 位按 LSB0 打包到目标 [0,count)；
    // 目标 _oldData 是新分配的零数组，故“不整段 Clear”逐位等价。
    data.Data.CopyBits(_oldData.AsSpan(), offset, count);
  }

  private readonly byte[] _oldData;
  private readonly int _count;

  /// <summary>
  ///   旧数据位视图（<see cref="BitMemory.Length" /> = 写入线圈数；索引 0 对应 offset）。
  /// </summary>
  public BitMemory OldData => new(_oldData.AsMemory(), _count);

  /// <summary>
  ///   当前锁定的线圈数据
  /// </summary>
  public ModbusCoils.LockedModbusCoils Data { get; }
}

/// <summary>
///   ModbusCoils 写事件处理器
/// </summary>
public class ModbusCoilsWriteHandler(int start, int count, Action<ModbusCoilsHandlerArgs> action)
{
  /// <summary>
  ///   监听的起始线圈地址。
  /// </summary>
  public int Start { get; init; } = start;

  /// <summary>
  ///   监听的线圈数量。
  /// </summary>
  public int Count { get; init; } = count;

  /// <summary>
  ///   线圈写入时触发的回调。
  /// </summary>
  public Action<ModbusCoilsHandlerArgs> Action { get; init; } = action;
}
