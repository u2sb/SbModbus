using System.Net;
using Sb.Extensions.System.Buffers;
using Sb.Extensions.System.Threading;
using SbModbus.Transports.Reconnect;
using SbModbus.Transports.Utils;
using CommunityToolkit.Diagnostics;

using SbModbus.Compatibility;
using SbModbus.Transports.Buffers;

namespace SbModbus.Transports;

/// <summary>基本传输抽象类。</summary>
/// <remarks>
///   <para>该类实现 <see cref="IAsyncDisposable" />，接口 <see cref="ITransport" /> 不加，避免破坏外部实现者。同步 <see cref="Dispose" /> 只取消并释放资源、不等待后台循环；需要等待后台循环（如管道读循环）退出时用 <see cref="DisposeAsync" />。</para>
///   <para>
///     接收缓冲为专用 SPSC 字节环：写端经 <see cref="Writer" />，提交后调 <see cref="Publish" />；读端经 <see cref="OpenReader" /> 的
///     <c>PeekAsync</c> / <c>Advance</c>，或 <see cref="ReadAsync" /> 便捷拷贝。环写满时覆盖最旧数据，不等待消费者。
///   </para>
///   <para>
///     连接入口收口：<see cref="ConnectAsync" /> / <see cref="DisconnectAsync" /> / <see cref="ReconnectAsync" /> 为不可覆写的包装。
///     <see cref="ConnectAsync" /> / <see cref="DisconnectAsync" /> 是正常操作，进入前作废在飞重连后直接执行核心，不与门禁合并；
///     只有 <see cref="ReconnectAsync" /> 经过 <see cref="ReconnectGate" />（多个调用方共享一条传输时单飞、强制取消、代次作废）。
///     派生类实现 <see cref="ConnectCoreAsync" /> / <see cref="DisconnectCoreAsync" /> / <see cref="ReconnectCoreAsync" />，
///     核心方法内禁止再调用公开的 Connect / Disconnect / Reconnect（会重入仲裁而自等待）。
///   </para>
/// </remarks>
public abstract class BaseTransport : ITransport, IAsyncDisposable, IReceiveSink
{
  private readonly DataReceivedEventArgs _receiveArgs;
  private readonly RingBufferWriter<byte> _writer;

  // 接收订阅链：不可变前插链表，派发无锁且零分配
  private ReceiveSubscription? _receiveSubscriptions;

  // 订阅链读写锁：add/remove 与 Dispose 并发保护（派发侧只读快照）
  private readonly Lock _subscriptionGate = new();

  // 主动读取方租约：0 空闲，1 已占用
  private int _readerLease;

  // 拷贝式 ReadAsync 在途标记：与 reader 租约共同保证同一时刻只有一个消费者推进 Head
  private int _copyReadActive;

  // 最近一次 reader Peek 的 Head：Advance 相对该 Head 推进
  private uint _readerPeekHead;
  private bool _readerPeeked;

  // 有数据到达时唤醒等待中的 Peek / ReadAsync
  private readonly SemaphoreSlim _dataAvailable = new(0);

  private SpscByteRingBuffer _ring = new();
  private int _receiveCapacity = SpscByteRingBuffer.DefaultCapacity;

  // 连接状态（由 SetState 维护；Disconnected 为初始状态）
  private volatile TransportState _state = TransportState.Disconnected;

  /// <summary>创建传输实例。</summary>
  protected BaseTransport()
  {
    _writer = new RingBufferWriter<byte>(_ring);
    _receiveArgs = new DataReceivedEventArgs(this);
  }

  /// <inheritdoc />
  public string Name { get; set; } = "";

  /// <inheritdoc />
  public AsyncLock TransportLock { get; } = new();

  /// <inheritdoc />
  public TransportState State => _state;

  /// <inheritdoc />
  public abstract bool IsConnected { get; }

  /// <inheritdoc />
  public virtual int ReadTimeout { get; set; } = 2000;

  /// <inheritdoc />
  public virtual int WriteTimeout { get; set; } = 2000;

  #region 读写

  /// <inheritdoc />
  public abstract void Init();

  /// <summary>重连仲裁门（每个传输实例一个；惰性创建，线程安全）。</summary>
  /// <remarks>
  ///   门只管重连：<see cref="ConnectAsync" /> / <see cref="DisconnectAsync" /> 直接执行核心，
  ///   只在进入前作废在飞重连。补偿断开委托传的是断开核心，仅用于"旧重连迟到完成却把链路留成连接态"的收尾。
  /// </remarks>
  internal ReconnectGate Gate => LazyInitializer.EnsureInitialized(ref _reconnectGate,
    () => new ReconnectGate(ReconnectCoreAsync, () => IsConnected, DisconnectCoreAsync))!;

  private ReconnectGate? _reconnectGate;

  /// <summary>
  ///   连接（不可覆写）。正常操作，强制执行：作废在飞重连后直接调用 <see cref="ConnectCoreAsync" />，不与门禁合并、不等待。
  /// </summary>
  /// <param name="ct">取消令牌（进入前检查，并透传给连接核心）。</param>
  /// <returns>是否已连接。</returns>
  /// <exception cref="OperationCanceledException">进入前已取消。</exception>
  /// <remarks>
  ///   已连接时不再短路：由连接核心自己判断幂等（NetCore 的连接入口自带去重）。
  ///   作废在飞重连不等待其结算：旧操作迟到完成只丢弃结果，不补偿断开（连接本来就希望链路可用）。
  ///   已释放时按 bool 契约返回 <see langword="false" />（不执行核心、不抛 <see cref="ObjectDisposedException" />）。
  /// </remarks>
  public ValueTask<bool> ConnectAsync(CancellationToken ct = default)
  {
    ct.ThrowIfCancellationRequested();

    if (_disposed)
    {
      return ValueTaskCompat.FromResult(false);
    }

    Gate.CancelInFlight("强制连接", compensateStaleCompletion: false);

    return ConnectCoreAsync(ct);
  }

  /// <summary>
  ///   断开（不可覆写）。正常操作，强制执行：先作废在飞重连，再直接调用 <see cref="DisconnectCoreAsync" />，不等待门禁操作结算。
  /// </summary>
  /// <param name="ct">取消令牌（进入前检查，并透传给断开核心）。</param>
  /// <remarks>
  ///   不等待在飞重连：在接收事件回调内调用也直接执行（没有"登记后延迟断开"的路径，因此不会自等待）。
  ///   旧重连迟到完成却把链路留成连接态时由门做一次补偿断开。
  /// </remarks>
  public ValueTask DisconnectAsync(CancellationToken ct = default)
  {
    ct.ThrowIfCancellationRequested();

    Gate.CancelInFlight("强制断开", compensateStaleCompletion: true);

    return DisconnectCoreAsync(ct);
  }

  /// <summary>
  ///   重连（不可覆写）。唯一经过仲裁门的入口：单飞、等待者共享结果、强制取消后旧操作不复活；
  ///   已连接时仍执行一次强制重连（保留"先拆后连"语义）。
  /// </summary>
  /// <param name="ct">取消令牌：owner 的令牌进入核心，等待者的令牌只结束自己的等待。</param>
  /// <returns>重连后是否已连接。</returns>
  /// <exception cref="OperationCanceledException">调用方取消，或本次操作被强制取消 / 释放。</exception>
  public ValueTask<bool> ReconnectAsync(CancellationToken ct = default) => Gate.ReconnectAsync(ct);

  /// <summary>建立连接的核心实现（由 <see cref="ConnectAsync" /> 直接调用，不经过仲裁门；不得再调用公开的 Connect / Disconnect / Reconnect）。</summary>
  /// <param name="ct">取消令牌（调用方令牌）。</param>
  /// <returns>是否已连接。</returns>
  protected abstract ValueTask<bool> ConnectCoreAsync(CancellationToken ct);

  /// <summary>断开的核心实现（由 <see cref="DisconnectAsync" /> 直接调用，也用于门内旧重连迟到完成的补偿断开；不得再调用公开的 Connect / Disconnect / Reconnect）。</summary>
  /// <param name="ct">取消令牌。</param>
  protected abstract ValueTask DisconnectCoreAsync(CancellationToken ct);

  /// <summary>重连的核心实现（由仲裁门调用；"先拆后连"须内部调 <c>*CoreAsync</c>，不得调公开入口）。</summary>
  /// <param name="ct">取消令牌（owner 令牌 + 强制取消 / 释放取消）。</param>
  /// <returns>重连后是否已连接。</returns>
  protected abstract ValueTask<bool> ReconnectCoreAsync(CancellationToken ct);

  /// <summary>
  ///   <c>Init</c> 入口守卫：重连在飞时拒绝重建介质，避免绕过仲裁。
  /// </summary>
  /// <param name="operation">调用方名称（用于异常信息）。</param>
  /// <exception cref="InvalidOperationException">重连正在进行。</exception>
  protected void ThrowIfConnectionBusy(string operation)
  {
    if (Gate.IsBusy)
    {
      ThrowHelper.ThrowInvalidOperationException(
        $"{GetType().Name} [{Name}] 正在重连，不能调用 {operation}（会绕过传输层重连仲裁）。");
    }
  }

  /// <inheritdoc />
  public virtual string GetTransportInfo() => Name;

  /// <summary>
  ///   便捷读取：从接收环拷贝最多 <paramref name="buffer" /> 长度的数据并消费（Peek + copy + Advance）。
  ///   无数据时等待，直到有数据、取消或传输释放。
  /// </summary>
  /// <param name="buffer">目标缓冲。</param>
  /// <param name="ct">取消令牌；传输释放时抛 <see cref="ObjectDisposedException" />。</param>
  /// <returns>实际读取的字节数。</returns>
  /// <remarks>
  ///   内部不占用 <see cref="OpenReader" /> 的租约，但与之共用同一 Head：
  ///   同一时刻只允许一个消费者，ReadAsync 与 OpenReader 不能并发或混用；违反时抛 <see cref="InvalidOperationException" />。
  /// </remarks>
  public virtual async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
  {
    if (buffer.IsEmpty)
    {
      return 0;
    }

    AcquireCopyRead();

    try
    {
      while (true)
      {
        ThrowIfDisposedForReceive();

        _ring.TryPeekMemory(buffer.Length, out var window, out var position);
        if (!window.IsEmpty)
        {
          var length = CopyWindow(window, buffer.Span);
          _ring.AdvanceFrom((uint)position.Head, length);
          return length;
        }

        await WaitForDataAsync(ct).ConfigureAwait(false);
      }
    }
    finally
    {
      Volatile.Write(ref _copyReadActive, 0);
    }
  }

  /// <summary>占用拷贝读消费者位：与 reader 租约互斥（原子操作，无锁）。</summary>
  private void AcquireCopyRead()
  {
    if (Interlocked.CompareExchange(ref _copyReadActive, 1, 0) != 0)
    {
      throw new InvalidOperationException(
        $"{GetType().Name} [{Name}] 已有 ReadAsync 在读取；同一传输同一时刻只允许一个消费者。");
    }

    if (Volatile.Read(ref _readerLease) != 0)
    {
      Volatile.Write(ref _copyReadActive, 0);
      throw new InvalidOperationException(
        $"{GetType().Name} [{Name}] 已存在打开的 TransportReader；ReadAsync 不能与主动读者混用。");
    }
  }

  /// <inheritdoc />
  public abstract ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default);

  /// <inheritdoc />
  public virtual ValueTask ClearReadBufferAsync(CancellationToken ct = default)
  {
    ClearBuffer();
    return ValueTaskCompat.CompletedTask;
  }

  #endregion

  #region 消息接收和发送事件

  /// <inheritdoc />
  /// <remarks>
  ///   订阅时不补发历史数据；事件在接收线程上同步派发，<see cref="DataReceivedEventArgs.Data" /> 仅回调期间有效。
  ///   处理器逐个 try-catch，单个异常不影响其他处理器。
  /// </remarks>
  public event DataReceivedHandler? OnDataReceived
  {
    add
    {
      if (value is null)
      {
        return;
      }

      lock (_subscriptionGate)
      {
        _receiveSubscriptions = new ReceiveSubscription(value, _receiveSubscriptions);
      }
    }
    remove
    {
      if (value is null)
      {
        return;
      }

      lock (_subscriptionGate)
      {
        var removed = false;
        _receiveSubscriptions = RemoveSubscription(_receiveSubscriptions, value, ref removed);
      }
    }
  }

  /// <inheritdoc />
  public event DataSentHandler? OnDataSent;

  /// <inheritdoc />
  public event DataTransportStateHandler<bool>? OnConnectStateChanged;

  /// <summary>
  ///   连接状态变更事件（完整状态，含 <see cref="TransportState.Connecting" /> 等过渡态）。
  ///   由 <see cref="SetState" /> 在状态真正变化时触发。
  ///   处理器在底层传输线程上执行；每个处理器独立 try-catch，单个处理器抛异常不影响后续处理器。
  /// </summary>
  public event DataTransportStateHandler<TransportState>? OnStateChanged;

  /// <summary>触发连接状态变更事件。</summary>
  /// <remarks>先派发布尔事件，再做完整状态记账，保持既有连接与断开路径的时序；状态记账不能插到布尔事件前面，否则会改变读循环断开路径的时序。每个处理器独立 try-catch，单个处理器抛异常不影响后续处理器。状态日志统一由 <see cref="SetState" /> 记录一条。</remarks>
  /// <param name="sender">触发事件的传输对象。</param>
  /// <param name="isConnected">当前连接状态。</param>
  protected void ConnectStateChanged(ITransport sender, bool isConnected)
  {
    var connectHandlers = OnConnectStateChanged;
    if (connectHandlers is not null)
    {
      foreach (var d in connectHandlers.GetInvocationList())
      {
        var handler = (DataTransportStateHandler<bool>)d;
        try
        {
          handler(sender, isConnected);
        }
        catch (Exception ex)
        {
          SbLogger.Instance.Logger?.ZLogError(ex, $"OnConnectStateChanged callback threw an exception");
        }
      }
    }

    // 追加（不影响上面的既有路径）：维护完整状态并派发 OnStateChanged
    SetState(isConnected ? TransportState.Connected : TransportState.Disconnected);
  }

  /// <summary>
  ///   静默设置连接状态（不派发 <see cref="OnStateChanged" />）。
  ///   仅供重建介质等内部复位使用（此时不应产生对外可见的状态通知）。
  /// </summary>
  /// <param name="state">新的连接状态。</param>
  protected void ResetState(TransportState state) => _state = state;

  /// <summary>推进连接状态并派发 <see cref="OnStateChanged" />（仅在状态真正变化时）。</summary>
  /// <param name="state">新的连接状态。</param>
  /// <remarks>不派发 <see cref="OnConnectStateChanged" />：布尔兼容事件只由 <see cref="ConnectStateChanged" /> 负责，二者互不干扰。每个处理器独立 try-catch。</remarks>
  protected void SetState(TransportState state)
  {
    if (_state == state)
    {
      return;
    }

    var old = _state;
    _state = state;

    SbLogger.Instance.Logger?.ZLogDebug(
      $"{GetType().Name} state changed [{Name} {GetTransportInfo()}]: {old} -> {state}");

    var stateHandlers = OnStateChanged;
    if (stateHandlers is null)
    {
      return;
    }

    foreach (var d in stateHandlers.GetInvocationList())
    {
      var handler = (DataTransportStateHandler<TransportState>)d;
      try
      {
        handler(this, state);
      }
      catch (Exception ex)
      {
        SbLogger.Instance.Logger?.ZLogError(ex, $"OnStateChanged callback threw an exception");
      }
    }
  }

  /// <summary>
  ///   触发数据发送事件。
  ///   子类在成功发送数据后调用此方法。
  ///   每个处理器独立 try-catch，单个处理器抛异常不影响后续处理器。
  /// </summary>
  /// <param name="sender">触发事件的传输对象</param>
  /// <param name="data">已发送的数据</param>
  protected virtual void DataSent(ITransport sender, ReadOnlyMemory<byte> data)
  {
    // 逐帧原始字节属于 Trace：协议层已在 Debug 记录请求/响应十六进制，此处仅用于排查 socket 分段/部分写。
    if (SbLogger.Instance.IsTraceEnabled)
    {
      SbLogger.Instance.Logger?.ZLogTrace($"Data sent [{sender.GetTransportInfo()}]: {SbLogger.Instance.ToHexString(data.Span)}");
    }

    var sentHandlers = OnDataSent;
    if (sentHandlers is null)
    {
      return;
    }

    foreach (var d in sentHandlers.GetInvocationList())
    {
      var handler = (DataSentHandler)d;
      try
      {
        handler(sender, data);
      }
      catch (Exception ex)
      {
        SbLogger.Instance.Logger?.ZLogError(ex, $"OnDataSent callback threw an exception");
      }
    }
  }

  #endregion

  #region 接收缓冲

  /// <summary>接收环写端；NetCore 直接把链路数据写入后调用 <see cref="Publish" />。</summary>
  internal RingBufferWriter<byte> Writer => _writer;

  /// <summary>接收写入端点（接口形态，便于传给 NetCore 内部实现）。</summary>
  internal IReceiveSink ReceiveSink => this;

  /// <summary>
  ///   接收容量（字节）。默认 64KB，内部向上取整到 2 的幂；getter 返回实际 ring 容量。
  ///   仅在未连接时允许修改（Init / Connect 前设置），已连接时抛 <see cref="InvalidOperationException" />。
  ///   长期不消费时，后续写入会覆盖最旧数据。
  /// </summary>
  public int ReceiveCapacity
  {
    get => _receiveCapacity;
    set
    {
      if (value <= 0)
      {
        throw new ArgumentOutOfRangeException(nameof(value), value, "接收容量必须为正数。");
      }

      if (IsConnected)
      {
        throw new InvalidOperationException(
          $"{GetType().Name} [{Name}] 已连接，不能修改接收容量；请在连接前设置。");
      }

      var ring = new SpscByteRingBuffer(value);
      _receiveCapacity = ring.Capacity;

      if (ring.Capacity == _ring.Capacity)
      {
        return;
      }

      _ring = ring;
      _writer.Attach(ring);

      // 新环为空：清掉旧环遗留的数据可用信号
      while (_dataAvailable.Wait(0))
      {
      }
    }
  }

  /// <inheritdoc />
  public int BufferedBytes => _ring.Count;

  /// <inheritdoc />
  public TransportReader OpenReader()
  {
    if (_disposed)
    {
      throw new ObjectDisposedException(GetType().Name, "The transport has been disposed.");
    }

    if (Interlocked.CompareExchange(ref _readerLease, 1, 0) != 0)
    {
      throw new InvalidOperationException(
        $"{GetType().Name} [{Name}] 已存在打开的 TransportReader；同一时刻只允许一个主动读取方。");
    }

    if (Volatile.Read(ref _copyReadActive) != 0)
    {
      Interlocked.Exchange(ref _readerLease, 0);
      throw new InvalidOperationException(
        $"{GetType().Name} [{Name}] 已有 ReadAsync 在读取；TransportReader 不能与之混用。");
    }

    _readerPeeked = false;
    return new TransportReader(this);
  }

  /// <summary>供 <see cref="TransportReader" /> 在释放时归还租约。</summary>
  internal void ReleaseReader()
  {
    _readerPeeked = false;
    Interlocked.Exchange(ref _readerLease, 0);
  }

  /// <summary>供 <see cref="TransportReader" /> 调用：查看从 Head 起的窗口，不移动 Head；无数据时等待。</summary>
  /// <param name="maxBytes">窗口上限（正数）。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>可读窗口。</returns>
  internal async ValueTask<RingBufferMemory<byte>> PeekForReaderAsync(int maxBytes, CancellationToken ct)
  {
    if (maxBytes <= 0)
    {
      throw new ArgumentOutOfRangeException(nameof(maxBytes), maxBytes, "读取窗口必须为正数。");
    }

    while (true)
    {
      ThrowIfDisposedForReceive();

      _ring.TryPeekMemory(maxBytes, out var window, out var position);
      if (!window.IsEmpty)
      {
        _readerPeekHead = (uint)position.Head;
        _readerPeeked = true;
        return window;
      }

      await WaitForDataAsync(ct).ConfigureAwait(false);
    }
  }

  /// <summary>供 <see cref="TransportReader" /> 调用：等待下一次数据提交 / 取消 / 释放，不移动 Head。</summary>
  /// <param name="ct">取消令牌；已释放时抛 <see cref="ObjectDisposedException" />。</param>
  internal async ValueTask WaitForDataArrivalAsync(CancellationToken ct)
  {
    ThrowIfDisposedForReceive();
    await WaitForDataAsync(ct).ConfigureAwait(false);
  }

  /// <summary>供 <see cref="TransportReader" /> 调用：相对最近一次 Peek 的 Head 推进，超过可读长度时截断。</summary>
  /// <param name="consumed">已消费字节数。</param>
  /// <remarks>写者覆盖或 Clear 已把 Head 前移时不会从新 Head 再推进，避免吞掉读者未看过的字节。</remarks>
  internal void AdvanceReader(int consumed)
  {
    ThrowIfDisposedForReceive();

    var peeked = _readerPeeked;
    var fromHead = peeked ? _readerPeekHead : _ring.Head;
    _readerPeeked = false;

    _ring.AdvanceFrom(fromHead, consumed);
  }

  /// <summary>
  ///   接收数据写入环并发布一次事件；保留给串口 / 管道 / 文件等按块接收的传输（数据报请直接用 <see cref="Publish" /> 传元数据）。
  /// </summary>
  /// <param name="data">本次接收的数据。</param>
  protected void ReceiveData(ReadOnlySpan<byte> data)
  {
    if (data.IsEmpty)
    {
      return;
    }

    if (_disposed)
    {
      SbLogger.Instance.Logger?.ZLogWarning($"Attempted to write buffer after dispose, ignoring");
      return;
    }

    _writer.Write(data);
    Publish(data.Length);
  }

  /// <summary>发布本次提交的新增数据：唤醒主动读取方，并按需派发 <see cref="OnDataReceived" />。</summary>
  /// <param name="length">本次新增字节数；&lt;= 0 时不派发。</param>
  /// <param name="isDatagram">是否为独立数据报。</param>
  /// <param name="remoteEndPoint">数据报远端地址。</param>
  internal void Publish(int length, bool isDatagram = false, IPEndPoint? remoteEndPoint = null)
  {
    if (length <= 0)
    {
      return;
    }

    SignalDataAvailable();

    var handlers = Volatile.Read(ref _receiveSubscriptions);
    if (handlers is null)
    {
      return;
    }

    // 优先用写端记录的本批起点；提交后被消费/清空导致对不上时退化为按 Tail 反推
    var (_, tail, buffered) = _ring.GetSnapshot();
    if (buffered <= 0)
    {
      return;
    }

    var effective = Math.Min(length, buffered);
    var start = _writer.LastCommitLength >= effective
      ? _writer.LastCommitStart
      : unchecked(tail - (uint)effective);

    if (unchecked(start + (uint)effective) != tail)
    {
      start = unchecked(tail - (uint)effective);
    }

    var data = _ring.GetWindow(start, effective);

    _receiveArgs.Reset(this, data, isDatagram, remoteEndPoint);

    for (var node = handlers; node is not null; node = node.Next)
    {
      try
      {
        node.Handler(this, _receiveArgs);
      }
      catch (Exception ex)
      {
        SbLogger.Instance.Logger?.ZLogError(ex, $"OnDataReceived callback threw an exception");
      }
    }
  }

  RingBufferWriter<byte> IReceiveSink.Writer => _writer;

  void IReceiveSink.Publish(int length, bool isDatagram, IPEndPoint? remoteEndPoint) =>
    Publish(length, isDatagram, remoteEndPoint);

  /// <summary>排空接收环中的可读数据并重置等待信号。</summary>
  /// <remarks>Clear 只推进 Head，不丢弃在飞写段；与接收并发时，Clear 之后提交的数据仍会保留。</remarks>
  protected void ClearBuffer()
  {
    while (_dataAvailable.Wait(0))
    {
    }

    _ring.Clear();

    // Clear 与接收并发：若 Clear 之后已有新数据提交，确保等待方仍能被唤醒。
    if (_ring.Count > 0 && _dataAvailable.CurrentCount == 0)
    {
      SignalDataAvailable();
    }
  }

  private void SignalDataAvailable()
  {
    if (_dataAvailable.CurrentCount != 0)
    {
      return;
    }

    try
    {
      _dataAvailable.Release();
    }
    catch (SemaphoreFullException)
    {
      // 并发发布已补过信号
    }
    catch (ObjectDisposedException)
    {
      // 对象已释放
    }
  }

  private async ValueTask WaitForDataAsync(CancellationToken ct)
  {
    // 调用方 ct 不可取消时直接等 _disposeCts，省掉每次分配 linked CTS
    using var linkedCts = ct.CanBeCanceled
      ? CancellationTokenSource.CreateLinkedTokenSource(ct, _disposeCts.Token)
      : null;
    var waitToken = linkedCts?.Token ?? _disposeCts.Token;

    try
    {
      await _dataAvailable.WaitAsync(waitToken).ConfigureAwait(false);
    }
    catch (OperationCanceledException) when (_disposed)
    {
      throw new ObjectDisposedException(GetType().Name,
        "A read was in progress when the transport was disposed.");
    }
  }

  private void ThrowIfDisposedForReceive()
  {
    if (_disposed)
    {
      throw new ObjectDisposedException(GetType().Name, "The transport has been disposed.");
    }
  }

  /// <summary>把窗口内容复制到目标 Span，返回实际复制长度。</summary>
  private static int CopyWindow(in RingBufferMemory<byte> window, Span<byte> destination)
  {
    var length = Math.Min(window.Length, destination.Length);
    var first = Math.Min(length, window.First.Length);
    window.First.Span[..first].CopyTo(destination);
    if (length > first)
    {
      window.Second.Span[..(length - first)].CopyTo(destination[first..]);
    }

    return length;
  }

  private sealed class ReceiveSubscription(DataReceivedHandler handler, ReceiveSubscription? next)
  {
    internal readonly DataReceivedHandler Handler = handler;
    internal readonly ReceiveSubscription? Next = next;
  }

  /// <summary>复制链表并移除第一个匹配的处理器（保持节点不可变，派发侧无需加锁）。</summary>
  private static ReceiveSubscription? RemoveSubscription(ReceiveSubscription? node, DataReceivedHandler handler,
    ref bool removed)
  {
    if (node is null)
    {
      return null;
    }

    var next = RemoveSubscription(node.Next, handler, ref removed);
    if (!removed && node.Handler == handler)
    {
      removed = true;
      return next;
    }

    return ReferenceEquals(next, node.Next) ? node : new ReceiveSubscription(node.Handler, next);
  }

  #endregion

  #region 销毁

  // 防止重复释放的标志位
  private volatile bool _disposed;
  private readonly Lock _disposeLock = new();

  // 释放时取消在途读取等待的取消源
  private readonly CancellationTokenSource _disposeCts = new();

  /// <inheritdoc />
  public void Dispose()
  {
    if (_disposed)
    {
      return;
    }

    lock (_disposeLock)
    {
      if (_disposed)
      {
        return;
      }

      _disposed = true;

      // 先收口仲裁：在飞连接 / 重连作废（owner 取消、等待者有界结束），之后不再接受新的连接
      TryCleanup("MarkDisposing", () => _reconnectGate?.MarkDisposing());

      try
      {
        _disposeCts.Cancel();
      }
      catch (Exception ex)
      {
        // 取消回调抛出的异常不能阻断后续清理
        SbLogger.Instance.Logger?.ZLogWarning(ex, $"Cancel dispose token failed");
      }

      // 逐步清理：任一步抛异常都不阻断后续步骤，也不让 Dispose 违约抛异常
      TryCleanup("OnDispose", OnDispose);
      TryCleanup("OnDisposeUnmanaged", OnDisposeUnmanaged);

      // 清理后必须摘掉订阅与事件：对象已标记释放，仍持有外部引用会泄漏
      lock (_subscriptionGate)
      {
        _receiveSubscriptions = null;
      }

      Interlocked.Exchange(ref _readerLease, 0);
      OnDataSent = null;
      OnConnectStateChanged = null;
      OnStateChanged = null;

      // 不释放 _disposeCts / _dataAvailable：在途 ReadAsync 与订阅注册可能仍持有它们，
      // 释放会让等待者抛 ObjectDisposedException 或永久挂起；二者无定时器与句柄，交由 GC 回收。
    }

    SbLogger.Instance.Logger?.ZLogInformation($"Transport disposed [{Name} {GetTransportInfo()}]");
    GC.SuppressFinalize(this);

    void TryCleanup(string step, Action action)
    {
      try
      {
        action();
      }
      catch (Exception ex)
      {
        SbLogger.Instance.Logger?.ZLogWarning(ex, $"Transport dispose step {step} failed [{Name}]");
      }
    }
  }

  /// <inheritdoc />
  /// <remarks>异步释放：先执行同步释放（取消并释放介质，唤醒不响应取消令牌的读循环），再等待派生类声明的后台工作退出。等待有界，不会无限挂起；也不在同步路径内等待可能由自身调用栈触发的后台循环，避免自死锁。</remarks>
  public async ValueTask DisposeAsync()
  {
    // 先同步释放：取消 + 关闭介质，唤醒读循环；此步骤本身不等待后台循环
    Dispose();

    // 再等待后台循环真正退出（派生类实现；默认无操作）
    await OnDisposedAsync().ConfigureAwait(false);
  }

  /// <summary>
  ///   异步释放钩子：同步 <see cref="Dispose" /> 完成后调用，派生类可在此有界等待后台循环退出。
  ///   默认无操作（没有后台循环的传输无需实现）。
  /// </summary>
  protected virtual ValueTask OnDisposedAsync() => ValueTaskCompat.CompletedTask;

  /// <summary>释放托管资源。子类可覆写以释放自身持有的托管对象。</summary>
  protected virtual void OnDispose()
  {
  }

  /// <summary>释放非托管资源。子类可覆写以释放句柄等非托管对象。</summary>
  protected virtual void OnDisposeUnmanaged()
  {
  }

  #endregion
}
