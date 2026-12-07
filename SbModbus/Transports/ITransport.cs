using Sb.Extensions.System.Threading;

using SbModbus.Compatibility;

namespace SbModbus.Transports;

/// <summary>
/// 表示接收数据到达时触发的同步回调方法（推送消费）。
/// 数据已写入传输的接收环；回调在接收线程上执行，不持有任何缓冲锁。
/// </summary>
/// <remarks>
/// <para>
/// 同步约束：<see cref="DataReceivedEventArgs.Data" /> 只是当前 ring 的视图，仅在本回调期间有效；
/// 不要逃逸出回调、不要跨 <c>await</c>，需要保留时请复制。
/// </para>
/// <para>
/// 消费纪律：事件只通知“有数据到达”，不移动 Head；需要主动消费请用 <see cref="ITransport.OpenReader" />
/// 的 <c>PeekAsync</c> / <c>Advance</c>。处理器应尽快返回，单个处理器抛出的异常会被捕获并记日志，不影响其余处理器。
/// </para>
/// </remarks>
/// <param name="sender">触发事件的传输对象。</param>
/// <param name="e">本次提交的新增区间；数据报还携带 <see cref="DataReceivedEventArgs.IsDatagram" /> 与远端地址。</param>
public delegate void DataReceivedHandler(ITransport sender, DataReceivedEventArgs e);

/// <summary>
///   表示数据成功发送后触发的同步回调方法。
/// </summary>
/// <param name="sender">触发事件的传输对象。</param>
/// <param name="data">已发送的数据。</param>
public delegate void DataSentHandler(ITransport sender, ReadOnlyMemory<byte> data);

/// <summary>
///   表示连接或状态改变时触发的回调方法。
/// </summary>
/// <typeparam name="T">状态值的类型。</typeparam>
/// <param name="sender">触发事件的传输对象。</param>
/// <param name="state">新的状态值。</param>
public delegate void DataTransportStateHandler<in T>(ITransport sender, T state);

/// <summary>
///   传输连接状态。比 <see cref="ITransportConnection.IsConnected" /> 的布尔语义更完整：
///   可区分“正在连接 / 正在断开”与“已断开”。
/// </summary>
/// <remarks>
///   各传输的观测能力不同：能观测中间态者（如 <c>TcpClientTransport</c>）会发射四个状态；
///   只能区分通 / 断者（串口、命名管道、匿名管道、文件 / 共享内存、会话传输）
///   只会发射 <see cref="Connected" /> 与 <see cref="Disconnected" />。
/// </remarks>
public enum TransportState
{
  /// <summary>未连接（初始状态；连接失败或断开后回到此状态）。</summary>
  Disconnected,

  /// <summary>正在连接。仅能观测中间态的传输会发射（如 TCP / UDP 客户端）。</summary>
  Connecting,

  /// <summary>已连接。</summary>
  Connected,

  /// <summary>正在断开。仅能观测中间态的传输会发射（如 TCP 客户端）。</summary>
  Disconnecting
}

/// <summary>
///   传输接口 — 组合连接管理、数据 I/O、锁和接收缓冲。
///   拆分为 <see cref="ITransportConnection" /> 和 <see cref="ITransportIO" /> 两个更小粒度的接口，
///   新协议或传输层实现者可选择实现部分职责。
/// </summary>
public interface ITransport : ITransportConnection, ITransportIO, IDisposable
{
  /// <summary>
  ///   获取用于同步和异步操作的传输锁。
  /// </summary>
  public AsyncLock TransportLock { get; }

  /// <summary>
  ///   获取当前连接状态（初始为 <see cref="TransportState.Disconnected" />）。
  ///   能观测中间态的传输才会给出 <see cref="TransportState.Connecting" /> 等过渡值，
  ///   其余传输只在 <see cref="TransportState.Connected" /> 与
  ///   <see cref="TransportState.Disconnected" /> 之间切换。
  /// </summary>
  public TransportState State { get; }

  /// <summary>
  ///   当连接状态改变时触发。
  ///   处理器在底层传输线程上执行，不应执行长时间阻塞操作。
  /// </summary>
  public event DataTransportStateHandler<bool>? OnConnectStateChanged;

  /// <summary>
  ///   当连接状态改变时触发，携带更完整的 <see cref="TransportState" />（含
  ///   <see cref="TransportState.Connecting" /> / <see cref="TransportState.Disconnecting" />）。
  ///   仅在状态真正变化时触发（同一状态重复设置不重复触发）。
  ///   处理器在底层传输线程上执行，不应执行长时间阻塞操作。
  /// </summary>
  public event DataTransportStateHandler<TransportState>? OnStateChanged;

  /// <summary>接收缓冲中未消费的字节数。</summary>
  public int BufferedBytes { get; }

  /// <summary>
  ///   获取主消费者读取器：同一传输同一时刻只允许一个，重复打开抛 <see cref="InvalidOperationException" />。
  ///   读取器释放后缓冲数据保留，可交给事件订阅或下一次读取继续消费。
  /// </summary>
  public TransportReader OpenReader();

#if !NETSTANDARD2_0
  /// <summary>
  ///   获取传输同步锁（阻塞）。
  ///   返回一个 <see cref="LockedTransport" /> 结构体，在 <see langword="using" /> 块内可安全操作传输层读写，
  ///   释放时自动解锁。
  /// </summary>
  public LockedTransport Lock() => LockedTransport.Lock(this);

  /// <summary>
  ///   获取传输同步锁（异步）。
  ///   返回一个 <see cref="LockedTransport" /> 结构体，在 <see langword="using" /> 块内可安全操作传输层读写，
  ///   释放时自动解锁（结构体只实现 <see cref="IDisposable" />，不能用 <c>await using</c>）。
  /// </summary>
  /// <param name="ct">取消令牌。</param>
  public ValueTask<LockedTransport> LockAsync(CancellationToken ct = default) => LockedTransport.LockAsync(this, ct);
#endif

  /// <summary>
  ///   传输锁结构体。
  ///   持有传输层的排他锁，在 <see langword="using" /> 范围内保证线程安全读写。
  ///   释放时自动调用 <see cref="AsyncLock.InnerLock" /> 的 Dispose。
  /// </summary>
  public readonly struct LockedTransport : IDisposable
  {
    /// <summary>
    ///   同步获取传输锁。
    /// </summary>
    internal static LockedTransport Lock(ITransport transport)
    {
      var l = transport.TransportLock.Lock();
      return new LockedTransport(transport, l);
    }

    /// <summary>
    ///   异步获取传输锁。
    /// </summary>
    internal static async ValueTask<LockedTransport> LockAsync(ITransport transport,
      CancellationToken ct = default)
    {
      var l = await transport.TransportLock.LockAsync(ct).ConfigureAwait(false);
      return new LockedTransport(transport, l);
    }

    /// <summary>
    ///   获取被锁定的传输实例。
    /// </summary>
    public ITransport Transport { get; }

    private readonly AsyncLock.InnerLock _locker;

    private LockedTransport(ITransport transport, AsyncLock.InnerLock locker)
    {
      Transport = transport;
      _locker = locker;
    }

    /// <summary>
    ///   释放传输锁，允许其他线程访问传输层。
    /// </summary>
    public void Dispose() => _locker.Dispose();

    /// <summary>
    ///   清除传输层的读缓冲区。
    /// </summary>
    /// <param name="ct">取消令牌。</param>
    public ValueTask ClearReadBufferAsync(CancellationToken ct = default) => Transport.ClearReadBufferAsync(ct);

    /// <summary>
    /// 在锁保护下异步写入数据。
    /// 同步写入请使用 <c>TransportLock</c> + 传输的异步写入，
    /// 或由调用方自行桥接（库不提供锁内同步桥接）。
    /// </summary>
    /// <param name="buffer">待写入的数据。</param>
    /// <param name="ct">取消令牌。</param>
    public ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) =>
      Transport.WriteAsync(buffer, ct);

    /// <summary>
    /// 在锁保护下异步读取数据（Peek + copy + Advance）。
    /// 需要先看后取请直接用 <see cref="ITransport.OpenReader" />。
    /// </summary>
    /// <param name="buffer">接收数据的缓冲区。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>实际读取的字节数。</returns>
    public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) =>
      Transport.ReadAsync(buffer, ct);
  }
}

#if NETSTANDARD2_0
/// <summary>netstandard2.0 不支持默认接口实现，用扩展方法提供与 <see cref="ITransport" /> 相同的锁入口。</summary>
public static class TransportLockExtensions
{
  /// <summary>获取传输同步锁（阻塞）。</summary>
  /// <param name="transport">传输实例。</param>
  /// <returns>持锁句柄。</returns>
  public static ITransport.LockedTransport Lock(this ITransport transport) =>
    ITransport.LockedTransport.Lock(transport);

  /// <summary>获取传输同步锁（异步）。</summary>
  /// <param name="transport">传输实例。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>持锁句柄。</returns>
  public static ValueTask<ITransport.LockedTransport> LockAsync(this ITransport transport,
    CancellationToken ct = default) =>
    ITransport.LockedTransport.LockAsync(transport, ct);
}
#endif
