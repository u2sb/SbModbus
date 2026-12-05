using System.Collections;
using Sb.Extensions.System;
using Sb.Extensions.System;
using Sb.Extensions.System.Threading;
using SbModbus.Protocol.Modbus.ModbusClient;
using SbModbus.Transports.Utils;
using CommunityToolkit.Diagnostics;

using SbModbus.Compatibility;

namespace SbModbus.Protocol.Modbus;

/// <summary>Modbus 请求（便捷高语义 API）：静态工厂构造并校验参数，经 <see cref="Lock" /> / <see cref="LockAsync" /> 加锁后发送；失败不抛异常，而是填充 <see cref="ModbusResponse" /> 状态。</summary>
/// <remarks>响应数据复制进 <see cref="ModbusResponse.Data" />（<c>byte[]</c>），返回后可任意读取、缓存或跨线程使用，生命周期独立于传输缓冲；代价是比底层 API 多一次拷贝。追求零拷贝或低分配时直接用 <see cref="IModbusClient" /> 的底层读方法。</remarks>
public class ModbusRequest
{
  // 复用同一 Response 实例，避免每次 Send 都 new；setter 保留以兼容既有赋值写法。
  private ModbusResponse _response;

  private ModbusRequest()
  {
    _response = new ModbusResponse(this);
  }

  /// <summary>
  ///   从站地址
  /// </summary>
  public byte SlaveId { get; set; } = 1;

  /// <summary>
  ///   功能码
  /// </summary>
  public ModbusFunctionCode FunctionCode { get; set; }

  /// <summary>
  ///   地址
  ///   0-based
  /// </summary>
  public ushort StartingAddress { get; set; }

  /// <summary>
  ///   读请求数量
  /// </summary>
  public ushort Quantity { get; set; } = 1;

  /// <summary>
  ///   数据
  /// </summary>
  public byte[] Data { get; set; } = [];

  /// <summary>返回值。</summary>
  /// <remarks>同一请求对象反复发送时复用该实例，避免每次 <c>new ModbusResponse</c>；需要旧结果快照的调用方请自行复制。setter 保留以支持替换自定义响应对象。</remarks>
  public ModbusResponse Response
  {
    get => _response;
    set => _response = value;
  }

  /// <summary>重置响应对象，用于复用同一请求对象进行多次发送。</summary>
  public void Reset()
  {
    _response.SlaveId = SlaveId;
    _response.FunctionCode = FunctionCode;
    _response.StartingAddress = StartingAddress;
    _response.Quantity = Quantity;
    _response.Status = ModbusResponse.ResponseStatus.Ready;
    _response.Data = Array.Empty<byte>();
    _response.ReceivedByteCount = 0;
    _response.ReceivedQuantity = 0;
    _response.Message = null;
    _response.ExceptionCode = null;
    _response.Error = null;
  }

  /// <summary>
  ///   异步发送请求。
  ///   根据 <see cref="FunctionCode" /> 分发到对应的客户端操作方法，
  ///   捕获异常后统一填充 <see cref="ModbusResponse" /> 的错误信息。
  /// </summary>
  /// <param name="client">Modbus 客户端</param>
  /// <param name="ct">取消令牌</param>
  private async Task<ModbusResponse> SendAsync(IModbusClient client, CancellationToken ct = default)
  {
    try
    {
      Reset();

      Guard.IsNotNull(client);

      if (!client.IsConnected)
      {
        ThrowHelper.ThrowInvalidOperationException("Modbus client is not connected.");
      }

      Validate();

      Response.Status = ModbusResponse.ResponseStatus.Requesting;

      switch (FunctionCode)
      {
        case ModbusFunctionCode.ReadCoils:
          // 接收路径保留 1 次拷贝：Data 保持 byte[] 契约。
          // 客户端返回 BitMemory（零拷贝视图），需显式转回 byte[]。
          Response.Data = (await client.ReadCoilsAsync(SlaveId, StartingAddress, Quantity, ct).ConfigureAwait(false))
            .Memory.ToArray();
          break;
        case ModbusFunctionCode.ReadDiscreteInputs:
          Response.Data =
            (await client.ReadDiscreteInputsAsync(SlaveId, StartingAddress, Quantity, ct).ConfigureAwait(false))
            .Memory.ToArray();
          break;
        case ModbusFunctionCode.ReadHoldingRegisters:
          Response.Data =
            (await client.ReadHoldingRegistersAsync(SlaveId, StartingAddress, Quantity, ct).ConfigureAwait(false))
            .ToArray();
          break;
        case ModbusFunctionCode.ReadInputRegisters:
          Response.Data =
            (await client.ReadInputRegistersAsync(SlaveId, StartingAddress, Quantity, ct).ConfigureAwait(false))
            .ToArray();
          break;
        case ModbusFunctionCode.WriteSingleCoil:
          await client
            .WriteSingleCoilAsync(SlaveId, StartingAddress, Data, ct)
            .ConfigureAwait(false);
          break;
        case ModbusFunctionCode.WriteSingleRegister:
          await client.WriteSingleRegisterAsync(SlaveId, StartingAddress, Data, ct).ConfigureAwait(false);
          break;
        case ModbusFunctionCode.WriteMultipleRegisters:
          await client.WriteMultipleRegistersAsync(SlaveId, StartingAddress, Data, ct).ConfigureAwait(false);
          break;
        case ModbusFunctionCode.WriteMultipleCoils:
          await client.WriteMultipleCoilsAsync(SlaveId, StartingAddress, Quantity, Data, ct).ConfigureAwait(false);
          break;
        case ModbusFunctionCode.ReadFileRecord:
        case ModbusFunctionCode.WriteFileRecord:
        case ModbusFunctionCode.MaskWriteRegister:
        case ModbusFunctionCode.ReadWriteMultipleRegisters:
        case ModbusFunctionCode.ReadFifoQueue:
        case ModbusFunctionCode.Error:
        default:
          ThrowHelper.ThrowNotSupportedException(
            $"Function code '{FunctionCode}' is not supported by {nameof(ModbusRequest)}.{nameof(SendAsync)}().");
          return Response; // unreachable, satisfies compiler
      }

      FillReceivedQuantity();
      Response.Status = ModbusResponse.ResponseStatus.Success;
      return Response;
    }
    catch (Exception ex)
    {
      return ApplyException(ex);
    }
  }

  /// <summary>
  ///   回填真实返回的字节数与寄存器/线圈数量：读功能按响应数据长度换算（设备允许返回多于请求的数据），
  ///   写功能响应没有数据区，取请求数量。
  /// </summary>
  private void FillReceivedQuantity()
  {
    switch (FunctionCode)
    {
      case ModbusFunctionCode.ReadCoils:
      case ModbusFunctionCode.ReadDiscreteInputs:
        Response.ReceivedByteCount = Response.Data.Length;
        Response.ReceivedQuantity = (ushort)Math.Min(Quantity, Response.Data.Length * 8);
        break;
      case ModbusFunctionCode.ReadHoldingRegisters:
      case ModbusFunctionCode.ReadInputRegisters:
        Response.ReceivedByteCount = Response.Data.Length;
        Response.ReceivedQuantity = (ushort)(Response.Data.Length / 2);
        break;
      case ModbusFunctionCode.WriteSingleCoil:
      case ModbusFunctionCode.WriteSingleRegister:
        Response.ReceivedQuantity = 1;
        break;
      case ModbusFunctionCode.WriteMultipleCoils:
      case ModbusFunctionCode.WriteMultipleRegisters:
        Response.ReceivedQuantity = Quantity;
        break;
    }
  }

  /// <summary>
  ///   将异常信息填充到响应对象：设置 Error、Message、ExceptionCode 和 Status，
  ///   并根据异常类型判断是否为超时。
  /// </summary>
  private ModbusResponse ApplyException(Exception ex)
  {
    Response.Error = ex;
    Response.Message = ex.Message;

    if (ex is ModbusException mex)
    {
      Response.ExceptionCode = mex.ExceptionCode;
    }

    Response.Status = IsTimeout(ex)
      ? ModbusResponse.ResponseStatus.Timeout
      : ModbusResponse.ResponseStatus.Exception;

    return Response;
  }

  /// <summary>
  ///   递归判断异常链中是否包含超时相关异常。
  /// </summary>
  private static bool IsTimeout(Exception ex)
  {
    switch (ex)
    {
      case TimeoutException or OperationCanceledException:
      case ModbusException mex when mex.Message.Contains("timeout", StringComparison.OrdinalIgnoreCase):
        return true;
    }

    return ex.InnerException is not null && IsTimeout(ex.InnerException);
  }

  #region 静态函数

  /// <summary>
  ///   创建读取线圈请求（FC01）。
  /// </summary>
  /// <param name="startingAddress">起始地址（0-based）。</param>
  /// <param name="quantity">读取数量。</param>
  /// <param name="slaveId">从站地址。</param>
  /// <returns>已校验的请求对象。</returns>
  public static ModbusRequest CreateReadCoils(ushort startingAddress, ushort quantity, byte slaveId = 1) =>
    CreateReadRequest(ModbusFunctionCode.ReadCoils, startingAddress, quantity, slaveId);

  /// <summary>
  ///   创建读取离散输入请求（FC02）。
  /// </summary>
  /// <param name="startingAddress">起始地址（0-based）。</param>
  /// <param name="quantity">读取数量。</param>
  /// <param name="slaveId">从站地址。</param>
  /// <returns>已校验的请求对象。</returns>
  public static ModbusRequest CreateReadDiscreteInputs(ushort startingAddress, ushort quantity, byte slaveId = 1) =>
    CreateReadRequest(ModbusFunctionCode.ReadDiscreteInputs, startingAddress, quantity, slaveId);

  /// <summary>
  ///   创建读取保持寄存器请求（FC03）。
  /// </summary>
  /// <param name="startingAddress">起始地址（0-based）。</param>
  /// <param name="quantity">读取数量。</param>
  /// <param name="slaveId">从站地址。</param>
  /// <returns>已校验的请求对象。</returns>
  public static ModbusRequest CreateReadHoldingRegisters(ushort startingAddress, ushort quantity, byte slaveId = 1) =>
    CreateReadRequest(ModbusFunctionCode.ReadHoldingRegisters, startingAddress, quantity, slaveId);

  /// <summary>
  ///   创建读取输入寄存器请求（FC04）。
  /// </summary>
  /// <param name="startingAddress">起始地址（0-based）。</param>
  /// <param name="quantity">读取数量。</param>
  /// <param name="slaveId">从站地址。</param>
  /// <returns>已校验的请求对象。</returns>
  public static ModbusRequest CreateReadInputRegisters(ushort startingAddress, ushort quantity, byte slaveId = 1) =>
    CreateReadRequest(ModbusFunctionCode.ReadInputRegisters, startingAddress, quantity, slaveId);

  /// <summary>
  ///   创建写单个线圈请求（FC05）。
  /// </summary>
  /// <param name="startingAddress">线圈地址（0-based）。</param>
  /// <param name="value">线圈值，true 为 ON，false 为 OFF。</param>
  /// <param name="slaveId">从站地址。</param>
  /// <returns>已校验的请求对象。</returns>
  public static ModbusRequest CreateWriteSingleCoil(ushort startingAddress, bool value, byte slaveId = 1) =>
    CreateWriteSingleCoil(startingAddress, value ? [0xFF, 0x00] : "\0\0"u8, slaveId);

  /// <summary>
  ///   创建写单个线圈请求（FC05）。
  /// </summary>
  /// <param name="startingAddress">线圈地址（0-based）。</param>
  /// <param name="data">线圈值 [0xFF, 0x00] 或 [0x00, 0x00]</param>
  /// <param name="slaveId">从站地址。</param>
  /// <returns>已校验的请求对象。</returns>
  public static ModbusRequest
    CreateWriteSingleCoil(ushort startingAddress, ReadOnlySpan<byte> data, byte slaveId = 1) =>
    CreateWriteRequest(ModbusFunctionCode.WriteSingleCoil, startingAddress, data, 1, slaveId);

  /// <summary>创建写单个寄存器请求（FC06）。</summary>
  /// <param name="startingAddress">寄存器地址（0-based）。</param>
  /// <param name="value">寄存器值。</param>
  /// <param name="useBigEndianMode">为 <see langword="true" /> 时按大端序编码，否则按小端序。</param>
  /// <param name="slaveId">从站地址。</param>
  /// <returns>已校验的请求对象。</returns>
  /// <remarks>字节序由调用方决定：<paramref name="value" /> 仅按所选字节序编码为原始字节，通信层对寄存器数据零字节序处理、原样传输，实际语义由应用端与设备端约定。</remarks>
  public static ModbusRequest CreateWriteSingleRegister(ushort startingAddress, ushort value,
    bool useBigEndianMode = true, byte slaveId = 1)
  {
    var data = value.ToByteArray(useBigEndianMode);
    return CreateWriteSingleRegister(startingAddress, data, slaveId);
  }

  /// <summary>
  ///   创建写单个寄存器请求（FC06）。
  /// </summary>
  /// <param name="startingAddress">寄存器地址（0-based）。</param>
  /// <param name="data">寄存器值。</param>
  /// <param name="slaveId">从站地址。</param>
  /// <returns>已校验的请求对象。</returns>
  public static ModbusRequest CreateWriteSingleRegister(ushort startingAddress, ReadOnlySpan<byte> data,
    byte slaveId = 1) =>
    CreateWriteRequest(ModbusFunctionCode.WriteSingleRegister, startingAddress, data, 1, slaveId);

  /// <summary>
  ///   创建写多个线圈请求（FC15）。
  /// </summary>
  /// <param name="startingAddress">起始线圈地址（0-based）。</param>
  /// <param name="data">线圈位数据。</param>
  /// <param name="slaveId">从站地址。</param>
  /// <returns>已校验的请求对象。</returns>
  public static ModbusRequest CreateWriteMultipleCoils(ushort startingAddress, ReadOnlyBitSpan data,
    byte slaveId = 1)
  {
    var length = data.Length;

    var bytes = new byte[(length + 7) / 8];
    // 位视图 API 使用 CopyBits：目标 bytes 为新分配零数组，只写 [0,length) 位，
    // 尾部 padding 位保持 0。
    data.CopyBits(bytes.AsSpan(), 0, length);

    return CreateWriteRequest(ModbusFunctionCode.WriteMultipleCoils, startingAddress, bytes,
      checked((ushort)length), slaveId);
  }

  /// <summary>
  ///   创建写多个线圈请求（FC15）。
  /// </summary>
  /// <param name="startingAddress">起始线圈地址（0-based）。</param>
  /// <param name="data">线圈位数据。</param>
  /// <param name="slaveId">从站地址。</param>
  /// <returns>已校验的请求对象。</returns>
  public static ModbusRequest CreateWriteMultipleCoils(ushort startingAddress, BitArray data,
    byte slaveId = 1)
  {
    var length = data.Length;

    var bytes = new byte[(length + 7) / 8];
    data.CopyTo(bytes, 0);

    return CreateWriteRequest(ModbusFunctionCode.WriteMultipleCoils, startingAddress, bytes,
      checked((ushort)length), slaveId);
  }

  /// <summary>
  ///   创建写多个寄存器请求（FC16）。
  /// </summary>
  /// <param name="startingAddress">起始寄存器地址（0-based）。</param>
  /// <param name="data">按高字节在前排列的寄存器字节流。</param>
  /// <param name="slaveId">从站地址。</param>
  /// <returns>已校验的请求对象。</returns>
  public static ModbusRequest CreateWriteMultipleRegisters(ushort startingAddress, ReadOnlySpan<byte> data,
    byte slaveId = 1)
  {
    return CreateWriteRequest(ModbusFunctionCode.WriteMultipleRegisters, startingAddress, data,
      checked((ushort)(data.Length / 2)), slaveId);
  }

  /// <summary>按功能码创建读请求。</summary>
  /// <param name="functionCode">读功能码。</param>
  /// <param name="startingAddress">起始地址（0-based）。</param>
  /// <param name="quantity">读取数量。</param>
  /// <param name="slaveId">从站地址。</param>
  /// <returns>已校验的请求对象。</returns>
  public static ModbusRequest CreateReadRequest(ModbusFunctionCode functionCode, ushort startingAddress,
    ushort quantity, byte slaveId = 1)
  {
    var request = new ModbusRequest
    {
      SlaveId = slaveId,
      FunctionCode = functionCode,
      StartingAddress = startingAddress,
      Quantity = quantity,
      Data = []
    };

    request.Validate();
    return request;
  }

  /// <summary>按功能码创建写请求。</summary>
  /// <param name="functionCode">写功能码。</param>
  /// <param name="startingAddress">起始地址（0-based）。</param>
  /// <param name="quantity">数量。</param>
  /// <param name="data">写入数据。</param>
  /// <param name="slaveId">从站地址。</param>
  /// <returns>已校验的请求对象。</returns>
  public static ModbusRequest CreateWriteRequest(ModbusFunctionCode functionCode, ushort startingAddress,
    ReadOnlySpan<byte> data, ushort quantity = 1, byte slaveId = 1)
  {
    var request = new ModbusRequest
    {
      SlaveId = slaveId,
      FunctionCode = functionCode,
      StartingAddress = startingAddress,
      Quantity = quantity,
      Data = data.ToArray()
    };

    request.Validate();
    return request;
  }

  #endregion

  #region 校验

  /// <summary>校验请求参数是否符合功能码要求。</summary>
  /// <exception cref="ArgumentOutOfRangeException">参数超出功能码允许范围。</exception>
  /// <exception cref="ArgumentException">参数组合非法。</exception>
  /// <exception cref="NotSupportedException">功能码不受支持。</exception>
  public void Validate()
  {
    switch (FunctionCode)
    {
      case ModbusFunctionCode.ReadCoils:
      case ModbusFunctionCode.ReadDiscreteInputs:
        ValidateReadRequest(1, 2000);
        break;
      case ModbusFunctionCode.ReadHoldingRegisters:
      case ModbusFunctionCode.ReadInputRegisters:
        ValidateReadRequest(1, 125);
        break;
      case ModbusFunctionCode.WriteSingleCoil:
        ValidateWriteSingleCoil();
        break;
      case ModbusFunctionCode.WriteSingleRegister:
        ValidateWriteSingleRegister();
        break;
      case ModbusFunctionCode.WriteMultipleCoils:
        ValidateWriteMultipleCoils();
        break;
      case ModbusFunctionCode.WriteMultipleRegisters:
        ValidateWriteMultipleRegisters();
        break;
      default:
        ThrowHelper.ThrowNotSupportedException(
          $"Function code '{FunctionCode}' is not supported by ModbusRequest.Validate().");
        return; // unreachable, satisfies compiler
    }
  }

  /// <summary>
  ///   校验读请求的数量范围和地址范围。
  /// </summary>
  private void ValidateReadRequest(ushort minQuantity, ushort maxQuantity)
  {
    ValidateQuantityRange(minQuantity, maxQuantity);
    ValidateAddressRange(Quantity);
  }

  /// <summary>
  ///   校验写单个线圈：数量必须为 1，数据必须是 0xFF00 或 0x0000。
  /// </summary>
  private void ValidateWriteSingleCoil()
  {
    Guard.IsEqualTo(Quantity, (ushort)1);
    Guard.IsEqualTo(Data.Length, 2);

    var isOn = Data[0] == 0xFF && Data[1] == 0x00;
    var isOff = Data[0] == 0x00 && Data[1] == 0x00;
    if (!isOn && !isOff)
    {
      throw new ArgumentException("WriteSingleCoil payload must be 0xFF00 (ON) or 0x0000 (OFF).", nameof(Data));
    }
  }

  /// <summary>
  ///   校验写单个寄存器：数量必须为 1，数据必须正好 2 字节。
  /// </summary>
  private void ValidateWriteSingleRegister()
  {
    Guard.IsEqualTo(Quantity, (ushort)1);
    Guard.IsEqualTo(Data.Length, 2);
  }

  /// <summary>
  ///   校验写多个线圈：数量范围 1..1968，数据长度与数量匹配。
  /// </summary>
  private void ValidateWriteMultipleCoils()
  {
    ValidateQuantityRange(1, 1968);
    ValidateAddressRange(Quantity);

    Guard.IsGreaterThanOrEqualTo(Data.Length, 1);
    Guard.IsLessThanOrEqualTo(Data.Length, 246);

    var expectedByteCount = (Quantity + 7) / 8;
    if (Data.Length != expectedByteCount)
    {
      throw new ArgumentException("WriteMultipleCoils payload/coil quantity mismatch.", nameof(Data));
    }
  }

  /// <summary>
  ///   校验写多个寄存器：数量范围 1..123，数据长度为偶数且与寄存器数量匹配。
  /// </summary>
  private void ValidateWriteMultipleRegisters()
  {
    ValidateQuantityRange(1, 123);
    ValidateAddressRange(Quantity);

    if ((Data.Length & 1) != 0)
    {
      throw new ArgumentException("WriteMultipleRegisters payload length must be even.", nameof(Data));
    }

    Guard.IsGreaterThanOrEqualTo(Data.Length, 2);
    Guard.IsLessThanOrEqualTo(Data.Length, 246);

    var registerCount = Data.Length / 2;
    if (registerCount != Quantity)
    {
      throw new ArgumentException("WriteMultipleRegisters payload/register quantity mismatch.", nameof(Data));
    }
  }

  /// <summary>校验 Quantity 是否在 [min, max] 范围内（含边界）。</summary>
  /// <remarks>Guard.IsInRange 的上界为排他，故用两个含边界的判断。</remarks>
  private void ValidateQuantityRange(ushort min, ushort max)
  {
    Guard.IsGreaterThanOrEqualTo(Quantity, min);
    Guard.IsLessThanOrEqualTo(Quantity, max);
  }

  /// <summary>
  ///   校验起始地址 + 数量是否溢出 ushort 范围（0..65535）。
  /// </summary>
  /// <exception cref="ArgumentOutOfRangeException"></exception>
  private void ValidateAddressRange(ushort quantity)
  {
    var endAddress = (uint)StartingAddress + quantity - 1;
    Guard.IsLessThanOrEqualTo(endAddress, ushort.MaxValue);
  }

  #endregion

  #region 锁

  /// <summary>
  ///   锁
  /// </summary>
  private readonly AsyncLock _lock = new();

  /// <summary>异步获取请求锁。</summary>
  /// <param name="ct">取消令牌。</param>
  /// <returns>已锁定的请求句柄，使用后需释放。</returns>
  public async ValueTask<LockedModbusRequest> LockAsync(CancellationToken ct = default)
  {
    var l = await _lock.LockAsync(ct).ConfigureAwait(false);
    return new LockedModbusRequest(this, in l);
  }


  /// <summary>
  ///   上锁的请求
  /// </summary>
  public readonly struct LockedModbusRequest : IDisposable, IAsyncDisposable
  {
    private readonly AsyncLock.InnerLock _innerLock;

    /// <summary>
    ///   被锁定的 <see cref="ModbusRequest" /> 实例。
    /// </summary>
    public ModbusRequest Request { get; }

    /// <summary>
    /// </summary>
    /// <param name="request"></param>
    /// <param name="innerLock"></param>
    internal LockedModbusRequest(ModbusRequest request, scoped in AsyncLock.InnerLock innerLock)
    {
      Request = request;
      _innerLock = innerLock;
    }

    /// <inheritdoc />
    public void Dispose() => _innerLock.Dispose();

    /// <inheritdoc />
    public async ValueTask DisposeAsync() => await _innerLock.DisposeAsync().ConfigureAwait(false);

    /// <summary>发送请求。</summary>
    /// <param name="client">Modbus 客户端。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>响应；失败信息在响应状态中。</returns>
    public Task<ModbusResponse> SendAsync(IModbusClient client, CancellationToken ct = default) =>
      Request.SendAsync(client, ct);
  }

  #endregion
}
