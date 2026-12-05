using Sb.Extensions.System;
using Sb.Extensions.System;
using SbModbus.Protocol.Bus;
using SbModbus.Transports.Utils;
using CommunityToolkit.HighPerformance;

using SbModbus.Compatibility;

namespace SbModbus.Protocol.Modbus.ModbusClient;

public partial class ModbusRtuClient
{
  /// <inheritdoc />
  public override async ValueTask<BitMemory> ReadCoilsAsync(int unitIdentifier, int startingAddress,
    int count, CancellationToken ct = default)
  {
    SbLogger.Logger?.ZLogDebug($"ReadCoils: slave={unitIdentifier}, address={startingAddress}, count={count}");
    var buffer = CreateFrame(unitIdentifier, ModbusFunctionCode.ReadCoils, startingAddress,
      ConvertUshort(count).WithEndianness(true));
    // 响应帧长度 = 地址(1) + 功能码(1) + 字节数(1) + 线圈数据 + CRC(2)
    var length = 1 + 1 + 1 + ((count + 7) >> 3) + 2;
    var result = await WriteAndReadWithTimeoutAsync(buffer.WrittenMemory, length, ReadTimeout, ct)
      .ConfigureAwait(false);
    // 位视图：Length = 请求点数（LSB0）。设备可能返回多于请求的字节（现场网关固定 4 寄存器块），
    // 位视图按请求点数视图，底层字节按响应自报的字节数（少于请求的情况已在校验阶段抛出明确异常）。
    var byteCount = result.Span[2];
    return new BitMemory(result[3..(3 + byteCount)], count);
  }

  /// <inheritdoc />
  public override async ValueTask<BitMemory> ReadDiscreteInputsAsync(int unitIdentifier,
    int startingAddress, int count, CancellationToken ct = default)
  {
    SbLogger.Logger?.ZLogDebug(
      $"ReadDiscreteInputs: slave={unitIdentifier}, address={startingAddress}, count={count}");
    var buffer = CreateFrame(unitIdentifier, ModbusFunctionCode.ReadDiscreteInputs, startingAddress,
      ConvertUshort(count).WithEndianness(true));
    var length = 1 + 1 + 1 + ((count + 7) >> 3) + 2;
    var result = await WriteAndReadWithTimeoutAsync(buffer.WrittenMemory, length, ReadTimeout, ct)
      .ConfigureAwait(false);
    var byteCount = result.Span[2];
    return new BitMemory(result[3..(3 + byteCount)], count);
  }

  /// <inheritdoc />
  public override async ValueTask WriteSingleCoilAsync(int unitIdentifier, int startingAddress,
    ReadOnlyMemory<byte> data,
    CancellationToken ct = default)
  {
    ValidateSingleCoilData(data);
    SbLogger.Logger?.ZLogDebug($"WriteSingleCoil: slave={unitIdentifier}, address={startingAddress}");
    var buffer = CreateFrame(unitIdentifier, ModbusFunctionCode.WriteSingleCoil, startingAddress, data.Span);
    // 响应帧长度 = 地址(1) + 功能码(1) + 起始地址(2) + 值(2) + CRC(2)
    const int length = 1 + 1 + 2 + 2 + 2;
    _ = await WriteAndReadWithTimeoutAsync(buffer.WrittenMemory, length, ReadTimeout, ct).ConfigureAwait(false);
  }

  /// <inheritdoc />
  public override async ValueTask WriteSingleRegisterAsync(int unitIdentifier, int startingAddress,
    ReadOnlyMemory<byte> data, CancellationToken ct = default)
  {
    if (data.Length != 2)
    {
      throw ModbusException.Throw(ModbusErrorMessages.ModbusClient_ArrayLengthMustBeEqualToTwo);
    }

    SbLogger.Logger?.ZLogDebug($"WriteSingleRegister: slave={unitIdentifier}, address={startingAddress}");
    var buffer = CreateFrame(unitIdentifier, ModbusFunctionCode.WriteSingleRegister, startingAddress, data.Span);
    const int length = 1 + 1 + 2 + 2 + 2;
    _ = await WriteAndReadWithTimeoutAsync(buffer.WrittenMemory, length, ReadTimeout, ct).ConfigureAwait(false);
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

    SbLogger.Logger?.ZLogDebug(
      $"WriteMultipleRegisters: slave={unitIdentifier}, address={startingAddress}, registers={l / 2}");
    var buffer = CreateFrame(unitIdentifier, ModbusFunctionCode.WriteMultipleRegisters, startingAddress, data.Span,
      writer =>
      {
        writer.Write(ConvertUshort(l / 2).WithEndianness(true));
        writer.Write(ConvertByte(l));
      });
    const int length = 1 + 1 + 2 + 2 + 2;
    _ = await WriteAndReadWithTimeoutAsync(buffer.WrittenMemory, length, ReadTimeout, ct).ConfigureAwait(false);
  }

  /// <inheritdoc />
  public override async ValueTask WriteMultipleCoilsAsync(int unitIdentifier, int startingAddress, int quantity,
    ReadOnlyMemory<byte> data, CancellationToken ct = default)
  {
    SbLogger.Logger?.ZLogDebug(
      $"WriteMultipleCoils: slave={unitIdentifier}, address={startingAddress}, coils={quantity}");
    var buffer = CreateFrame(unitIdentifier, ModbusFunctionCode.WriteMultipleCoils, startingAddress, data.Span,
      writer =>
      {
        writer.Write(ConvertUshort(quantity).WithEndianness(true));
        writer.Write(ConvertByte(data.Length));
      });
    const int length = 1 + 1 + 2 + 2 + 2;
    _ = await WriteAndReadWithTimeoutAsync(buffer.WrittenMemory, length, ReadTimeout, ct).ConfigureAwait(false);
  }

  #region 通用方法

  /// <inheritdoc />
  protected override async ValueTask<Memory<byte>> WriteAndReadWithTimeoutAsync(
    ReadOnlyMemory<byte> data, int length, int readTimeout, CancellationToken ct = default)
  {
    // 交换统一委托 BusExchangeEngine，协议差异经 hooks 注入。
    // 引擎负责：连接检查、租户模型等待、锁、重试、写超时、读超时、异常帧动态缩短、帧事件与异常分类。
    var hooks = new RtuExchangeHooks(this, data, length);
    var context = new BusExchangeContext
    {
      Transport = ModbusTransport,
      ProtocolName = "RTU",
      ReadTimeout = readTimeout,
      WriteTimeout = WriteTimeout,
      RetryOnFrameError = RetryOnCrcError,
      RetryCount = RetryCount,
      DiffSidIntervalTime = DiffSidIntervalTime,
      Tenant = TenantModel,
      // RTU 既有语义：每次尝试结束都记录租户时间（旧 SetPreviousOverTime 位于 attempt 的 finally）
      RecordTenantOnEveryAttempt = true
    };

    return await BusExchangeEngine.ExchangeAsync(context, hooks, data, readTimeout, ct).ConfigureAwait(false);
  }

  #region HP-W11 P3：交换引擎钩子与事件适配

  /// <summary>
  ///   Modbus RTU 交换钩子：从请求帧提取站号、CRC16 校验、按响应字节数定长（读响应）、异常响应帧动态缩短（5 字节）、<see cref="ModbusException" /> 可重试判定与异常工厂。
  ///   每次交换创建一个实例（携带请求帧与调用方期望长度，不跨请求共享状态）。
  /// </summary>
  private sealed class RtuExchangeHooks(ModbusRtuClient client, ReadOnlyMemory<byte> request, int expectedResponseLength)
    : IBusExchangeHooks
  {
    /// <summary>RTU 异常响应帧固定长度（字节）：地址1 + 功能码1 + 异常码1 + CRC2。</summary>
    private const int ExceptionFrameLength = 5;

    /// <summary>读响应固定头部长度（字节）：地址1 + 功能码1 + 字节数1。</summary>
    private const int ReadHeaderLength = 3;

    /// <inheritdoc />
    public ushort GetStationId(ReadOnlyMemory<byte> requestBytes) => requestBytes.Span[0];

    /// <inheritdoc />
    public int GetExpectedResponseLength(ReadOnlyMemory<byte> requestBytes) => expectedResponseLength;

    /// <inheritdoc />
    public bool TryAdjustExpectedLength(ReadOnlySpan<byte> received, ref int expectedLength)
    {
      // 功能码 bit7=1 表示异常响应帧（固定 5 字节；正常响应帧均长于 5）
      if (received.Length >= 2 && (received[1] & 0x80) != 0 && expectedLength > ExceptionFrameLength)
      {
        expectedLength = ExceptionFrameLength;
        SbLogger.Logger?.ZLogDebug(
          $"RTU exception response detected, adjusting expected length to {ExceptionFrameLength}, bytesRead={received.Length}");
        return true;
      }

      // 读响应以设备自报的“字节数”定长：设备可能返回多于请求数量的数据（现场串口服务器固定回 4 寄存器）。
      // 若仍按请求数量取定长，多出的字节会被算进 CRC，表现为假 CRC 错误；少于请求时则会一直等不到剩余字节而超时。
      var function = request.Span[1];
      if (received.Length >= ReadHeaderLength
          && received[1] == function
          && ModbusRtuClient.IsReadFunction(function))
      {
        var frameLength = ReadHeaderLength + received[2] + 2;
        if (frameLength is >= 5 and <= ModbusRtuClient.MaxRtuFrameLength && frameLength != expectedLength)
        {
          SbLogger.Logger?.ZLogDebug(
            $"RTU response length taken from device byte count: function=0x{function:X2}, deviceBytes={received[2]}, expectedLength={expectedLength} -> {frameLength}");
          expectedLength = frameLength;
          return true;
        }
      }

      return false;
    }

    /// <inheritdoc />
    public void VerifyResponse(ReadOnlySpan<byte> response, ReadOnlySpan<byte> requestBytes)
    {
      ModbusRtuClient.VerifyFrame(response, requestBytes[0], (ModbusFunctionCode)requestBytes[1]);
      ModbusRtuClient.VerifyResponseDataLength(response, requestBytes);
    }

    /// <inheritdoc />
    public bool IsRetryableFrameError(Exception ex) => ex is ModbusException { IsRetryable: true };

    /// <inheritdoc />
    public bool IsProtocolException(Exception ex) => ex is ModbusException;

    /// <inheritdoc />
    public Exception CreateException(string message, Exception? inner = null) => new ModbusException(message);

    /// <inheritdoc />
    public int ResolveAttemptLimit(ReadOnlyMemory<byte> request, int configuredRetryCount) =>
      configuredRetryCount;

    /// <inheritdoc />
    public int GetLateReplyWindowMs(ReadOnlyMemory<byte> request) => 0;

    /// <inheritdoc />
    public ValueTask RaiseFrameSentAsync(ReadOnlyMemory<byte> request, int attempt) =>
      client.RaiseDataSentEventAsync(request);

    /// <inheritdoc />
    public ValueTask RaiseFrameReceivedAsync(ReadOnlyMemory<byte> response) =>
      client.RaiseDataReceivedEventAsync(response);
  }

  /// <summary>转发帧发送事件（供内部 hooks 调用；事件隔离与 HP-W06b 语义不变）。</summary>
  private ValueTask RaiseDataSentEventAsync(ReadOnlyMemory<byte> data) => DataSentAsync(data);

  /// <summary>转发帧接收事件（供内部 hooks 调用；事件隔离与载荷复制语义不变）。</summary>
  private ValueTask RaiseDataReceivedEventAsync(ReadOnlyMemory<byte> data) => DataReceivedAsync(data);

  #endregion

  /// <inheritdoc />
  protected override async ValueTask<Memory<byte>> ReadRegistersAsync(int unitIdentifier,
    ModbusFunctionCode functionCode, int startingAddress, int count, CancellationToken ct = default)
  {
    SbLogger.Logger?.ZLogDebug(
      $"ReadRegisters: slave={unitIdentifier}, function=0x{(int)functionCode:X2}, address={startingAddress}, count={count}");
    var buffer = CreateFrame(unitIdentifier, functionCode, startingAddress, ReadOnlySpan<byte>.Empty, writer =>
      writer.Write(ConvertUshort(count).WithEndianness(true)));

    // 响应帧长度 = 地址(1) + 功能码(1) + 字节数(1) + 寄存器数据(count*2) + CRC(2)
    var length = 1 + 1 + 1 + count * 2 + 2;
    var result = await WriteAndReadWithTimeoutAsync(buffer.WrittenMemory, length, ReadTimeout, ct)
      .ConfigureAwait(false);
    // 数据区按响应自报的字节数返回（设备可能返回多于请求的寄存器）；
    // 少于请求的情况已在校验阶段抛出明确异常。
    var byteCount = result.Span[2];
    return result[3..(3 + byteCount)];
  }

  #endregion
}
