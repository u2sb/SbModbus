using System.Net;
using SbModbus.Transports.Utils;
using SbModbus.TcpStream.NetCore;
using SbModbus.TcpStream.NetCore.Events;
using CommunityToolkit.Diagnostics;

using SbModbus.Compatibility;

namespace SbModbus.TcpStream;

/// <summary>TCP / UDS 会话传输 — 每个客户端连接对应一个会话，实现 <see cref="ITransport" />。</summary>
public class TcpSessionTransport : BaseTransport, ITransport
{
  private readonly TcpSession _session;
  private volatile bool _connected;

  /// <summary>包装一个 NetCore 会话并绑定接收目标。</summary>
  /// <param name="session">NetCore 会话。</param>
  /// <param name="receiveCapacity">接收环容量。</param>
  internal TcpSessionTransport(TcpSession session, int receiveCapacity)
  {
    Guard.IsNotNull(session);
    _session = session;
    SessionId = session.SessionId;
    RemoteEndPoint = session.RemoteEndPoint;

    if (receiveCapacity > 0)
    {
      ReceiveCapacity = receiveCapacity;
    }

    session.BindSink(ReceiveSink);
    session.OnDisconnected += OnSessionDisconnected;
    _connected = true;

    // 会话由服务器接受连接时创建，出生即已连接：State 必须与 IsConnected 一致，否则遍历会话判状态的调用方会全判成断开
    SetState(TransportState.Connected);
    Name = $"TCP-Session:{RemoteEndPoint?.ToString() ?? "(uds)"}";
  }

  /// <summary>会话唯一标识符。</summary>
  public Guid SessionId { get; }

  /// <summary>远端终结点（UDS 会话为 null）。</summary>
  public IPEndPoint? RemoteEndPoint { get; }

  /// <summary>会话是否已连接。</summary>
  public override bool IsConnected => _connected && _session.IsConnected;

  /// <summary>初始化会话（由服务器建立，无需额外初始化）。</summary>
  public override void Init()
  {
  }

  /// <summary>异步向会话写入数据。</summary>
  /// <param name="buffer">待发送的数据。</param>
  /// <param name="ct">取消令牌。</param>
  public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
  {
    if (!_connected)
    {
      ThrowHelper.ThrowInvalidOperationException("Session not connected");
    }

    await _session.SendAsync(buffer, ct).ConfigureAwait(false);
    DataSent(this, buffer);
  }

  /// <summary>连接会话（接受时已连接，返回当前连接状态）。</summary>
  /// <param name="ct">取消令牌。</param>
  /// <returns>是否已连接</returns>
  protected override ValueTask<bool> ConnectCoreAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();
    return ValueTaskCompat.FromResult(IsConnected);
  }

  /// <summary>断开会话。</summary>
  /// <param name="ct">取消令牌。</param>
  protected override async ValueTask DisconnectCoreAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();
    DetachSession();
    await _session.DisconnectAsync().ConfigureAwait(false);
    ConnectStateChanged(this, false);
  }

  /// <summary>重连会话（会话生命周期由服务端持有，等同返回当前连接状态）。</summary>
  /// <param name="ct">取消令牌。</param>
  /// <returns>是否已连接</returns>
  protected override ValueTask<bool> ReconnectCoreAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();
    return ValueTaskCompat.FromResult(IsConnected);
  }

  private void DetachSession()
  {
    if (!_connected)
    {
      return;
    }

    SbLogger.Instance.Logger?.ZLogDebug($"TCP session {SessionId} disconnecting");
    _connected = false;
    _session.OnDisconnected -= OnSessionDisconnected;
  }

  /// <inheritdoc />
  protected override void OnDispose()
  {
    DetachSession();
    _session.Dispose();
  }

  /// <inheritdoc />
  protected override async ValueTask OnDisposedAsync()
  {
    await _session.DisposeAsync().ConfigureAwait(false);
  }

  private void OnSessionDisconnected(object? sender, DisconnectedEventArgs e)
  {
    _connected = false;
    ConnectStateChanged(this, false);
  }
}
