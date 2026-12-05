namespace SbModbus.Transports;

/// <summary>
///   传输数据 I/O 接口。
///   定义数据收发操作和相应的事件通知。
///   实现此接口的类型通常也实现 <see cref="ITransportConnection" />。
/// </summary>
public interface ITransportIO
{
  /// <summary>
  ///   当数据被接收时触发。
  ///   数据已写入接收环；事件参数携带本次提交的新增区间（<see cref="DataReceivedEventArgs.Data" />）。
  /// </summary>
  /// <remarks>
  ///   <list type="bullet">
  ///     <item>
  ///       <description>不补发历史数据：订阅之前已到达的数据不会被派发；需要历史数据请用 <see cref="ITransport.OpenReader" />。</description>
  ///     </item>
  ///     <item>
  ///       <description>派发快照：派发先取订阅者快照再逐个调用；该轮中途退订不会打断该轮已在快照中的回调，下一轮起生效。</description>
  ///     </item>
  ///     <item>
  ///       <description>处理器在接收线程上同步执行，应尽量快；不要阻塞、不要跨 <c>await</c>、不要把 <see cref="DataReceivedEventArgs.Data" /> 带出回调。</description>
  ///     </item>
  ///     <item>
  ///       <description>必须及时消费或复制：接收环是覆盖环，长时间不消费、甚至一直不消费，后续写入会覆盖最旧数据。</description>
  ///     </item>
  ///     <item>
  ///       <description>单个处理器抛出的异常会被捕获并记日志，不影响其余处理器。</description>
  ///     </item>
  ///   </list>
  /// </remarks>
  public event DataReceivedHandler? OnDataReceived;

  /// <summary>
  ///   当数据被发送时触发。
  ///   处理器在发送线程上执行，不应执行长时间阻塞操作。
  /// </summary>
  public event DataSentHandler? OnDataSent;

  /// <summary>
  ///   清除读缓冲区中的数据。
  ///   此方法仅限实现类型和 <see cref="ITransport.LockedTransport" /> 调用。
  /// </summary>
  /// <param name="ct">取消令牌。</param>
  /// <returns>表示异步操作的任务。</returns>
#if NETSTANDARD2_0
  public ValueTask ClearReadBufferAsync(CancellationToken ct = default);
#else
  protected ValueTask ClearReadBufferAsync(CancellationToken ct = default);
#endif

  /// <summary>
  ///   异步写入数据到传输通道。
  ///   此方法仅限实现类型和 <see cref="ITransport.LockedTransport" /> 调用。
  /// </summary>
  /// <param name="buffer">待写入的数据。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>表示异步操作的任务。</returns>
#if NETSTANDARD2_0
  public
#else
  protected
#endif
    ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default);

  /// <summary>
  ///   异步从接收环拷贝数据：内部为 Peek + copy + Advance。
  ///   与主动读取方 <see cref="ITransport.OpenReader" /> 共用同一 Head，同一时刻只应有一个消费者推进。
  /// </summary>
  /// <param name="buffer">接收数据的缓冲区。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>实际读取的字节数。</returns>
#if NETSTANDARD2_0
  public
#else
  protected
#endif
    ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default);
}
