using System.Net;
using SbModbus.Transports.Utils;
using SbModbus.TcpStream.NetCore;
using CommunityToolkit.Diagnostics;

using SbModbus.Compatibility;

namespace SbModbus.TcpStream;

/// <summary>UDP 会话传输 — 每个远程端点对应一个会话，实现 <see cref="ITransport" />。</summary>
public class UdpSessionTransport : BaseTransport, ITransport
{
  private readonly UdpSession _session;
  private readonly BestUdpServer _server;
  private volatile bool _connected;

  /// <summary>包装一个 NetCore UDP 会话并绑定接收目标。</summary>
  /// <param name="session">NetCore UDP 会话。</param>
  /// <param name="server">会话所属的 NetCore UDP 服务器（用于发送）。</param>
  /// <param name="receiveCapacity">接收环容量。</param>
  internal UdpSessionTransport(UdpSession session, BestUdpServer server, int receiveCapacity)
  {
    Guard.IsNotNull(session);
    Guard.IsNotNull(server);

    _session = session;
    _server = server;
    SessionId = session.SessionId;
    RemoteEndPoint = session.RemoteEndPoint;

    if (receiveCapacity > 0)
    {
      ReceiveCapacity = receiveCapacity;
    }

    session.AttachSink(ReceiveSink);
    _connected = true;

    // 会话由服务器首次收到报文时创建，出生即已连接：State 必须与 IsConnected 一致
    SetState(TransportState.Connected);
    Name = $"UDP-Session:{RemoteEndPoint.Address}:{RemoteEndPoint.Port}";
  }

  /// <summary>会话唯一标识符。</summary>
  public Guid SessionId { get; }

  /// <summary>远端终结点。</summary>
  public IPEndPoint RemoteEndPoint { get; }

  /// <summary>会话是否可用（UDP 会话在创建后即视为可用，直到本端显式断开）。</summary>
  public override bool IsConnected => _connected && _session.IsActive;

  /// <summary>初始化会话（由服务器创建，无需额外初始化）。</summary>
  public override void Init()
  {
  }

  /// <summary>异步向该会话的远程端点写入数据。</summary>
  /// <param name="buffer">待发送的数据。</param>
  /// <param name="ct">取消令牌。</param>
  public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
  {
    if (!_connected)
    {
      ThrowHelper.ThrowInvalidOperationException("UDP session is disconnected");
    }

    await _server.SendAsync(_session, buffer, ct).ConfigureAwait(false);
    DataSent(this, buffer);
  }

  /// <summary>连接会话（UDP 会话在创建时已可用，返回当前连接状态）。</summary>
  /// <param name="ct">取消令牌。</param>
  /// <returns>是否已连接</returns>
  protected override ValueTask<bool> ConnectCoreAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();
    return ValueTaskCompat.FromResult(IsConnected);
  }

  /// <summary>断开会话（仅本端停止投递；UDP 无连接可关闭）。</summary>
  /// <param name="ct">取消令牌。</param>
  protected override ValueTask DisconnectCoreAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();
    DisconnectLocal();
    return ValueTaskCompat.CompletedTask;
  }

  /// <summary>标记本端断开并解除接收目标（幂等）。</summary>
  private void DisconnectLocal()
  {
    if (!_connected)
    {
      return;
    }

    SbLogger.Instance.Logger?.ZLogDebug($"UDP session {RemoteEndPoint} disconnecting");
    _connected = false;
    _session.DetachSink(ReceiveSink);
    ConnectStateChanged(this, false);
  }

  /// <summary>重连会话（UDP 会话由服务端持有，等同返回当前连接状态）。</summary>
  /// <param name="ct">取消令牌。</param>
  /// <returns>是否已连接</returns>
  protected override ValueTask<bool> ReconnectCoreAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();
    return ValueTaskCompat.FromResult(IsConnected);
  }

  /// <inheritdoc />
  protected override void OnDispose()
  {
    DisconnectLocal();
    _session.Dispose();
  }
}
