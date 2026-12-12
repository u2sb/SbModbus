using SbModbus.Protocol.Modbus.ModbusClient;

namespace SbModbus.Tool.Connections;

/// <summary>通道运行状态。</summary>
public enum ChannelState
{
  /// <summary>未打开。</summary>
  Closed,

  /// <summary>正在打开。</summary>
  Opening,

  /// <summary>已打开。</summary>
  Open,

  /// <summary>打开失败或运行期故障。</summary>
  Faulted
}

/// <summary>通道状态变化。</summary>
/// <param name="ChannelId">通道标识。</param>
/// <param name="State">新状态。</param>
/// <param name="Message">附加说明（失败原因等）。</param>
public sealed record ChannelStateChangedEventArgs(Guid ChannelId, ChannelState State, string? Message);

/// <summary>协议会话：由通道创建，页面只读不写。</summary>
public interface IChannelSession
{
  /// <summary>所属通道。</summary>
  Guid ChannelId { get; }

  /// <summary>会话是否可用。</summary>
  bool IsOpen { get; }
}

/// <summary>服务端会话信息。</summary>
/// <param name="Id">会话标识。</param>
/// <param name="Remote">对端描述。</param>
/// <param name="ConnectedAt">连入时间。</param>
public readonly record struct RawSessionInfo(Guid Id, string Remote, DateTimeOffset ConnectedAt);

/// <summary>原始字节会话（串口助手 / UDP / TCP 服务端）。</summary>
public interface IRawSession : IChannelSession
{
  /// <summary>服务端会话列表；客户端通道为空。</summary>
  IReadOnlyList<RawSessionInfo> Sessions { get; }

  /// <summary>服务端模式下的目标会话；为 <see langword="null" /> 且未广播时不可发送。</summary>
  Guid? TargetSessionId { get; set; }

  /// <summary>服务端模式下是否广播到全部会话。</summary>
  bool Broadcast { get; set; }

  /// <summary>发送数据。</summary>
  /// <param name="data">字节。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>发送任务。</returns>
  ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default);
}

/// <summary>Modbus 主站会话。</summary>
public interface IModbusMasterSession : IChannelSession
{
  /// <summary>单次请求超时（毫秒）；不大于 0 时沿用通道的读/写超时。</summary>
  int RequestTimeoutMs { get; set; }

  /// <summary>
  ///   底层协议客户端：设备层按它构造，页面直接改 <c>ReadTimeout</c> / <c>WriteTimeout</c> 即可换单次请求超时。
  /// </summary>
  /// <remarks>会话不拥有客户端生命周期，客户端由通道创建与释放。</remarks>
  BaseModbusClient Client { get; }

  /// <summary>读线圈或离散输入。</summary>
  /// <param name="unitId">站号。</param>
  /// <param name="address">起始地址。</param>
  /// <param name="count">数量。</param>
  /// <param name="discreteInputs">是否为离散输入（FC02）；否则为线圈（FC01）。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>位数组。</returns>
  ValueTask<bool[]> ReadBitsAsync(int unitId, int address, int count, bool discreteInputs,
    CancellationToken ct = default);

  /// <summary>读保持寄存器或输入寄存器。</summary>
  /// <param name="unitId">站号。</param>
  /// <param name="address">起始地址。</param>
  /// <param name="count">数量。</param>
  /// <param name="inputRegisters">是否为输入寄存器（FC04）；否则为保持寄存器（FC03）。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>寄存器值。</returns>
  ValueTask<ushort[]> ReadRegistersAsync(int unitId, int address, int count, bool inputRegisters,
    CancellationToken ct = default);

  /// <summary>写单个寄存器（FC06）。</summary>
  /// <param name="unitId">站号。</param>
  /// <param name="address">地址。</param>
  /// <param name="value">值。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>写入任务。</returns>
  ValueTask WriteSingleRegisterAsync(int unitId, int address, ushort value, CancellationToken ct = default);

  /// <summary>写多个寄存器（FC16）。</summary>
  /// <param name="unitId">站号。</param>
  /// <param name="address">起始地址。</param>
  /// <param name="values">值。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>写入任务。</returns>
  ValueTask WriteMultipleRegistersAsync(int unitId, int address, ushort[] values, CancellationToken ct = default);

  /// <summary>写单个线圈（FC05）。</summary>
  /// <param name="unitId">站号。</param>
  /// <param name="address">地址。</param>
  /// <param name="value">值。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>写入任务。</returns>
  ValueTask WriteSingleCoilAsync(int unitId, int address, bool value, CancellationToken ct = default);

  /// <summary>写多个线圈（FC15）。</summary>
  /// <param name="unitId">站号。</param>
  /// <param name="address">起始地址。</param>
  /// <param name="values">值。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>写入任务。</returns>
  ValueTask WriteMultipleCoilsAsync(int unitId, int address, bool[] values, CancellationToken ct = default);
}

/// <summary>按通道取协议会话的门面。</summary>
public interface IChannelSessions
{
  /// <summary>取原始字节会话。</summary>
  /// <param name="channelId">通道标识。</param>
  /// <returns>会话；协议不符或未打开时为 <see langword="null" />。</returns>
  IRawSession? GetRaw(Guid channelId);

  /// <summary>取 Modbus 主站会话。</summary>
  /// <param name="channelId">通道标识。</param>
  /// <returns>会话；协议不符或未打开时为 <see langword="null" />。</returns>
  IModbusMasterSession? GetModbusMaster(Guid channelId);
}

/// <summary>通道管理：创建、打开、关闭与查询。</summary>
public interface IChannelManager : IChannelSessions, IAsyncDisposable
{
  /// <summary>全部通道定义。</summary>
  IReadOnlyList<ChannelProfile> Profiles { get; }

  /// <summary>通道状态变化。</summary>
  event EventHandler<ChannelStateChangedEventArgs>? StateChanged;

  /// <summary>按协议新建通道定义。</summary>
  /// <param name="protocol">协议身份。</param>
  /// <returns>新通道定义。</returns>
  ChannelProfile Add(ChannelProtocol protocol);

  /// <summary>删除通道；已打开时先关闭。</summary>
  /// <param name="channelId">通道标识。</param>
  /// <returns>删除任务。</returns>
  Task RemoveAsync(Guid channelId);

  /// <summary>查找通道定义。</summary>
  /// <param name="channelId">通道标识。</param>
  /// <returns>定义或 <see langword="null" />。</returns>
  ChannelProfile? Find(Guid channelId);

  /// <summary>查询通道状态。</summary>
  /// <param name="channelId">通道标识。</param>
  /// <returns>状态。</returns>
  ChannelState GetState(Guid channelId);

  /// <summary>打开通道（使用通道配置里的默认协议）。</summary>
  /// <param name="channelId">通道标识。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>打开任务。</returns>
  Task OpenAsync(Guid channelId, CancellationToken ct = default);

  /// <summary>按工具需要的协议身份打开通道。</summary>
  /// <param name="channelId">通道标识。</param>
  /// <param name="protocol">协议身份。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>打开任务。</returns>
  Task OpenAsync(Guid channelId, ChannelProtocol protocol, CancellationToken ct = default);

  /// <summary>查询通道当前使用的协议身份。</summary>
  /// <param name="channelId">通道标识。</param>
  /// <returns>协议身份；通道不存在时返回 <see langword="null" />。</returns>
  ChannelProtocol? GetProtocol(Guid channelId);

  /// <summary>关闭通道。</summary>
  /// <param name="channelId">通道标识。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>关闭任务。</returns>
  Task CloseAsync(Guid channelId, CancellationToken ct = default);

  /// <summary>关闭全部通道。</summary>
  /// <param name="ct">取消令牌。</param>
  /// <returns>关闭任务。</returns>
  Task CloseAllAsync(CancellationToken ct = default);
}
