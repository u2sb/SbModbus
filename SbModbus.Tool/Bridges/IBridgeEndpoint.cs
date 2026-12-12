namespace SbModbus.Tool.Bridges;

/// <summary>桥接端点运行期契约：单向收发与状态，不解析协议。</summary>
public interface IBridgeEndpoint : IAsyncDisposable
{
  /// <summary>端点定义标识。</summary>
  Guid ProfileId { get; }

  /// <summary>显示名。</summary>
  string Name { get; }

  /// <summary>端点类型。</summary>
  BridgeEndpointKind Kind { get; }

  /// <summary>是否已连接或正在监听。</summary>
  bool IsOpen { get; }

  /// <summary>当前是否有可写入的目标；服务端端点没有会话时为 <see langword="false" />。</summary>
  bool HasTargets { get; }

  /// <summary>服务端会话；单连接端点为空。</summary>
  IReadOnlyList<BridgeSessionInfo> Sessions { get; }

  /// <summary>收到数据；回调在传输线程上执行，数据已复制。</summary>
  event EventHandler<BridgeDataEventArgs>? DataReceived;

  /// <summary>连接断开等故障。</summary>
  event EventHandler<string>? Faulted;

  /// <summary>启动端点。</summary>
  /// <param name="ct">取消令牌。</param>
  /// <returns>启动任务。</returns>
  Task StartAsync(CancellationToken ct);

  /// <summary>发送数据；服务端端点广播到全部会话。</summary>
  /// <param name="data">数据。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>发送任务。</returns>
  ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken ct);
}
