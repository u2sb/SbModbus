using System.Threading.Channels;
using SbModbus.Protocol.Modbus;

using SbModbus.Compatibility;

namespace SbModbus.Transports;

/// <summary>
///   Modbus 传输层服务器抽象 — 管理监听和会话生命周期。
///   TCP、UDP、串口各自实现此接口。
///   负责解析 Modbus 帧并按 StationId 路由到已注册的 Channel。
///   此接口专为 Modbus 协议特化：帧类型固定为 <see cref="ModbusFrameMessage" />，
///   帧解析委托固定为 <see cref="TryParseFrameDelegate" />。
/// </summary>
public interface IModbusTransportServer : IDisposable
{
  /// <summary>
  ///   获取一个值，该值指示服务器当前是否在监听连接。
  /// </summary>
  public bool IsListening { get; }

  /// <summary>
  ///   获取当前活跃的会话数量。
  /// </summary>
  public int SessionCount { get; }

  /// <summary>
  ///   获取或设置帧解析器。
  ///   由 <see cref="Protocol.Modbus.ModbusServer.BaseModbusServer" /> 在启动时注入。
  /// </summary>
  public TryParseFrameDelegate FrameParser { set; }

  /// <summary>
  ///   注册站号。ModbusServer 调用此方法注册其关心的站号。
  ///   注册后，服务器只将匹配 StationId 的帧写入对应的 ChannelWriter。
  /// </summary>
  /// <param name="stationId">从站地址。</param>
  /// <param name="writer">对应 ModbusServer 的帧 Channel Writer。</param>
  public void RegisterStation(byte stationId, ChannelWriter<ModbusFrameMessage> writer);

  /// <summary>
  ///   取消注册站号。
  /// </summary>
  /// <param name="stationId">从站地址。</param>
  public void UnregisterStation(byte stationId);

  /// <summary>
  /// 异步启动监听。
  /// 如果已经在监听中，则立即返回。
  /// </summary>
  /// <param name="ct">取消令牌。</param>
  /// <returns>表示异步操作的任务。</returns>
  public ValueTask StartAsync(CancellationToken ct = default);

  /// <summary>
  /// 异步停止监听并断开所有会话。
  /// 如果已经停止，则立即返回。
  /// </summary>
  /// <param name="ct">取消令牌。</param>
  /// <returns>表示异步操作的任务。</returns>
  public ValueTask StopAsync(CancellationToken ct = default);

  /// <summary>
  ///   新会话连接时触发。
  /// </summary>
  public event Action<ITransport>? OnSessionConnected;

  /// <summary>
  ///   会话断开时触发。
  /// </summary>
  public event Action<ITransport>? OnSessionDisconnected;
}
