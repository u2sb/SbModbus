using SbModbus.Transports;

namespace SbModbus.Tool.Connections;

/// <summary>单条通道的运行时资源与状态。</summary>
/// <remarks>字段只在持有 <see cref="ChannelManager" /> 的管理锁时修改；状态可被任意线程读取。</remarks>
internal sealed class ChannelRuntime(Guid profileId, ushort key)
{
  /// <summary>通道定义标识。</summary>
  public Guid ProfileId { get; } = profileId;

  /// <summary>帧通道键，运行期唯一。</summary>
  public ushort Key { get; } = key;

  /// <summary>当前状态。</summary>
  public volatile ChannelState State = ChannelState.Closed;

  /// <summary>本次打开使用的协议身份，由打开它的工具决定。</summary>
  public ChannelProtocol Protocol = ChannelProtocol.Raw;

  /// <summary>最近一次状态说明（失败原因等）。</summary>
  public string? Message;

  /// <summary>是否正在关闭；置位后忽略传输层发来的状态变化。</summary>
  public volatile bool Closing;

  /// <summary>客户端传输；未打开时为 <see langword="null" />。</summary>
  public ITransport? Transport;

  /// <summary>原始字节会话；未打开时为 <see langword="null" />。</summary>
  public IRawSession? Session;

  /// <summary>Modbus 主站会话；未打开时为 <see langword="null" />。</summary>
  public IModbusMasterSession? ModbusMaster;

  /// <summary>接收帧监听器；订阅传输的接收事件并发布 RX 帧。</summary>
  public TransportFrameListener? FrameListener;

  /// <summary>已订阅的发送回调，释放时用于退订。</summary>
  public DataSentHandler? SentHandler;

  /// <summary>已订阅的传输状态回调，释放时用于退订。</summary>
  public DataTransportStateHandler<TransportState>? StateHandler;
}
