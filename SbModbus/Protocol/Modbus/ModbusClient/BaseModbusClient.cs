using Sb.Extensions.System;
using SbModbus.Protocol.Bus;
using SbModbus.Transports;
using SbModbus.Transports.Utils;
using CommunityToolkit.Diagnostics;

using SbModbus.Compatibility;

namespace SbModbus.Protocol.Modbus.ModbusClient;

/// <summary>
///   Modbus 客户端抽象基类。
///   提供公共的事件触发、数据校验、设备标识符间隔延时等基础功能。
/// </summary>
public abstract class BaseModbusClient : IModbusClient
{
  /// <summary>
  ///   初始化 Modbus 客户端，绑定传输层并注册连接状态变更事件。
  ///   客户端按需拉取：数据进入传输环形缓冲区，由请求-响应循环显式消费；同一连接可被多个客户端共享（各自轮询不同站号）。
  /// </summary>
  /// <param name="transport">底层传输实例。</param>
  protected BaseModbusClient(ITransport transport)
  {
    ModbusTransport = transport;
    ReadTimeout = ModbusTransport.ReadTimeout;
    WriteTimeout = ModbusTransport.WriteTimeout;

    ModbusTransport.OnConnectStateChanged -= StreamOnConnectStateChanged;
    ModbusTransport.OnConnectStateChanged += StreamOnConnectStateChanged;
  }

  /// <summary>
  ///   读取超时时间（毫秒）。单次请求中等待响应的最长时长，超时以取消方式中止读取。
  ///   共享同一传输时，该时长同时约束等待传输锁的时间（0 表示不启用超时）。
  /// </summary>
  public int ReadTimeout { get; set; }

  /// <summary>
  ///   写入超时时间（毫秒）。单次请求中发送请求的最长时长，超时以取消方式中止写入。
  /// </summary>
  public int WriteTimeout { get; set; }

  /// <summary>
  ///   CRC 校验失败等可重试协议异常（<see cref="ModbusException.IsRetryable" />）时是否自动重发同一请求。
  ///   默认 <see langword="false" />：校验失败立即抛出。串口 / 电磁干扰环境下偶发 CRC 错误时可开启：在 <see cref="RetryCount" /> 次尝试内重发，全部失败后抛出最近一次的异常。
  ///   协议性错误（非法地址、设备异常响应等）不受此开关影响，从不重试。
  /// </summary>
  public bool RetryOnCrcError { get; set; }

  /// <inheritdoc />
  public ITransport? ModbusTransport { get; }

  /// <summary>
  ///   单次请求的总尝试次数（含首次发送），默认 3。
  ///   大于等于 1；0 或负数按 1 处理，即关闭重试。
  /// </summary>
  public int RetryCount { get; set; } = 3;

  /// <inheritdoc />
  public bool IsConnected => ModbusTransport?.IsConnected ?? false;

  /// <inheritdoc />
  public int DiffSidIntervalTime { get; set; } = 0;

  /// <summary>
  ///   释放协议层资源（退订连接状态事件、清空帧事件处理器）。
  ///   不释放底层 <see cref="ModbusTransport" />：连接由创建方管理，可被多个客户端共享。
  /// </summary>
  public void Dispose()
  {
    try
    {
      if (ModbusTransport != null)
      {
        ModbusTransport.OnConnectStateChanged -= StreamOnConnectStateChanged;
      }
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogWarning(ex, $"Failed to unsubscribe OnConnectStateChanged during Dispose");
    }

    OnFrameReceived = null;
    OnFrameReceivedAsync = null;
    OnFrameSent = null;
    OnFrameSentAsync = null;
    OnConnectStateChanged = null;
    SbLogger.Instance.Logger?.ZLogInformation($"ModbusClient disposed");
  }

  #region 事件

  /// <inheritdoc />
  public event ModbusClientHandler? OnFrameReceived;

  /// <inheritdoc />
  public event ModbusClientAsyncHandler? OnFrameReceivedAsync;

  /// <inheritdoc />
  public event ModbusClientHandler? OnFrameSent;

  /// <inheritdoc />
  public event ModbusClientAsyncHandler? OnFrameSentAsync;

  /// <inheritdoc />
  public event ModbusStreamStateHandler<bool>? OnConnectStateChanged;

  /// <summary>
  ///   触发数据接收事件（同步 + 异步）。
  /// </summary>
  /// <param name="data">接收到的 Modbus 响应数据</param>
  protected async ValueTask DataReceivedAsync(ReadOnlyMemory<byte> data)
  {
    // 接收十六进制是解码层唯一的入向字节记录，降为 Trace 按需开启
    if (SbLogger.Instance.IsTraceEnabled)
    {
      SbLogger.Instance.Logger?.ZLogTrace($"Modbus response [{ModbusTransport?.GetTransportInfo()}]: {SbLogger.Instance.ToHexString(data.Span)}");
    }

    if (OnFrameReceived is null && OnFrameReceivedAsync is null)
    {
      return;
    }

    // 事件前复制一次，避免处理器持有复用或池化的接收缓冲被下一帧覆盖（仅在订阅时复制）。
    var payload = data.ToArray();

    if (OnFrameReceived is not null)
    {
      foreach (var handler in OnFrameReceived.GetInvocationList().Cast<ModbusClientHandler>())
      {
        try
        {
          handler(this, payload);
        }
        catch (Exception ex)
        {
          SbLogger.Instance.Logger?.ZLogError(ex, $"OnFrameReceived callback threw an exception");
        }
      }
    }

    if (OnFrameReceivedAsync is null)
    {
      return;
    }

    try
    {
      await OnDataTransportAsync(OnFrameReceivedAsync, payload).ConfigureAwait(false);
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogError(ex, $"OnFrameReceivedAsync callback threw an exception");
    }
  }

  /// <summary>
  ///   触发数据发送事件（同步 + 异步）。
  /// </summary>
  /// <param name="data">已发送的 Modbus 请求数据</param>
  protected async ValueTask DataSentAsync(ReadOnlyMemory<byte> data)
  {
    // 发送十六进制由传输层统一记录，协议层不重复
    if (OnFrameSent is null && OnFrameSentAsync is null)
    {
      return;
    }

    // 事件前复制一次，避免处理器持有复用或池化的发送缓冲被下一帧覆盖（仅在订阅时复制）。
    var payload = data.ToArray();

    if (OnFrameSent is not null)
    {
      foreach (var handler in OnFrameSent.GetInvocationList().Cast<ModbusClientHandler>())
      {
        try
        {
          handler(this, payload);
        }
        catch (Exception ex)
        {
          SbLogger.Instance.Logger?.ZLogError(ex, $"OnFrameSent callback threw an exception");
        }
      }
    }

    if (OnFrameSentAsync is null)
    {
      return;
    }

    try
    {
      await OnDataTransportAsync(OnFrameSentAsync, payload).ConfigureAwait(false);
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogError(ex, $"OnFrameSentAsync callback threw an exception");
    }
  }

  /// <summary>
  ///   并发执行所有注册的异步事件处理器。
  /// </summary>
  protected virtual async ValueTask OnDataTransportAsync(ModbusClientAsyncHandler handler, ReadOnlyMemory<byte> data,
    CancellationToken ct = default)
  {
    var tasks = handler.GetInvocationList()
      .Cast<ModbusClientAsyncHandler>()
      .Select(h => Task.Run(async () =>
      {
        try
        {
          await h.Invoke(this, data, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
          SbLogger.Instance.Logger?.ZLogError(ex, $"Async event handler threw an exception");
        }
      }, ct));

    await Task.WhenAll(tasks).ConfigureAwait(false);
  }

  /// <summary>
  ///   传输层连接状态变更时，转发到 Modbus 层的 OnConnectStateChanged 事件。
  /// </summary>
  private void StreamOnConnectStateChanged(ITransport sender, bool state) => OnConnectStateChanged?.Invoke(this, state);

  #endregion

  #region 通用公共方法

  /// <summary>
  ///   将 int 转为 byte 类型的单元标识符，超出 [0, 255] 时抛出异常。
  ///   Guard.IsInRange 的上界为排他，故此处使用两个含边界的校验。
  /// </summary>
  protected static byte ConvertByte(int unitIdentifier)
  {
    Guard.IsGreaterThanOrEqualTo(unitIdentifier, 0);
    Guard.IsLessThanOrEqualTo(unitIdentifier, byte.MaxValue);
    return unchecked((byte)unitIdentifier);
  }

  /// <summary>
  ///   将 int 转为 ushort，超出 [0, 65535] 时抛出异常。
  ///   Guard.IsInRange 的上界为排他，故此处使用两个含边界的校验。
  /// </summary>
  protected static ushort ConvertUshort(int value)
  {
    Guard.IsGreaterThanOrEqualTo(value, 0);
    Guard.IsLessThanOrEqualTo(value, ushort.MaxValue);
    return unchecked((ushort)value);
  }

  /// <summary>
  ///   验证 WriteSingleCoil 的数据是否为合法的 0xFF00 或 0x0000。
  /// </summary>
  /// <param name="data">2 字节线圈值</param>
  protected static void ValidateSingleCoilData(ReadOnlyMemory<byte> data)
  {
    if (data.Length != 2)
    {
      throw ModbusException.Throw("WriteSingleCoil payload length must be exactly 2 bytes.");
    }

    var isOn = data.Span[0] == 0xFF && data.Span[1] == 0x00;
    var isOff = data.Span[0] == 0x00 && data.Span[1] == 0x00;
    if (!isOn && !isOff)
    {
      throw ModbusException.Throw("WriteSingleCoil payload must be 0xFF00 (ON) or 0x0000 (OFF).");
    }
  }

  // 租户模型（上次站号 / 完成时间）：与 Bus 交换引擎共用；
  // requirePreviousCommunication=true 保证首个命令不因构造时间被误延时。
  private readonly BusTenantModel _tenantModel = new(requirePreviousCommunication: true);

  /// <summary>该客户端实例的租户模型（与内部 Bus 交换引擎共用）。</summary>
  private protected BusTenantModel TenantModel => _tenantModel;

  /// <summary>
  ///   记录当前通信的站号与完成时间，供下次不同站号间隔延时使用。
  /// </summary>
  protected void SetPreviousOverTime(byte sid) => _tenantModel.Record(sid);

  /// <summary>
  ///   若当前站号与上次不同，且距上次通信不足 <see cref="DiffSidIntervalTime" /> 毫秒，则等待剩余时间。
  ///   该状态是每客户端实例的，只覆盖"同一客户端轮询多个站号"的场景；共享同一 <see cref="ITransport" /> 的多个客户端实例各自维护状态、不互相感知（跨实例共享仲裁不做）。
  /// </summary>
  /// <param name="sid">目标设备站号。</param>
  /// <param name="ct">取消令牌。</param>
  protected async ValueTask WaitDiffSidIntervalTimeAsync(byte sid, CancellationToken ct = default) =>
    await _tenantModel.WaitAsync(DiffSidIntervalTime, sid, ct).ConfigureAwait(false);

  #endregion

  #region 子类需要实现的方法

  /// <summary>
  ///   发送请求数据并等待读取指定长度的响应，支持读取超时。
  /// </summary>
  /// <param name="data">要发送的请求数据。</param>
  /// <param name="length">期望读取的响应长度。</param>
  /// <param name="readTimeout">读取超时时间（毫秒）。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>读取到的响应数据。</returns>
  protected abstract ValueTask<Memory<byte>> WriteAndReadWithTimeoutAsync(ReadOnlyMemory<byte> data, int length,
    int readTimeout, CancellationToken ct = default);

  /// <summary>
  ///   读取寄存器（保持寄存器或输入寄存器）的通用实现。
  /// </summary>
  /// <param name="unitIdentifier">单元标识符（站号）。</param>
  /// <param name="functionCode">功能码（03 或 04）。</param>
  /// <param name="startingAddress">起始地址。</param>
  /// <param name="count">寄存器数量。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>寄存器数据（不含帧头尾）。</returns>
  protected abstract ValueTask<Memory<byte>> ReadRegistersAsync(int unitIdentifier, ModbusFunctionCode functionCode,
    int startingAddress, int count, CancellationToken ct = default);

  #endregion

  #region Modbus具体实现

  /// <inheritdoc />
  public abstract ValueTask<BitMemory> ReadCoilsAsync(int unitIdentifier, int startingAddress, int count,
    CancellationToken ct = default);

  /// <inheritdoc />
  public abstract ValueTask<BitMemory> ReadDiscreteInputsAsync(int unitIdentifier, int startingAddress,
    int count, CancellationToken ct = default);

  /// <inheritdoc />
  public async ValueTask<ReadOnlyMemory<byte>> ReadHoldingRegistersAsync(int unitIdentifier, int startingAddress,
    int count, CancellationToken ct = default)
  {
    return await ReadRegistersAsync(unitIdentifier, ModbusFunctionCode.ReadHoldingRegisters, startingAddress, count,
      ct).ConfigureAwait(false);
  }

  /// <inheritdoc />
  public async ValueTask<ReadOnlyMemory<byte>> ReadInputRegistersAsync(int unitIdentifier, int startingAddress,
    int count, CancellationToken ct = default)
  {
    return await ReadRegistersAsync(unitIdentifier, ModbusFunctionCode.ReadInputRegisters, startingAddress, count, ct)
      .ConfigureAwait(false);
  }

  /// <inheritdoc />
  public virtual ValueTask WriteSingleCoilAsync(int unitIdentifier, int startingAddress, bool value,
    CancellationToken ct = default)
  {
    var buffer = value ? [0xFF, 0x00] : "\0\0"u8.ToArray();
    return WriteSingleCoilAsync(unitIdentifier, startingAddress, buffer, ct);
  }

  /// <inheritdoc />
  public abstract ValueTask WriteSingleCoilAsync(int unitIdentifier, int startingAddress, ReadOnlyMemory<byte> data,
    CancellationToken ct = default);

  /// <inheritdoc />
  public abstract ValueTask WriteSingleRegisterAsync(int unitIdentifier, int startingAddress,
    ReadOnlyMemory<byte> data, CancellationToken ct = default);

  /// <inheritdoc />
  public ValueTask WriteSingleRegisterAsync(int unitIdentifier, int startingAddress, ushort value,
    bool useBigEndianMode = true, CancellationToken ct = default) =>
    WriteSingleRegisterAsync(unitIdentifier, startingAddress, value.ToByteArray(useBigEndianMode), ct);

  /// <inheritdoc />
  public ValueTask WriteSingleRegisterAsync(int unitIdentifier, int startingAddress, short value,
    bool useBigEndianMode = true, CancellationToken ct = default) =>
    WriteSingleRegisterAsync(unitIdentifier, startingAddress, value.ToByteArray(useBigEndianMode), ct);

  /// <inheritdoc />
  public abstract ValueTask WriteMultipleCoilsAsync(int unitIdentifier, int startingAddress, int quantity,
    ReadOnlyMemory<byte> data, CancellationToken ct = default);

  /// <inheritdoc />
  public abstract ValueTask WriteMultipleRegistersAsync(int unitIdentifier, int startingAddress,
    ReadOnlyMemory<byte> data, CancellationToken ct = default);

  /// <inheritdoc />
  public ValueTask WriteMultipleRegistersAsync<T>(int unitIdentifier, int startingAddress, T data,
    bool useBigEndianMode = true, CancellationToken ct = default) where T : unmanaged =>
    WriteMultipleRegistersAsync(unitIdentifier, startingAddress, data.ToByteArray(useBigEndianMode), ct);

  #endregion
}
