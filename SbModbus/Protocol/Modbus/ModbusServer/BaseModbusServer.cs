using System.Collections.Concurrent;
using System.Threading.Channels;
using Sb.Extensions.System;
using SbModbus.Transports;
using SbModbus.Transports.Utils;

using SbModbus.Compatibility;

namespace SbModbus.Protocol.Modbus.ModbusServer;

/// <inheritdoc />
public abstract class BaseModbusServer : IModbusServer
{
  /// <summary>帧队列容量（有界）：最多缓存 64 个待处理帧；队列满时丢弃最旧的未处理帧并记录日志，保证突发流量下内存有界、最新请求优先。</summary>
  private const int MaxQueuedFrames = 64;

  /// <summary>同步释放时等待停止的上限（毫秒）</summary>
  private const int StopOnDisposeTimeoutMs = 1000;

  private readonly Channel<ModbusFrameMessage> _frameChannel = CreateFrameChannel();

  private readonly ConcurrentDictionary<string, SessionState> _sessions = new();

  private CancellationTokenSource? _runningCts;
  private IModbusTransportServer? _server;

  // 会话快照缓存：会话集合变化时失效重建，避免每次访问 Sessions 都分配新列表
  private IReadOnlyList<ITransport>? _sessionsCache;

  /// <summary>
  ///   单帧响应（含会话锁获取与写出）的超时（毫秒），超时丢弃该响应并继续处理后续帧。
  ///   防止假死客户端（TCP 零窗口不收包）阻塞唯一处理循环导致整个服务不可用；
  ///   0 表示不超时。默认 5000。
  /// </summary>
  public int ResponseTimeoutMs { get; set; } = 5000;

  /// <inheritdoc />
  public IReadOnlyList<ITransport> Sessions => _sessionsCache ??= BuildSessionsCache();

  /// <inheritdoc />
  public bool IsRunning => _runningCts is { IsCancellationRequested: false };

  /// <inheritdoc />
  public ModbusCoils Coils { get; } = new();

  /// <inheritdoc />
  public ModbusCoils DiscreteInputs { get; } = new();

  /// <inheritdoc />
  public ModbusRegisters HoldingRegisters { get; } = new();

  /// <inheritdoc />
  public ModbusRegisters InputRegisters { get; } = new();

  /// <inheritdoc />
  public SortedSet<byte> UnitIdentifier { get; } = [1];

  /// <inheritdoc />
  public event Action<ITransport>? OnSessionConnected;

  /// <inheritdoc />
  public event Action<ITransport>? OnSessionDisconnected;

  /// <summary>
  ///   创建有界帧通道（容量 <see cref="MaxQueuedFrames" />，DropOldest + 丢弃日志）。
  /// </summary>
  private static Channel<ModbusFrameMessage> CreateFrameChannel() =>
    Channel.CreateBounded<ModbusFrameMessage>(
      new BoundedChannelOptions(MaxQueuedFrames)
      {
        SingleReader = true,
        // 每个站号（每个会话）各自持 writer 写同一通道：并发写入，不能声明单写者
        SingleWriter = false,
        FullMode = BoundedChannelFullMode.DropOldest
      },
      dropped => SbLogger.Instance.Logger?.ZLogWarning(
        $"Modbus server frame queue full ({MaxQueuedFrames}), dropped oldest unprocessed frame: " +
        $"unit={dropped.UnitId}, FC=0x{(byte)dropped.FunctionCode:X2}"));

  /// <summary>
  ///   构建当前会话的传输快照列表。
  /// </summary>
  private IReadOnlyList<ITransport> BuildSessionsCache() =>
    _sessions.Values.Select(s => s.Transport).ToList().AsReadOnly();

  #region Channel 处理循环

  private async Task ProcessLoopAsync(CancellationToken ct)
  {
    await foreach (var message in _frameChannel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
    {
      // 每帧独立的响应超时：请求处理与响应写出共享，防止慢/死会话阻塞唯一处理循环
      CancellationTokenSource? responseCts = null;
      var effectiveCt = ct;
      if (ResponseTimeoutMs > 0)
      {
        responseCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        responseCts.CancelAfter(ResponseTimeoutMs);
        effectiveCt = responseCts.Token;
      }

      try
      {
        var response = await ProcessRequestAsync(
          message.UnitId, message.FunctionCode,
          message.StartingAddress, message.Quantity, message.Data, effectiveCt
        ).ConfigureAwait(false);

        if (response.SuppressResponse)
        {
          continue;
        }

        using var lt = await message.Session.LockAsync(effectiveCt).ConfigureAwait(false);

        if (response.IsError)
        {
          await SendErrorResponseFrameAsync(lt, message.Tid, message.UnitId,
            message.FunctionCode, response.ExceptionCode!.Value, effectiveCt).ConfigureAwait(false);
        }
        else
        {
          await SendResponseFrameAsync(lt, message.Tid, message.UnitId,
            message.FunctionCode, response.Data!.Value, effectiveCt).ConfigureAwait(false);
        }
      }
      catch (OperationCanceledException) when (!ct.IsCancellationRequested)
      {
        // 响应超时：丢弃本帧响应，继续处理后续帧（对端假死不拖垮服务）
        SbLogger.Instance.Logger?.ZLogWarning(
          $"Response timed out after {ResponseTimeoutMs}ms, dropped: unit={message.UnitId}, FC=0x{(byte)message.FunctionCode:X2}");
      }
      catch (OperationCanceledException)
      {
        break;
      }
      catch (ModbusException ex)
      {
        SbLogger.Instance.Logger?.ZLogWarning($"Processing error: {ex.Message}");
      }
      catch (Exception ex)
      {
        SbLogger.Instance.Logger?.ZLogError(ex, $"Unexpected processing error");
      }
      finally
      {
        responseCts?.Dispose();
      }
    }
  }

  #endregion

  private static bool IsAddressOutOfRange(ushort addr, ushort qty)
  {
    if (qty == 0)
    {
      return true;
    }

    return addr + qty > ushort.MaxValue + 1;
  }

  /// <summary>
  ///   是否为写功能码（广播仅允许写操作）。
  /// </summary>
  private static bool IsWriteFunctionCode(ModbusFunctionCode functionCode) =>
    functionCode is ModbusFunctionCode.WriteSingleCoil
      or ModbusFunctionCode.WriteSingleRegister
      or ModbusFunctionCode.WriteMultipleCoils
      or ModbusFunctionCode.WriteMultipleRegisters;

  /// <summary>
  ///   获取各功能码的协议数量上限，无上限（单写等）返回 null。
  /// </summary>
  private static ushort? GetMaxQuantity(ModbusFunctionCode functionCode) => functionCode switch
  {
    ModbusFunctionCode.ReadCoils or ModbusFunctionCode.ReadDiscreteInputs => 2000,
    ModbusFunctionCode.ReadHoldingRegisters or ModbusFunctionCode.ReadInputRegisters => 125,
    ModbusFunctionCode.WriteMultipleCoils => 1968,
    ModbusFunctionCode.WriteMultipleRegisters => 123,
    _ => null
  };

  #region 请求分发

  /// <summary>
  ///   分发并处理单个 Modbus 请求，返回响应结果。
  /// </summary>
  /// <param name="unitId">单元标识符</param>
  /// <param name="functionCode">功能码</param>
  /// <param name="startingAddress">起始地址</param>
  /// <param name="quantity">数量</param>
  /// <param name="requestData">请求数据（PDU 数据域）</param>
  /// <param name="ct">取消令牌</param>
  /// <returns>响应结果（正常数据、异常码或静默忽略）</returns>
  protected async ValueTask<ModbusResponseResult> ProcessRequestAsync(
    byte unitId, ModbusFunctionCode functionCode,
    ushort startingAddress, ushort quantity, ReadOnlyMemory<byte> requestData,
    CancellationToken ct)
  {
    // Modbus 广播（unitId=0）：仅写功能码合法，执行写但不回响应；读功能码广播非法，静默忽略。
    var isBroadcast = unitId == 0;
    if (!isBroadcast && !UnitIdentifier.Contains(unitId))
    {
      return ModbusResponseResult.SilentlyIgnore();
    }

    if (isBroadcast && !IsWriteFunctionCode(functionCode))
    {
      return ModbusResponseResult.SilentlyIgnore();
    }

    if (IsAddressOutOfRange(startingAddress, quantity))
    {
      return ModbusResponseResult.Error(ModbusExceptionCode.IllegalDataAddress);
    }

    // 协议数量上限校验（客户端已校验，服务端兜底双重保障）
    var maxQuantity = GetMaxQuantity(functionCode);
    if (maxQuantity is not null && quantity > maxQuantity)
    {
      return ModbusResponseResult.Error(ModbusExceptionCode.IllegalDataValue);
    }

    try
    {
      ModbusResponseResult result;
      switch (functionCode)
      {
        case ModbusFunctionCode.ReadCoils:
          result = await ReadBitsAsync(Coils, startingAddress, quantity).ConfigureAwait(false);
          break;

        case ModbusFunctionCode.ReadDiscreteInputs:
          result = await ReadBitsAsync(DiscreteInputs, startingAddress, quantity).ConfigureAwait(false);
          break;

        case ModbusFunctionCode.ReadHoldingRegisters:
          result = await ReadRegistersInternalAsync(HoldingRegisters, startingAddress, quantity)
            .ConfigureAwait(false);
          break;

        case ModbusFunctionCode.ReadInputRegisters:
          result = await ReadRegistersInternalAsync(InputRegisters, startingAddress, quantity)
            .ConfigureAwait(false);
          break;

        case ModbusFunctionCode.WriteSingleCoil:
          result = await WriteSingleCoilInternalAsync(startingAddress, requestData).ConfigureAwait(false);
          break;

        case ModbusFunctionCode.WriteSingleRegister:
          result = await WriteSingleRegisterInternalAsync(startingAddress, requestData).ConfigureAwait(false);
          break;

        case ModbusFunctionCode.WriteMultipleCoils:
          result = await WriteMultipleCoilsInternalAsync(startingAddress, quantity, requestData)
            .ConfigureAwait(false);
          break;

        case ModbusFunctionCode.WriteMultipleRegisters:
          result = await WriteMultipleRegistersInternalAsync(startingAddress, quantity, requestData)
            .ConfigureAwait(false);
          break;

        default:
          result = ModbusResponseResult.Error(ModbusExceptionCode.IllegalFunction);
          break;
      }

      // 广播写：数据已写入，不向广播地址回响应
      return isBroadcast ? ModbusResponseResult.SilentlyIgnore() : result;
    }
    catch (ModbusException ex) when (ex.ExceptionCode != ModbusExceptionCode.Ok)
    {
      SbLogger.Instance.Logger?.ZLogWarning(
        $"Modbus exception: FC=0x{(int)functionCode:X2}, code=0x{(int)ex.ExceptionCode:X2}, {ex.Message}");
      return isBroadcast ? ModbusResponseResult.SilentlyIgnore() : ModbusResponseResult.Error(ex.ExceptionCode);
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogError(ex, $"Unexpected error processing request FC=0x{(int)functionCode:X2}");
      return isBroadcast
        ? ModbusResponseResult.SilentlyIgnore()
        : ModbusResponseResult.Error(ModbusExceptionCode.ServerDeviceFailure);
    }
  }

  #endregion

  #region 工具方法

  /// <summary>
  ///   原子地取消并释放指定的 <see cref="CancellationTokenSource" />，并将引用置空。
  /// </summary>
  /// <param name="cts">待取消并释放的取消令牌源引用</param>
  protected static void CancelAndDispose(ref CancellationTokenSource? cts)
  {
    var source = Interlocked.Exchange(ref cts, null);
    if (source == null)
    {
      return;
    }

    try
    {
      source.Cancel();
    }
    catch (ObjectDisposedException)
    {
    }

    source.Dispose();
  }

  #endregion

  #region 生命周期

  /// <inheritdoc />
  public Task StartAsync(IModbusTransportServer server, CancellationToken ct = default)
  {
    if (IsRunning)
    {
      return Task.CompletedTask;
    }

    _server = server;
    var runningCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
    _runningCts = runningCts;

    server.FrameParser = FrameParser;

    server.OnSessionConnected += OnServerSessionConnected;
    server.OnSessionDisconnected += OnServerSessionDisconnected;

    foreach (var unitId in UnitIdentifier)
    {
      server.RegisterStation(unitId, _frameChannel.Writer);
    }

    // 注册广播地址（unitId=0）：广播写帧需到达服务器执行写入，但不回响应
    server.RegisterStation(0, _frameChannel.Writer);

    _ = ProcessLoopAsync(runningCts.Token).ContinueWith(t =>
    {
      if (t.IsFaulted)
      {
        SbLogger.Instance.Logger?.ZLogError(
          $"ProcessLoopAsync crashed unexpectedly: {t.Exception?.Flatten().Message}");
      }

      // 已被 Stop 或下一次 Start 取代：旧代次的收尾不得注销新代次注册的站号，也不得清空 _server，
      // 否则重启后的服务端会在无站号状态下静默丢弃所有帧。
      if (!ReferenceEquals(_runningCts, runningCts))
      {
        return;
      }

      foreach (var unitId in UnitIdentifier)
      {
        server.UnregisterStation(unitId);
      }

      server.UnregisterStation(0);
      server.OnSessionConnected -= OnServerSessionConnected;
      server.OnSessionDisconnected -= OnServerSessionDisconnected;
      _server = null;
    }, TaskScheduler.Default);

    return Task.CompletedTask;
  }

  /// <inheritdoc />
  public Task StopAsync(CancellationToken ct = default)
  {
    if (IsRunning)
    {
      var server = _server;
      if (server != null)
      {
        foreach (var unitId in UnitIdentifier)
        {
          server.UnregisterStation(unitId);
        }

        server.UnregisterStation(0);
      }

      CancelAndDispose(ref _runningCts);
    }

    return Task.CompletedTask;
  }

  /// <inheritdoc />
  public virtual void Dispose()
  {
    try
    {
      // 同步释放里等异步停止：轮询有界等待，超过就放弃
      if (!TransportDisposeWait.WaitBounded(StopAsync(), StopOnDisposeTimeoutMs))
      {
        SbLogger.Instance.Logger?.ZLogWarning(
          $"StopAsync during Dispose timed out after {StopOnDisposeTimeoutMs}ms");
      }
    }
    catch (Exception ex)
    {
      // Dispose 不应抛异常：StopAsync 异常（多为取消竞态）仅记录日志，不影响后续清理
      SbLogger.Instance.Logger?.ZLogDebug(ex, $"StopAsync during Dispose failed");
    }

    CancelAndDispose(ref _runningCts);

    _frameChannel.Writer.TryComplete();

    _sessions.Clear();
    _sessionsCache = null;
    _server = null;

    OnSessionConnected = null;
    OnSessionDisconnected = null;

    GC.SuppressFinalize(this);
  }

  #endregion

  #region 会话管理

  private void OnServerSessionConnected(ITransport transport)
  {
    _sessions.TryAdd(Guid.NewGuid().ToString(), new SessionState(transport));
    _sessionsCache = null;
    SbLogger.Instance.Logger?.ZLogInformation($"Session connected ({transport.GetTransportInfo()})");

    try
    {
      OnSessionConnected?.Invoke(transport);
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogError(ex, $"OnSessionConnected callback threw an exception");
    }
  }

  private void OnServerSessionDisconnected(ITransport transport)
  {
    foreach (var kv in _sessions)
    {
      if (ReferenceEquals(kv.Value.Transport, transport))
      {
        _sessions.TryRemove(kv.Key, out _);
        break;
      }
    }

    _sessionsCache = null;
    SbLogger.Instance.Logger?.ZLogInformation($"Session disconnected ({transport.GetTransportInfo()})");

    try
    {
      OnSessionDisconnected?.Invoke(transport);
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogError(ex, $"OnSessionDisconnected callback threw an exception");
    }
  }

  #endregion

  #region 抽象响应方法

  /// <summary>
  ///   帧解析委托，由具体传输协议（RTU/TCP）实现。
  /// </summary>
  protected abstract TryParseFrameDelegate FrameParser { get; }

  /// <summary>
  ///   发送正常响应帧。
  /// </summary>
  /// <param name="stream">已锁定的传输通道</param>
  /// <param name="tid">事务标识符（TCP 使用）</param>
  /// <param name="unitId">单元标识符</param>
  /// <param name="functionCode">功能码</param>
  /// <param name="pduBody">PDU 数据域</param>
  /// <param name="ct">取消令牌</param>
  protected abstract ValueTask SendResponseFrameAsync(
    ITransport.LockedTransport stream, ushort tid, byte unitId,
    ModbusFunctionCode functionCode, ReadOnlyMemory<byte> pduBody, CancellationToken ct);

  /// <summary>
  ///   发送异常响应帧。
  /// </summary>
  /// <param name="stream">已锁定的传输通道</param>
  /// <param name="tid">事务标识符（TCP 使用）</param>
  /// <param name="unitId">单元标识符</param>
  /// <param name="functionCode">功能码</param>
  /// <param name="exceptionCode">Modbus 异常码</param>
  /// <param name="ct">取消令牌</param>
  protected abstract ValueTask SendErrorResponseFrameAsync(
    ITransport.LockedTransport stream, ushort tid, byte unitId,
    ModbusFunctionCode functionCode, ModbusExceptionCode exceptionCode, CancellationToken ct);

  #endregion

  #region 读操作

  private static ValueTask<ModbusResponseResult> ReadBitsAsync(
    ModbusCoils coils, int startingAddress, int quantity)
  {
    var byteCount = (quantity + 7) >> 3;
    var result = new byte[1 + byteCount];
    result[0] = (byte)byteCount;

    using (var locked = coils.Lock())
    {
      // 位视图 API：LSB0 打包到响应数据区 [quantity, byteCount*8) 的 padding 位保持 0。
      locked.Data.CopyBits(result.AsSpan(1), startingAddress, quantity);
    }

    return ValueTaskCompat.FromResult(new ModbusResponseResult { Data = result });
  }

  private static ValueTask<ModbusResponseResult> ReadRegistersInternalAsync(
    ModbusRegisters registers, int startingAddress, int quantity)
  {
    var byteCount = quantity * 2;
    var result = new byte[1 + byteCount];
    result[0] = (byte)byteCount;

    using (var locked = registers.Lock())
    {
      locked.Data.Slice(startingAddress * 2, quantity * 2).CopyTo(result.AsSpan(1));
    }

    return ValueTaskCompat.FromResult(new ModbusResponseResult { Data = result });
  }

  #endregion

  #region 写操作 — 线圈

  private ValueTask<ModbusResponseResult> WriteSingleCoilInternalAsync(
    ushort startingAddress, ReadOnlyMemory<byte> requestData)
  {
    if (requestData.Length != 2)
    {
      return ValueTaskCompat.FromResult(ModbusResponseResult.Error(ModbusExceptionCode.IllegalDataValue));
    }

    var s = requestData.Span;
    var isOn = s[0] == 0xFF && s[1] == 0x00;
    var isOff = s[0] == 0x00 && s[1] == 0x00;
    if (!isOn && !isOff)
    {
      return ValueTaskCompat.FromResult(ModbusResponseResult.Error(ModbusExceptionCode.IllegalDataValue));
    }

    var d0 = s[0];
    var d1 = s[1];

    using var locked = Coils.Lock();
    var args = new ModbusCoilsHandlerArgs(locked, startingAddress, 1);
    locked.Data.Set(startingAddress, isOn);
    FireCoilsWriteHandlers(in args, startingAddress, 1);

    var echo = new byte[4];
    startingAddress.WriteTo(echo.AsSpan(), BigAndSmallEndianEncodingMode.ABCD);
    echo[2] = d0;
    echo[3] = d1;

    return ValueTaskCompat.FromResult(new ModbusResponseResult { Data = echo });
  }

  private ValueTask<ModbusResponseResult> WriteMultipleCoilsInternalAsync(
    ushort startingAddress, ushort quantity, ReadOnlyMemory<byte> requestData)
  {
    if (requestData.Length < 1)
    {
      return ValueTaskCompat.FromResult(ModbusResponseResult.Error(ModbusExceptionCode.IllegalDataValue));
    }

    var byteCount = requestData.Span[0];
    var expectedByteCount = (quantity + 7) >> 3;
    if (byteCount != expectedByteCount)
    {
      return ValueTaskCompat.FromResult(ModbusResponseResult.Error(ModbusExceptionCode.IllegalDataValue));
    }

    var coilBytesMemory = requestData.Slice(1, byteCount);

    using var locked = Coils.Lock();
    var args = new ModbusCoilsHandlerArgs(locked, startingAddress, quantity);
    // 位视图 API：把 FC15 请求载荷（LSB0 连续位图，已去掉首字节 byteCount）解包到线圈视图；
    // 与旧的逐位 (coilBytes[i>>3] >> (i&7)) 循环逐位等价，且走整字节快路径。
    locked.Data.WriteBits(coilBytesMemory.Span, startingAddress, quantity);

    FireCoilsWriteHandlers(in args, startingAddress, quantity);

    var echo = new byte[4];
    startingAddress.WriteTo(echo.AsSpan(), BigAndSmallEndianEncodingMode.ABCD);
    quantity.WriteTo(echo.AsSpan(2), BigAndSmallEndianEncodingMode.ABCD);

    return ValueTaskCompat.FromResult(new ModbusResponseResult { Data = echo });
  }

  private void FireCoilsWriteHandlers(in ModbusCoilsHandlerArgs args, int writeStart, int writeCount)
  {
    var writeEnd = writeStart + writeCount;

    lock (CoilsWriteHandlersLocker)
    {
      foreach (var handler in CoilsWriteHandlers)
      {
        if (handler.Start < writeEnd && handler.Start + handler.Count > writeStart)
        {
          try
          {
            handler.Action(args);
          }
          catch (Exception ex)
          {
            SbLogger.Instance.Logger?.ZLogError(ex, $"Coils write handler [{handler.Start}, {handler.Count}] threw exception");
          }
        }
      }
    }
  }

  #endregion

  #region 写操作 — 寄存器

  private ValueTask<ModbusResponseResult> WriteSingleRegisterInternalAsync(
    ushort startingAddress, ReadOnlyMemory<byte> requestData)
  {
    if (requestData.Length != 2)
    {
      return ValueTaskCompat.FromResult(ModbusResponseResult.Error(ModbusExceptionCode.IllegalDataValue));
    }

    using var locked = HoldingRegisters.Lock();
    var args = new ModbusRegistersHandlerArgs(locked, startingAddress, 1);
    requestData.Span.CopyTo(locked.Data.Slice(startingAddress * 2, 2));
    FireRegistersWriteHandlers(in args, startingAddress, 1);

    var echo = new byte[4];
    startingAddress.WriteTo(echo.AsSpan(), BigAndSmallEndianEncodingMode.ABCD);
    requestData.Span.CopyTo(echo.AsSpan(2));

    return ValueTaskCompat.FromResult(new ModbusResponseResult { Data = echo });
  }

  private ValueTask<ModbusResponseResult> WriteMultipleRegistersInternalAsync(
    ushort startingAddress, ushort quantity, ReadOnlyMemory<byte> requestData)
  {
    if (requestData.Length < 1)
    {
      return ValueTaskCompat.FromResult(ModbusResponseResult.Error(ModbusExceptionCode.IllegalDataValue));
    }

    var byteCount = requestData.Span[0];
    var expectedByteCount = quantity * 2;
    if (byteCount != expectedByteCount)
    {
      return ValueTaskCompat.FromResult(ModbusResponseResult.Error(ModbusExceptionCode.IllegalDataValue));
    }

    var registerBytesMemory = requestData.Slice(1, byteCount);

    using var locked = HoldingRegisters.Lock();
    var args = new ModbusRegistersHandlerArgs(locked, startingAddress, quantity);
    registerBytesMemory.Span.CopyTo(locked.Data.Slice(startingAddress * 2, quantity * 2));

    FireRegistersWriteHandlers(in args, startingAddress, quantity);

    var echo = new byte[4];
    startingAddress.WriteTo(echo.AsSpan(), BigAndSmallEndianEncodingMode.ABCD);
    quantity.WriteTo(echo.AsSpan(2), BigAndSmallEndianEncodingMode.ABCD);

    return ValueTaskCompat.FromResult(new ModbusResponseResult { Data = echo });
  }

  private void FireRegistersWriteHandlers(in ModbusRegistersHandlerArgs args, int writeStart, int writeCount)
  {
    var writeEnd = writeStart + writeCount;

    lock (RegistersWriteHandlersLocker)
    {
      foreach (var handler in RegistersWriteHandlers)
      {
        if (handler.Start < writeEnd && handler.Start + handler.Count > writeStart)
        {
          try
          {
            handler.Action(args);
          }
          catch (Exception ex)
          {
            SbLogger.Instance.Logger?.ZLogError(ex,
              $"Registers write handler [{handler.Start}, {handler.Count}] threw exception");
          }
        }
      }
    }
  }

  #endregion

  #region 写事件（public API）

  /// <summary>
  ///   线圈写事件处理器列表的同步锁。
  /// </summary>
  private readonly Lock CoilsWriteHandlersLocker = new();

  /// <summary>
  ///   寄存器写事件处理器列表的同步锁。
  /// </summary>
  private readonly Lock RegistersWriteHandlersLocker = new();

  /// <summary>
  ///   线圈写事件处理器列表。
  /// </summary>
  protected List<ModbusCoilsWriteHandler> CoilsWriteHandlers { get; } = [];

  /// <summary>
  ///   寄存器写事件处理器列表。
  /// </summary>
  protected List<ModbusRegistersWriteHandler> RegistersWriteHandlers { get; } = [];

  /// <inheritdoc />
  public void AddHandler(ModbusCoilsWriteHandler handler)
  {
    lock (CoilsWriteHandlersLocker)
    {
      if (CoilsWriteHandlers.Contains(handler))
      {
        return;
      }

      CoilsWriteHandlers.Add(handler);
      CoilsWriteHandlers.Sort((p1, p2) => p1.Start.CompareTo(p2.Start));
    }
  }

  /// <inheritdoc />
  public void RemoveHandler(ModbusCoilsWriteHandler handler)
  {
    lock (CoilsWriteHandlersLocker)
    {
      CoilsWriteHandlers.Remove(handler);
    }
  }

  /// <inheritdoc />
  public void AddHandler(ModbusRegistersWriteHandler handler)
  {
    lock (RegistersWriteHandlersLocker)
    {
      if (RegistersWriteHandlers.Contains(handler))
      {
        return;
      }

      RegistersWriteHandlers.Add(handler);
      RegistersWriteHandlers.Sort((p1, p2) => p1.Start.CompareTo(p2.Start));
    }
  }

  /// <inheritdoc />
  public void RemoveHandler(ModbusRegistersWriteHandler handler)
  {
    lock (RegistersWriteHandlersLocker)
    {
      RegistersWriteHandlers.Remove(handler);
    }
  }

  #endregion

  #region 内部类型

  /// <summary>
  ///   Modbus 请求处理结果，可表示正常数据、异常响应或静默忽略。
  /// </summary>
  protected readonly struct ModbusResponseResult
  {
    /// <summary>
    ///   正常响应数据（PDU 数据域），异常或静默忽略时为 null。
    /// </summary>
    public ReadOnlyMemory<byte>? Data { get; init; }

    /// <summary>
    ///   异常码，正常响应时为 null。
    /// </summary>
    public ModbusExceptionCode? ExceptionCode { get; init; }

    /// <summary>
    ///   是否为异常响应。
    /// </summary>
    public bool IsError => ExceptionCode.HasValue;

    /// <summary>
    ///   是否不发送任何响应（静默忽略）。
    /// </summary>
    public bool SuppressResponse { get; init; }

    /// <summary>
    ///   创建一个异常响应结果。
    /// </summary>
    /// <param name="code">Modbus 异常码</param>
    /// <returns>异常响应结果</returns>
    public static ModbusResponseResult Error(ModbusExceptionCode code) => new() { ExceptionCode = code };

    /// <summary>
    ///   创建一个静默忽略结果（不发送响应）。
    /// </summary>
    /// <returns>静默忽略结果</returns>
    public static ModbusResponseResult SilentlyIgnore() => new() { SuppressResponse = true };
  }

  /// <summary>
  ///   单个连接会话的状态。
  /// </summary>
  /// <param name="transport">会话对应的传输通道</param>
  protected sealed class SessionState(ITransport transport)
  {
    /// <summary>
    ///   会话对应的传输通道。
    /// </summary>
    public ITransport Transport { get; } = transport;
  }

  #endregion
}
