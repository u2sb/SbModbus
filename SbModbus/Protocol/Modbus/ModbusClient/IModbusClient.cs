using Sb.Extensions.System;
using SbModbus.Transports;

using SbModbus.Compatibility;

namespace SbModbus.Protocol.Modbus.ModbusClient;

/// <summary>
///   Modbus 客户端 — 协议租户模型。
///   客户端不拥有底层传输连接：一个 <see cref="ITransport" /> 可被多个客户端共享（如 RTU 多从站轮询），连接生命周期由创建方管理，客户端 <c>Dispose</c> 不释放传输。
///   <see cref="DiffSidIntervalTime" /> 是每客户端实例的状态，只保证"同一客户端轮询多个站号"时不同站号之间保持间隔；共享同一连接的其他客户端实例各自维护独立状态，本层不做跨实例共享仲裁。
/// </summary>
public interface IModbusClient : IDisposable
{
  /// <summary>
  ///   只读访问共享连接。设计约束：
  ///   同一客户端轮询多个站号时用 <see cref="DiffSidIntervalTime" /> 保证最小间隔；
  ///   客户端不拥有连接，<c>Dispose</c> 不释放传输，连接生命周期由创建方管理；
  ///   不应绕过协议层直接 Write / Read，否则破坏请求-响应配对与锁纪律。
  /// </summary>
  public ITransport? ModbusTransport { get; }

  /// <summary>
  ///   单次请求的总尝试次数（含首次发送）。大于等于 1；0 或负数按 1 处理，即关闭重试。
  /// </summary>
  public int RetryCount { get; set; }

  /// <summary>
  ///   是否连接
  /// </summary>
  public bool IsConnected { get; }

  /// <summary>
  ///   不同站号之间的最小通信间隔（毫秒），0 表示不启用延时（默认）。
  ///   只对"同一客户端轮询多个站号"生效，同一站号的连续命令不等待；间隔从上一站号请求完成时起算；共享连接的其他客户端实例不参与该计时。
  /// </summary>
  public int DiffSidIntervalTime { get; set; }

  /// <summary>
  ///   本客户端收到完整响应帧时触发（拉取模式下仅本客户端请求的响应帧）。
  ///   与传输层 <see cref="SbModbus.Transports.ITransportIO.OnDataReceived" />（原始字节流）不同，此处为协议层帧事件；共享连接时各客户端只收到自己请求的帧。
  /// </summary>
  public event ModbusClientHandler OnFrameReceived;

  /// <summary>
  ///   本客户端收到完整响应帧时触发（异步）。
  ///   只有真正异步处理时才建议使用此事件，以免阻塞接收线程，简单处理请使用同步事件
  /// </summary>
  public event ModbusClientAsyncHandler OnFrameReceivedAsync;

  /// <summary>
  ///   本客户端发出请求帧时触发。
  ///   与传输层 <see cref="SbModbus.Transports.ITransportIO.OnDataSent" />（原始字节流）不同，此处为协议层帧事件。
  /// </summary>
  public event ModbusClientHandler OnFrameSent;

  /// <summary>
  ///   本客户端发出请求帧时触发（异步）。
  ///   只有真正异步处理时才建议使用此事件，以免阻塞接收线程，简单处理请使用同步事件
  /// </summary>
  public event ModbusClientAsyncHandler OnFrameSentAsync;

  /// <summary>
  ///   连接状态改变时触发（转发自共享传输；共享连接时所有客户端同时收到）。
  /// </summary>
  public event ModbusStreamStateHandler<bool>? OnConnectStateChanged;

  /// <summary>
  ///   读取线圈 FC01。
  /// </summary>
  /// <param name="unitIdentifier">单元标识符（站号）。</param>
  /// <param name="startingAddress">起始地址。</param>
  /// <param name="count">线圈数量。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>线圈位视图（<see cref="BitMemory.Length" /> = <paramref name="count" />，LSB0 位图；底层 <see cref="BitMemory.Memory" /> 为响应位图字节）。</returns>
  /// <exception cref="ModbusException">协议校验失败或设备返回异常响应。</exception>
  public ValueTask<BitMemory> ReadCoilsAsync(int unitIdentifier, int startingAddress, int count,
    CancellationToken ct = default);

  /// <summary>
  ///   读取离散输入 FC02。
  /// </summary>
  /// <param name="unitIdentifier">单元标识符（站号）。</param>
  /// <param name="startingAddress">起始地址。</param>
  /// <param name="count">离散输入数量。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>离散输入位视图（<see cref="BitMemory.Length" /> = <paramref name="count" />，LSB0 位图）。</returns>
  /// <exception cref="ModbusException">协议校验失败或设备返回异常响应。</exception>
  public ValueTask<BitMemory> ReadDiscreteInputsAsync(int unitIdentifier, int startingAddress, int count,
    CancellationToken ct = default);

  /// <summary>
  ///   读取保持寄存器 FC03。
  /// </summary>
  /// <param name="unitIdentifier">单元标识符（站号）。</param>
  /// <param name="startingAddress">起始地址。</param>
  /// <param name="count">寄存器数量。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>寄存器数据（不含帧头尾）。</returns>
  /// <exception cref="ModbusException">协议校验失败或设备返回异常响应。</exception>
  public ValueTask<ReadOnlyMemory<byte>> ReadHoldingRegistersAsync(int unitIdentifier, int startingAddress, int count,
    CancellationToken ct = default);

  /// <summary>
  ///   读取输入寄存器 FC04。
  /// </summary>
  /// <param name="unitIdentifier">单元标识符（站号）。</param>
  /// <param name="startingAddress">起始地址。</param>
  /// <param name="count">寄存器数量。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>寄存器数据（不含帧头尾）。</returns>
  /// <exception cref="ModbusException">协议校验失败或设备返回异常响应。</exception>
  public ValueTask<ReadOnlyMemory<byte>> ReadInputRegistersAsync(int unitIdentifier, int startingAddress, int count,
    CancellationToken ct = default);

  /// <summary>
  ///   写入单个线圈 FC05。
  /// </summary>
  /// <param name="unitIdentifier">单元标识符（站号）。</param>
  /// <param name="startingAddress">起始地址。</param>
  /// <param name="value">线圈值。</param>
  /// <param name="ct">取消令牌。</param>
  /// <exception cref="ModbusException">协议校验失败或设备返回异常响应。</exception>
  public ValueTask WriteSingleCoilAsync(int unitIdentifier, int startingAddress, bool value,
    CancellationToken ct = default);

  /// <summary>
  ///   写入单个线圈 FC05（原始数据重载）。
  /// </summary>
  /// <param name="unitIdentifier">单元标识符（站号）。</param>
  /// <param name="startingAddress">起始地址。</param>
  /// <param name="data">原始数据负载。</param>
  /// <param name="ct">取消令牌。</param>
  /// <exception cref="ModbusException">协议校验失败或设备返回异常响应。</exception>
  public ValueTask WriteSingleCoilAsync(int unitIdentifier, int startingAddress, ReadOnlyMemory<byte> data,
    CancellationToken ct = default);

  /// <summary>
  ///   写入单个寄存器 FC06（原始数据重载）。
  /// </summary>
  /// <param name="unitIdentifier">单元标识符（站号）。</param>
  /// <param name="startingAddress">起始地址。</param>
  /// <param name="data">寄存器数据字节。</param>
  /// <param name="ct">取消令牌。</param>
  /// <exception cref="ModbusException">协议校验失败或设备返回异常响应。</exception>
  public ValueTask WriteSingleRegisterAsync(int unitIdentifier, int startingAddress, ReadOnlyMemory<byte> data,
    CancellationToken ct = default);

  /// <summary>
  ///   写入单个寄存器 FC06。
  /// </summary>
  /// <param name="unitIdentifier">单元标识符（站号）。</param>
  /// <param name="startingAddress">起始地址。</param>
  /// <param name="value">寄存器值。</param>
  /// <param name="useBigEndianMode">是否使用大端序。</param>
  /// <param name="ct">取消令牌。</param>
  /// <exception cref="ModbusException">协议校验失败或设备返回异常响应。</exception>
  public ValueTask WriteSingleRegisterAsync(int unitIdentifier, int startingAddress, ushort value,
    bool useBigEndianMode = true,
    CancellationToken ct = default);

  /// <summary>
  ///   写入单个寄存器 FC06。
  /// </summary>
  /// <param name="unitIdentifier">单元标识符（站号）。</param>
  /// <param name="startingAddress">起始地址。</param>
  /// <param name="value">寄存器值。</param>
  /// <param name="useBigEndianMode">是否使用大端序。</param>
  /// <param name="ct">取消令牌。</param>
  /// <exception cref="ModbusException">协议校验失败或设备返回异常响应。</exception>
  public ValueTask WriteSingleRegisterAsync(int unitIdentifier, int startingAddress, short value,
    bool useBigEndianMode = true,
    CancellationToken ct = default);

  /// <summary>
  ///   写入多个线圈 FC15。
  /// </summary>
  /// <param name="unitIdentifier">单元标识符（站号）。</param>
  /// <param name="startingAddress">起始地址。</param>
  /// <param name="quantity">线圈数量。</param>
  /// <param name="data">线圈位打包字节数据。</param>
  /// <param name="ct">取消令牌。</param>
  /// <exception cref="ModbusException">协议校验失败或设备返回异常响应。</exception>
  public ValueTask WriteMultipleCoilsAsync(int unitIdentifier, int startingAddress, int quantity,
    ReadOnlyMemory<byte> data, CancellationToken ct = default);

  /// <summary>
  ///   写入多个寄存器 FC16。
  /// </summary>
  /// <param name="unitIdentifier">单元标识符（站号）。</param>
  /// <param name="startingAddress">起始地址。</param>
  /// <param name="data">寄存器数据字节。</param>
  /// <param name="ct">取消令牌。</param>
  /// <exception cref="ModbusException">协议校验失败或设备返回异常响应。</exception>
  public ValueTask WriteMultipleRegistersAsync(int unitIdentifier, int startingAddress, ReadOnlyMemory<byte> data,
    CancellationToken ct = default);

  /// <summary>
  ///   写入多个寄存器 FC16（泛型重载）。
  /// </summary>
  /// <param name="unitIdentifier">单元标识符（站号）。</param>
  /// <param name="startingAddress">起始地址。</param>
  /// <param name="data">寄存器数据。</param>
  /// <param name="useBigEndianMode">是否使用大端序。</param>
  /// <param name="ct">取消令牌。</param>
  /// <exception cref="ModbusException">协议校验失败或设备返回异常响应。</exception>
  public ValueTask WriteMultipleRegistersAsync<T>(int unitIdentifier, int startingAddress, T data,
    bool useBigEndianMode = true, CancellationToken ct = default) where T : unmanaged;
}
