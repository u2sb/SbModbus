using System.Runtime.InteropServices;
using Sb.Extensions.System;
using SbModbus.Protocol.Bus;
using SbModbus.Transports.Utils;
using CommunityToolkit.HighPerformance;

using SbModbus.Compatibility;

namespace SbModbus.Protocol.Modbus.ModbusClient;

public partial class ModbusTcpClient
{
  /// <inheritdoc />
  public override async ValueTask<BitMemory> ReadCoilsAsync(int unitIdentifier, int startingAddress,
    int count, CancellationToken ct = default)
  {
    SbLogger.Instance.Logger?.ZLogDebug($"ReadCoils: unit={unitIdentifier}, address={startingAddress}, count={count}");
    var buffer = CreateFrame(unitIdentifier, ModbusFunctionCode.ReadCoils, startingAddress,
      ConvertUshort(count).WithEndianness(true));
    // 响应帧长度 = MBAP头(7) + 功能码(1) + 字节数(1) + 线圈数据
    var length = 7 + 1 + 1 + ((count + 7) >> 3);
    var temp = MemoryMarshal.AsMemory(buffer.WrittenMemory);
    // 回填 MBAP 长度字段（从单元ID开始到帧尾的字节数）
    ((ushort)(temp.Length - 6)).WriteTo(temp.Span[4..6], BigAndSmallEndianEncodingMode.ABCD);
    var result = await WriteAndReadWithTimeoutAsync(temp, length, ReadTimeout, ct).ConfigureAwait(false);
    // 位视图：Length = 请求点数（LSB0），底层 Memory 为响应位图字节（零拷贝）；字节数按响应自报（可能多于请求）
    var data = result[9..];
    if (data.Length * 8 < count)
    {
      throw ModbusException.Throw(
        $"The response data length is shorter than requested ({data.Length * 8} < {count} bits).");
    }

    return new BitMemory(data, count);
  }

  /// <inheritdoc />
  public override async ValueTask<BitMemory> ReadDiscreteInputsAsync(int unitIdentifier,
    int startingAddress, int count, CancellationToken ct = default)
  {
    SbLogger.Instance.Logger?.ZLogDebug(
      $"ReadDiscreteInputs: unit={unitIdentifier}, address={startingAddress}, count={count}");
    var buffer = CreateFrame(unitIdentifier, ModbusFunctionCode.ReadDiscreteInputs, startingAddress,
      ConvertUshort(count).WithEndianness(true));
    var length = 7 + 1 + 1 + ((count + 7) >> 3);
    var temp = MemoryMarshal.AsMemory(buffer.WrittenMemory);
    ((ushort)(temp.Length - 6)).WriteTo(temp.Span[4..6], BigAndSmallEndianEncodingMode.ABCD);
    var result = await WriteAndReadWithTimeoutAsync(temp, length, ReadTimeout, ct).ConfigureAwait(false);
    var data = result[9..];
    if (data.Length * 8 < count)
    {
      throw ModbusException.Throw(
        $"The response data length is shorter than requested ({data.Length * 8} < {count} bits).");
    }

    return new BitMemory(data, count);
  }

  /// <inheritdoc />
  public override async ValueTask WriteSingleCoilAsync(int unitIdentifier, int startingAddress,
    ReadOnlyMemory<byte> data, CancellationToken ct = default)
  {
    ValidateSingleCoilData(data);
    SbLogger.Instance.Logger?.ZLogDebug($"WriteSingleCoil: unit={unitIdentifier}, address={startingAddress}");
    var buffer = CreateFrame(unitIdentifier, ModbusFunctionCode.WriteSingleCoil, startingAddress, data.Span);
    // 响应帧长度 = MBAP头(7) + 功能码(1) + 起始地址(2) + 值(2)
    const int length = 7 + 1 + 2 + 2;
    var temp = MemoryMarshal.AsMemory(buffer.WrittenMemory);
    ((ushort)(temp.Length - 6)).WriteTo(temp.Span[4..6], BigAndSmallEndianEncodingMode.ABCD);
    _ = await WriteAndReadWithTimeoutAsync(temp, length, ReadTimeout, ct).ConfigureAwait(false);
  }

  /// <inheritdoc />
  public override async ValueTask WriteSingleRegisterAsync(int unitIdentifier, int startingAddress,
    ReadOnlyMemory<byte> data, CancellationToken ct = default)
  {
    if (data.Length != 2)
    {
      throw ModbusException.Throw(ModbusErrorMessages.ModbusClient_ArrayLengthMustBeEqualToTwo);
    }

    SbLogger.Instance.Logger?.ZLogDebug($"WriteSingleRegister: unit={unitIdentifier}, address={startingAddress}");
    var buffer = CreateFrame(unitIdentifier, ModbusFunctionCode.WriteSingleRegister, startingAddress, data.Span);
    const int length = 7 + 1 + 2 + 2;
    var temp = MemoryMarshal.AsMemory(buffer.WrittenMemory);
    ((ushort)(temp.Length - 6)).WriteTo(temp.Span[4..6], BigAndSmallEndianEncodingMode.ABCD);
    _ = await WriteAndReadWithTimeoutAsync(temp, length, ReadTimeout, ct).ConfigureAwait(false);
  }

  /// <inheritdoc />
  public override async ValueTask WriteMultipleRegistersAsync(int unitIdentifier, int startingAddress,
    ReadOnlyMemory<byte> data, CancellationToken ct = default)
  {
    var l = data.Length;
    if (l <= 0 || l % 2 != 0)
    {
      throw ModbusException.Throw(ModbusErrorMessages.ModbusClient_ArrayLengthMustBeGreaterThanTwoAndEven);
    }

    SbLogger.Instance.Logger?.ZLogDebug(
      $"WriteMultipleRegisters: unit={unitIdentifier}, address={startingAddress}, registers={l / 2}");
    var buffer = CreateFrame(unitIdentifier, ModbusFunctionCode.WriteMultipleRegisters, startingAddress, data.Span,
      writer =>
      {
        writer.Write(ConvertUshort(l / 2).WithEndianness(true));
        writer.Write(ConvertByte(l));
      });
    const int length = 7 + 1 + 2 + 2;
    var temp = MemoryMarshal.AsMemory(buffer.WrittenMemory);
    ((ushort)(temp.Length - 6)).WriteTo(temp.Span[4..6], BigAndSmallEndianEncodingMode.ABCD);
    await WriteAndReadWithTimeoutAsync(temp, length, ReadTimeout, ct).ConfigureAwait(false);
  }

  /// <inheritdoc />
  public override async ValueTask WriteMultipleCoilsAsync(int unitIdentifier, int startingAddress, int quantity,
    ReadOnlyMemory<byte> data, CancellationToken ct = default)
  {
    SbLogger.Instance.Logger?.ZLogDebug(
      $"WriteMultipleCoils: unit={unitIdentifier}, address={startingAddress}, coils={quantity}");
    var buffer = CreateFrame(unitIdentifier, ModbusFunctionCode.WriteMultipleCoils, startingAddress, data.Span,
      writer =>
      {
        writer.Write(ConvertUshort(quantity).WithEndianness(true));
        writer.Write(ConvertByte(data.Length));
      });
    const int length = 7 + 1 + 2 + 2;
    var temp = MemoryMarshal.AsMemory(buffer.WrittenMemory);
    ((ushort)(temp.Length - 6)).WriteTo(temp.Span[4..6], BigAndSmallEndianEncodingMode.ABCD);
    await WriteAndReadWithTimeoutAsync(temp, length, ReadTimeout, ct).ConfigureAwait(false);
  }

  /// <inheritdoc />
  protected override async ValueTask<Memory<byte>> ReadRegistersAsync(int unitIdentifier,
    ModbusFunctionCode functionCode, int startingAddress, int count, CancellationToken ct = default)
  {
    SbLogger.Instance.Logger?.ZLogDebug(
      $"ReadRegisters: unit={unitIdentifier}, function=0x{(int)functionCode:X2}, address={startingAddress}, count={count}");
    var buffer = CreateFrame(unitIdentifier, functionCode, startingAddress,
      ConvertUshort(count).WithEndianness(true));
    // 响应帧长度 = MBAP头(7) + 功能码(1) + 字节数(1) + 寄存器数据(count*2)
    var length = 7 + 1 + 1 + count * 2;
    var temp = MemoryMarshal.AsMemory(buffer.WrittenMemory);
    ((ushort)(temp.Length - 6)).WriteTo(temp.Span[4..6], BigAndSmallEndianEncodingMode.ABCD);
    var result = await WriteAndReadWithTimeoutAsync(temp, length, ReadTimeout, ct).ConfigureAwait(false);
    // 数据区按响应自报长度返回（设备可能返回多于请求的寄存器），少于请求时报协议异常
    var data = result[9..];
    if (data.Length < count * 2)
    {
      throw ModbusException.Throw(
        $"The response data length is shorter than requested ({data.Length} < {count * 2} bytes).");
    }

    return data;
  }

  /// <inheritdoc />
  protected override async ValueTask<Memory<byte>> WriteAndReadWithTimeoutAsync(ReadOnlyMemory<byte> data, int length,
    int readTimeout, CancellationToken ct = default)
  {
    // 交换统一委托 BusExchangeEngine，协议差异经 hooks 注入。
    // 引擎负责：连接检查、租户模型等待、锁、重试、写超时、读超时、异常帧动态缩短、帧事件与异常分类。
    var hooks = new TcpExchangeHooks(this, length);
    var context = new BusExchangeContext
    {
      Transport = ModbusTransport,
      ProtocolName = "TCP",
      ReadTimeout = readTimeout,
      WriteTimeout = WriteTimeout,
      RetryOnFrameError = RetryOnCrcError,
      RetryCount = RetryCount,
      DiffSidIntervalTime = DiffSidIntervalTime,
      Tenant = TenantModel,
      // TCP 交换不记录每次尝试（RecordTenantOnEveryAttempt = false），只在成功交换时记录租户状态；
      // DiffSidIntervalTime 默认 0，无可观测差异。
      RecordTenantOnEveryAttempt = false
    };

    return await BusExchangeEngine.ExchangeAsync(context, hooks, data, readTimeout, ct).ConfigureAwait(false);
  }

  #region 交换引擎钩子与事件适配

  /// <summary>
  ///   Modbus TCP 交换钩子：从请求帧提取 TID 与单元标识符，校验 MBAP 长度 / TID / unitId / 功能码，异常响应帧动态缩短（9 字节），<see cref="ModbusException" /> 可重试判定与异常工厂。
  ///   每次交换创建一个实例（携带调用方期望长度，不跨请求共享状态）。
  /// </summary>
  private sealed class TcpExchangeHooks(ModbusTcpClient client, int expectedResponseLength) : IBusExchangeHooks
  {
    /// <summary>MBAP 头长度（字节）：TID2 + PID2 + Length2。</summary>
    private const int MbapHeaderLength = 6;

    /// <summary>Modbus TCP ADU 上限（字节）。</summary>
    private const int MaxTcpFrameLength = 260;

    /// <inheritdoc />
    public ushort GetStationId(ReadOnlyMemory<byte> request) => request.Span[6];

    /// <inheritdoc />
    public int GetExpectedResponseLength(ReadOnlyMemory<byte> request) => expectedResponseLength;

    /// <inheritdoc />
    /// <remarks>长度字段在 MBAP 头第 4..6 字节，帧总长 = 6 + 该字段（含单元标识与 PDU）：设备返回的真实长度以此为准，
    /// 请求数量推算的长度只作为读到该字段前的工作值。</remarks>
    public bool TryAdjustExpectedLength(ReadOnlySpan<byte> received, ref int expectedLength)
    {
      if (received.Length < MbapHeaderLength)
      {
        return false;
      }

      var declared = (received[4] << 8) | received[5];
      var frameLength = MbapHeaderLength + declared;
      if (frameLength is < 9 or > MaxTcpFrameLength || frameLength == expectedLength)
      {
        return false;
      }

      SbLogger.Instance.Logger?.ZLogDebug(
        $"TCP response length taken from MBAP header: declared={declared}, expected={expectedLength} -> {frameLength}");
      expectedLength = frameLength;
      return true;
    }

    /// <inheritdoc />
    public void VerifyResponse(ReadOnlySpan<byte> response, ReadOnlySpan<byte> request) =>
      ModbusTcpClient.VerifyFrame(response, (ushort)((request[0] << 8) | request[1]), request[6],
        (ModbusFunctionCode)request[7]);

    /// <inheritdoc />
    public bool IsRetryableFrameError(Exception ex) => ex is ModbusException { IsRetryable: true };

    /// <inheritdoc />
    public bool IsProtocolException(Exception ex) => ex is ModbusException;

    /// <inheritdoc />
    public Exception CreateException(string message, Exception? inner = null) => new ModbusException(message);

    /// <inheritdoc />
    public int ResolveAttemptLimit(ReadOnlyMemory<byte> request, int configuredRetryCount) =>
      Math.Max(1, configuredRetryCount);

    /// <inheritdoc />
    public int GetLateReplyWindowMs(ReadOnlyMemory<byte> request) => 0;

    /// <inheritdoc />
    public ValueTask RaiseFrameSentAsync(ReadOnlyMemory<byte> request, int attempt) =>
      client.RaiseDataSentEventAsync(request);

    /// <inheritdoc />
    public ValueTask RaiseFrameReceivedAsync(ReadOnlyMemory<byte> response) =>
      client.RaiseDataReceivedEventAsync(response);
  }

  /// <summary>转发帧发送事件（供内部 hooks 调用）。</summary>
  private ValueTask RaiseDataSentEventAsync(ReadOnlyMemory<byte> data) => DataSentAsync(data);

  /// <summary>转发帧接收事件（供内部 hooks 调用；事件隔离与载荷复制语义不变）。</summary>
  private ValueTask RaiseDataReceivedEventAsync(ReadOnlyMemory<byte> data) => DataReceivedAsync(data);

  #endregion
}
