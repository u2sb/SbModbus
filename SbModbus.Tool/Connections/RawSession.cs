using SbModbus.Transports;

namespace SbModbus.Tool.Connections;

/// <summary>原始字节会话：客户端通道的发送入口，接收由通道读循环发布到报文总线。</summary>
/// <param name="channelId">通道标识。</param>
/// <param name="transport">已连接的传输。</param>
internal sealed class RawSession(Guid channelId, ITransport transport) : IRawSession
{
  private static readonly IReadOnlyList<RawSessionInfo> NoSessions = [];

  private Guid? _targetSessionId;

  private bool _broadcast;

  /// <inheritdoc />
  public Guid ChannelId { get; } = channelId;

  /// <inheritdoc />
  public bool IsOpen => transport.IsConnected;

  /// <summary>客户端通道没有对端会话。</summary>
  public IReadOnlyList<RawSessionInfo> Sessions => NoSessions;

  /// <summary>仅服务端模式使用；客户端通道忽略。</summary>
  public Guid? TargetSessionId
  {
    get => _targetSessionId;
    set => _targetSessionId = value;
  }

  /// <summary>仅服务端模式使用；客户端通道忽略。</summary>
  public bool Broadcast
  {
    get => _broadcast;
    set => _broadcast = value;
  }

  /// <summary>发送数据；写入成功后由传输的发送回调发布 TX 帧。</summary>
  /// <param name="data">字节。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>发送任务。</returns>
  public async ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
  {
    if (!IsOpen)
    {
      throw new InvalidOperationException("通道未打开。");
    }

    if (data.IsEmpty)
    {
      return;
    }

    using var locked = await transport.LockAsync(ct).ConfigureAwait(false);
    await locked.WriteAsync(data, ct).ConfigureAwait(false);
  }
}
