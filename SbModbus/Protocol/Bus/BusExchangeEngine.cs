using Sb.Extensions.System.Buffers;
using SbModbus.Transports;
using SbModbus.Transports.Utils;

using SbModbus.Compatibility;

namespace SbModbus.Protocol.Bus;

/// <summary>Bus 交换引擎的协议钩子（internal）。</summary>
/// <remarks>
///   组合式设计：Modbus RTU / TCP 客户端各自实现本接口并委托 <see cref="BusExchangeEngine" />
///   ，公共类层次、异常类型与行为保持不变。钩子把协议差异收敛到协议侧，交换循环只保留一份。
/// </remarks>
internal interface IBusExchangeHooks
{
  /// <summary>从请求帧提取站号（供租户模型间隔与日志使用）。</summary>
  /// <param name="request">请求帧（原始字节）</param>
  /// <returns>站号</returns>
  public ushort GetStationId(ReadOnlyMemory<byte> request);

  /// <summary>根据请求帧计算期望的响应长度（字节）。</summary>
  /// <param name="request">请求帧（原始字节）</param>
  /// <returns>期望读取的响应长度</returns>
  public int GetExpectedResponseLength(ReadOnlyMemory<byte> request);

  /// <summary>读响应过程中按帧内声明长度修正期望长度（MBAP 长度字段 / RTU 字节数 / 异常帧）。默认不调整。</summary>
  /// <param name="received">已读到的响应字节</param>
  /// <param name="expectedLength">当前期望长度（可修改）</param>
  /// <returns>是否发生了调整</returns>
  public bool TryAdjustExpectedLength(ReadOnlySpan<byte> received, ref int expectedLength);

  /// <summary>校验响应帧（配对 / 校验和 / 异常响应）；失败抛协议异常（可重试标记按协议约定）。</summary>
  /// <param name="response">响应帧（原始字节）</param>
  /// <param name="request">请求帧（原始字节，供提取期望值）</param>
  public void VerifyResponse(ReadOnlySpan<byte> response, ReadOnlySpan<byte> request);

  /// <summary>判断异常是否为可重试的帧错误（CRC / 校验和失败等），供重试开关使用。</summary>
  /// <param name="ex">捕获的异常</param>
  /// <returns>是否为可重试帧错误</returns>
  public bool IsRetryableFrameError(Exception ex);

  /// <summary>判断异常是否为协议异常（应透传，不包装不重试）。</summary>
  /// <param name="ex">捕获的异常</param>
  /// <returns>是否为协议异常</returns>
  public bool IsProtocolException(Exception ex);

  /// <summary>将统一错误消息包装为协议异常（超时或意外异常在末次尝试抛出时使用）。</summary>
  /// <param name="message">错误消息。</param>
  /// <param name="inner">内部异常（可空；实现可忽略，保持既有异常构造语义）。</param>
  /// <returns>协议异常。</returns>
  public Exception CreateException(string message, Exception? inner = null);

  /// <summary>解析请求的最大尝试次数（含首次发送）。</summary>
  /// <param name="request">请求帧（原始字节）。</param>
  /// <param name="configuredRetryCount">客户端配置的 <c>RetryCount</c>（总尝试次数）。</param>
  /// <returns>最大尝试次数（至少 1；0 或负数按 1 处理）。</returns>
  public int ResolveAttemptLimit(ReadOnlyMemory<byte> request, int configuredRetryCount);

  /// <summary>重试前等待迟到应答的窗口（毫秒）：等待、清缓冲、重发；默认 0（不等待）。</summary>
  /// <param name="request">请求帧（原始字节）。</param>
  /// <returns>迟到应答窗口毫秒数。</returns>
  public int GetLateReplyWindowMs(ReadOnlyMemory<byte> request);

  /// <summary>请求帧已写出（每次成功写出各一次，锁释放后按序调用）。</summary>
  /// <param name="request">已写出的请求帧。</param>
  /// <param name="attempt">该交换内第几次成功写出（0 基）。</param>
  /// <returns>事件派发任务。</returns>
  public ValueTask RaiseFrameSentAsync(ReadOnlyMemory<byte> request, int attempt);

  /// <summary>响应帧已通过校验（锁释放后、返回前调用）。</summary>
  /// <param name="response">已校验的响应帧</param>
  /// <returns>事件派发任务</returns>
  public ValueTask RaiseFrameReceivedAsync(ReadOnlyMemory<byte> response);
}

/// <summary>
///   Bus 交换上下文（internal）：客户端当前配置 + 传输 + 租户模型的只读快照。
///   每次交换构造一次，避免引擎在交换期间读取可变的客户端属性。
/// </summary>
internal sealed class BusExchangeContext
{
  /// <summary>底层传输实例（客户端共享；为空或未连接时引擎抛"Not Connected"）。</summary>
  public required ITransport? Transport { get; init; }

  /// <summary>协议名（仅用于日志，如 Modbus RTU / Modbus TCP）。</summary>
  public required string ProtocolName { get; init; }

  /// <summary>读取超时（毫秒；0 表示不启用超时）。per-call 超时优先于本值。</summary>
  public required int ReadTimeout { get; init; }

  /// <summary>写入超时（毫秒；0 表示不启用超时）。</summary>
  public required int WriteTimeout { get; init; }

  /// <summary>可重试帧错误（CRC / 校验和失败）时是否自动重发。</summary>
  public required bool RetryOnFrameError { get; init; }

  /// <summary>客户端配置的 <c>RetryCount</c>（总尝试次数，至少 1；同时用于"Retry more than N times"消息）。</summary>
  public required int RetryCount { get; init; }

  /// <summary>不同站号通信间隔（毫秒；0 不启用延时）。</summary>
  public required int DiffSidIntervalTime { get; init; }

  /// <summary>该客户端实例的租户模型（前一次站号与完成时间）。</summary>
  public required BusTenantModel Tenant { get; init; }

  /// <summary>是否在每次尝试后记录租户时间（Modbus RTU：失败尝试也刷新间隔基准）；<see langword="false" /> 表示仅在成功交换后记录。</summary>
  public required bool RecordTenantOnEveryAttempt { get; init; }
}

/// <summary>Bus 租户模型（internal）：记录前一次通信的站号与完成时间，供不同站号间隔延时使用。</summary>
internal sealed class BusTenantModel
{
  private readonly bool _requirePreviousCommunication;

  // 是否已发生过通信（Modbus：首个命令不因构造时间被误延时）
  private bool _hasPreviousCommunication;

  // 前一次通信完成的本地时间，用于计算不同站号间隔
  private DateTimeOffset _previousOverTime = DateTimeOffset.Now;

  // 前一次通信的站号
  private ushort _previousSid;

  /// <summary>初始化租户模型。</summary>
  /// <param name="requirePreviousCommunication">
  ///   为 <see langword="true" /> 时首个命令不计算间隔；为 <see langword="false" />
  ///   时以构造时刻为基准。
  /// </param>
  public BusTenantModel(bool requirePreviousCommunication)
  {
    _requirePreviousCommunication = requirePreviousCommunication;
  }

  /// <summary>
  ///   记录当前通信的站号与完成时间。
  /// </summary>
  /// <param name="sid">目标设备站号</param>
  public void Record(ushort sid)
  {
    _previousSid = sid;
    _previousOverTime = DateTimeOffset.Now;
    _hasPreviousCommunication = true;
  }

  /// <summary>若当前站号与前一次不同，且距上次通信不足 <paramref name="diffSidIntervalTime" /> 毫秒，则等待剩余时间。</summary>
  /// <param name="diffSidIntervalTime">不同站号间隔（毫秒）。</param>
  /// <param name="sid">目标设备站号。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>等待任务。</returns>
  public async ValueTask WaitAsync(int diffSidIntervalTime, ushort sid, CancellationToken ct = default)
  {
    if (_requirePreviousCommunication && !_hasPreviousCommunication)
    {
      return;
    }

    if (diffSidIntervalTime <= 0 || sid == _previousSid)
    {
      return;
    }

    var span = TimeSpan.FromMilliseconds(diffSidIntervalTime) - (DateTimeOffset.Now - _previousOverTime);
    if (span <= TimeSpan.Zero)
    {
      return;
    }

    SbLogger.Instance.Logger?.ZLogDebug($"Waiting {span.TotalMilliseconds:F1}ms for different SID interval");
    await Task.Delay(span, ct).ConfigureAwait(false);
  }
}

/// <summary>Bus 统一请求-响应交换引擎（internal，唯一实现）。</summary>
/// <remarks>
///   重试上限由 <see cref="IBusExchangeHooks.ResolveAttemptLimit" /> 决定；重试前等待迟到窗口再清缓冲重发。成功写出的 Sent 事件在锁释放后按序派发，成功后派发
///   Received。读路径在传输交换门内用主动 reader 的 Peek/Advance 判定并消费整帧，校验通过才推进 Head。
///   per-call 超时大于 0 时替代上下文超时；用户取消直抛，三类可重试错误在末次尝试才抛，协议异常透传。
/// </remarks>
internal static class BusExchangeEngine
{
  /// <summary>响应帧长度上限：协议钩子按帧内声明长度加长读取时的防御边界（1 MB）。</summary>
  private const int MaxResponseLength = 1 << 20;

  /// <summary>判定响应长度所需的头部窗口上限（MBAP 6B / RTU 3B）。</summary>
  private const int HeaderWindowBytes = 16;

  /// <summary>执行一次请求-响应交换（含重试、超时、校验、动态缩短与帧事件）。</summary>
  /// <param name="context">客户端配置快照（传输、超时、重试开关、租户模型）。</param>
  /// <param name="hooks">协议钩子。</param>
  /// <param name="request">请求帧（原始字节）。</param>
  /// <param name="perCallTimeoutMs">该次调用专用读取超时（毫秒；&lt;= 0 表示用上下文默认值）。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>已校验的响应帧（原始字节）。</returns>
  public static async ValueTask<Memory<byte>> ExchangeAsync(BusExchangeContext context,
    IBusExchangeHooks hooks, ReadOnlyMemory<byte> request, int perCallTimeoutMs,
    CancellationToken ct = default)
  {
    var transport = context.Transport;
    if (transport is null || !transport.IsConnected)
    {
      throw hooks.CreateException("Not Connected");
    }

    var stationId = hooks.GetStationId(request);
    await context.Tenant.WaitAsync(context.DiffSidIntervalTime, stationId, ct).ConfigureAwait(false);

    var effectiveReadTimeout = perCallTimeoutMs > 0 ? perCallTimeoutMs : context.ReadTimeout;
    var expectedLength = hooks.GetExpectedResponseLength(request);
    var attemptLimit = hooks.ResolveAttemptLimit(request, context.RetryCount);
    var lateReplyWindowMs = hooks.GetLateReplyWindowMs(request);

    Memory<byte> result = default;
    var succeeded = false;
    var sentCount = 0;

    // 等锁同样受读超时约束：共享传输被其他使用者长时间占用时，传 CancellationToken.None 也不能无限等待
    CancellationTokenSource? lockWaitCts = null;

    try
    {
      var lockToken = ct;
      if (effectiveReadTimeout > 0)
      {
        lockWaitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lockWaitCts.CancelAfter(effectiveReadTimeout);
        lockToken = lockWaitCts.Token;
      }

      ITransport.LockedTransport lease;
      try
      {
        lease = await transport.LockAsync(lockToken).ConfigureAwait(false);
      }
      catch (OperationCanceledException) when (!ct.IsCancellationRequested)
      {
        throw hooks.CreateException(
          $"Timeout occurred after {effectiveReadTimeout} milliseconds while waiting for the transport lock");
      }

      // 锁已到手：等锁计时器不再有意义，立即释放，避免它在交换中途误取消
      lockWaitCts?.Dispose();
      lockWaitCts = null;

      using (lease)
      {
        // 交换门内创建主动读取器：同一传输同一时刻只允许一个消费者推进 Head。
        // 声明在锁块内，保证锁释放前一定归还租约（Dispose 在块结束、lease.Dispose 之前执行）。
        using var reader = transport.OpenReader();

        for (var i = 0; i < attemptLimit; i++)
        {
          // 重试前先等迟到应答窗口，再清缓冲重发（顺序不可反；默认 0 不等待）
          if (i > 0 && lateReplyWindowMs > 0)
          {
            await Task.Delay(lateReplyWindowMs, ct).ConfigureAwait(false);
          }

          await lease.ClearReadBufferAsync(ct).ConfigureAwait(false);

          var ct2 = ct;
          CancellationTokenSource? cts = null;

          if (effectiveReadTimeout > 0)
          {
            cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(effectiveReadTimeout);
            ct2 = cts.Token;
          }

          try
          {
            using var writeCts = context.WriteTimeout > 0
              ? CancellationTokenSource.CreateLinkedTokenSource(ct)
              : null;
            if (writeCts is not null)
            {
              writeCts.CancelAfter(context.WriteTimeout);
            }

            await lease.WriteAsync(request, writeCts?.Token ?? ct).ConfigureAwait(false);
            sentCount++;

            // 读路径只用 Peek/Advance：不拷贝、不推进 Head，凑齐整帧后一次复制到结果缓冲
            var frame = await ReadFrameAsync(reader, hooks, expectedLength, GetReceiveCapacity(transport), ct2)
              .ConfigureAwait(false);
            hooks.VerifyResponse(frame.Span, request.Span);

            // 只在校验通过后消费整帧；校验失败/超时不推进，下一次尝试开头统一清空
            reader.Advance(frame.Length);

            result = frame;
            succeeded = true;
            if (!context.RecordTenantOnEveryAttempt)
            {
              context.Tenant.Record(stationId);
            }

            break;
          }
          catch (OperationCanceledException ex)
          {
            if (ct.IsCancellationRequested)
            {
              SbLogger.Instance.Logger?.ZLogDebug(
                $"{context.ProtocolName} operation cancelled by user, station={stationId}");
              throw;
            }

            // 非末次超时仍会重试：降为 Warning；末次才记 Error
            if (i == attemptLimit - 1)
            {
              SbLogger.Instance.Logger?.ZLogError(
                $"{context.ProtocolName} read timeout after {effectiveReadTimeout}ms, station={stationId}", ex);
              throw hooks.CreateException($"Timeout occurred after {effectiveReadTimeout} milliseconds");
            }

            SbLogger.Instance.Logger?.ZLogWarning(
              $"{context.ProtocolName} read timeout after {effectiveReadTimeout}ms, station={stationId}, will retry ({i + 1}/{attemptLimit})");
          }
          catch (EndOfStreamException ex)
          {
            // 流意外结束仍会重试：非末次 Warning，末次 Error
            if (i == attemptLimit - 1)
            {
              SbLogger.Instance.Logger?.ZLogError(
                $"{context.ProtocolName} end of stream, station={stationId}", ex);
              throw hooks.CreateException($"Timeout occurred after {effectiveReadTimeout} milliseconds");
            }

            SbLogger.Instance.Logger?.ZLogWarning(
              $"{context.ProtocolName} end of stream, station={stationId}, will retry ({i + 1}/{attemptLimit})");
          }
          catch (Exception ex) when (hooks.IsRetryableFrameError(ex) && context.RetryOnFrameError &&
                                     i < attemptLimit - 1)
          {
            // 可重试的校验失败且用户开启重试开关：清空残留后重发同一请求
            SbLogger.Instance.Logger?.ZLogWarning(
              $"{context.ProtocolName} retryable error on attempt {i + 1}/{attemptLimit}, station={stationId}: {ex.Message}");
          }
          catch (Exception ex) when (hooks.IsProtocolException(ex))
          {
            // 协议异常（不可重试、未开启重试或末次尝试）：透传
            throw;
          }
          catch (Exception ex)
          {
            // 未预期异常可重试：非末次 Warning，末次 Error
            if (i == attemptLimit - 1)
            {
              SbLogger.Instance.Logger?.ZLogError(ex,
                $"Unexpected error during {context.ProtocolName} communication, station={stationId}");
              throw hooks.CreateException(
                $"An unexpected error occurred during {context.ProtocolName} communication.");
            }

            SbLogger.Instance.Logger?.ZLogWarning(ex,
              $"Unexpected error during {context.ProtocolName} communication, station={stationId}, will retry ({i + 1}/{attemptLimit})");
          }
          finally
          {
            if (context.RecordTenantOnEveryAttempt)
            {
              context.Tenant.Record(stationId);
            }

            cts?.Dispose();
          }
        }
      }

      if (!succeeded)
      {
        throw hooks.CreateException($"Retry more than {context.RetryCount} times");
      }
    }
    finally
    {
      lockWaitCts?.Dispose();

      // 锁已释放：每次成功写出的 attempt 各派发一次 Sent（按序），慢处理器不持传输锁
      for (var sent = 0; sent < sentCount; sent++)
      {
        await hooks.RaiseFrameSentAsync(request, sent).ConfigureAwait(false);
      }
    }

    await hooks.RaiseFrameReceivedAsync(result).ConfigureAwait(false);
    return result;
  }

  /// <summary>
  ///   读取一帧响应：用 Peek 窗口的头部校正期望长度，整帧到齐后只复制一次到结果缓冲；不移动 Head。
  /// </summary>
  /// <param name="reader">交换门内的主动读取器。</param>
  /// <param name="hooks">协议钩子（长度校正与超限异常）。</param>
  /// <param name="expectedLength">本次尝试的初始期望长度。</param>
  /// <param name="receiveCapacity">接收环容量（字节；无法获知时按不限制处理）。</param>
  /// <param name="ct">读取取消令牌（含读超时）。</param>
  /// <returns>响应帧视图（指向本次分配的结果缓冲）。</returns>
  private static async ValueTask<Memory<byte>> ReadFrameAsync(TransportReader reader, IBusExchangeHooks hooks,
    int expectedLength, int receiveCapacity, CancellationToken ct)
  {
    var actualLength = expectedLength;
    var buffer = new byte[expectedLength];

    while (actualLength > 0)
    {
      var window = await reader.PeekAsync(actualLength, ct).ConfigureAwait(false);

      // 每轮都以最新头部重新校正：异常帧缩短 / 设备自报长度加长
      AdjustExpectedLength(hooks, window, ref actualLength);
      ThrowIfLengthUnsupported(hooks, actualLength, receiveCapacity);

      if (actualLength > buffer.Length)
      {
        Array.Resize(ref buffer, actualLength);
      }

      if (window.Length >= actualLength)
      {
        CopyWindow(window, buffer.AsSpan(0, actualLength));
        return buffer.AsMemory(0, actualLength);
      }

      // 环里已有更多未显示的字节（窗口被上一轮期望长度截断）：直接重看
      if (reader.BufferedBytes > window.Length)
      {
        continue;
      }

      // 残帧还不够整帧：等下一次提交，避免在同一窗口上空转
      await reader.WaitForDataAsync(ct).ConfigureAwait(false);
    }

    return Memory<byte>.Empty;
  }

  /// <summary>长度超出接收环容量或协议上限时给出明确协议异常，避免无谓等待到超时。</summary>
  /// <param name="hooks">协议钩子（异常工厂）。</param>
  /// <param name="actualLength">当前期望长度。</param>
  /// <param name="receiveCapacity">接收环容量（字节）。</param>
  private static void ThrowIfLengthUnsupported(IBusExchangeHooks hooks, int actualLength, int receiveCapacity)
  {
    if (actualLength > MaxResponseLength)
    {
      throw hooks.CreateException(
        $"Response length {actualLength} exceeds the supported maximum ({MaxResponseLength} bytes).");
    }

    if (actualLength > receiveCapacity)
    {
      throw hooks.CreateException(
        $"Response length {actualLength} exceeds the receive buffer capacity ({receiveCapacity} bytes); "
        + "increase the transport ReceiveCapacity.");
    }
  }

  /// <summary>接收环容量（字节）：整帧必须能放进环里才能按帧一次取出；自定义 <see cref="ITransport" /> 无法获知时按不限制处理。</summary>
  /// <param name="transport">底层传输。</param>
  /// <returns>接收环字节数。</returns>
  private static int GetReceiveCapacity(ITransport transport) =>
    transport is BaseTransport baseTransport ? baseTransport.ReceiveCapacity : int.MaxValue;

  /// <summary>用 Peek 窗口的头部（最多 16 字节）调用协议钩子校正期望长度。</summary>
  /// <param name="hooks">协议钩子。</param>
  /// <param name="window">当前可读窗口。</param>
  /// <param name="actualLength">期望长度（可被钩子修改）。</param>
  private static void AdjustExpectedLength(IBusExchangeHooks hooks, in RingBufferMemory<byte> window,
    ref int actualLength)
  {
    var headerLength = Math.Min(window.Length, HeaderWindowBytes);
    Span<byte> header = stackalloc byte[HeaderWindowBytes];
    CopyWindow(window, header[..headerLength]);
    hooks.TryAdjustExpectedLength(header[..headerLength], ref actualLength);
  }

  /// <summary>把 Peek 窗口的前 <paramref name="destination" /> 长度字节复制到目标（跨两段时分别复制）。</summary>
  /// <param name="window">可读窗口（最多两段）。</param>
  /// <param name="destination">目标缓冲；长度不能超过窗口长度。</param>
  private static void CopyWindow(in RingBufferMemory<byte> window, Span<byte> destination)
  {
    var firstLength = Math.Min(destination.Length, window.First.Length);
    window.First.Span[..firstLength].CopyTo(destination);

    if (firstLength < destination.Length)
    {
      window.Second.Span[..(destination.Length - firstLength)].CopyTo(destination[firstLength..]);
    }
  }
}
