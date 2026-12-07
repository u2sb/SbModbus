using System.Buffers;
using System.Net;
using System.Net.Sockets;
using SbModbus.Transports.Utils;

using SbModbus.Compatibility;

namespace SbModbus.TcpStream;

#if !NETSTANDARD2_0 && !NET462_OR_GREATER

/// <summary>UDS 会话传输（服务端侧）：socket 收到的字节写入接收环，供主动读取循环消费。</summary>
internal sealed class UdsSessionTransport : BaseTransport
{
  private const int ReceiveBufferSize = 8192;

  private readonly CancellationTokenSource _lifetime = new();
  private readonly Action<UdsSessionTransport> _onClosed;
  private readonly Task _readLoop;
  private readonly Socket _socket;

  private int _closed;

  /// <summary>包装一个已接受的 UDS 客户端套接字。</summary>
  /// <param name="socket">已连接的套接字。</param>
  /// <param name="onClosed">会话关闭回调（由服务器移除会话）。</param>
  internal UdsSessionTransport(Socket socket, Action<UdsSessionTransport> onClosed)
  {
    _socket = socket;
    _onClosed = onClosed;
    SessionId = Guid.NewGuid();
    Name = "UDS-Session";

    // 会话在 accept 之后创建，出生即已连接：State 必须与 IsConnected 一致
    SetState(TransportState.Connected);
    _readLoop = Task.Run(() => ReadLoopAsync(_lifetime.Token));
  }

  /// <summary>会话唯一标识符。</summary>
  public Guid SessionId { get; }

  /// <summary>UDS 会话无远端 IP 终结点。</summary>
  public IPEndPoint? RemoteEndPoint => null;

  /// <inheritdoc />
  public override bool IsConnected => Volatile.Read(ref _closed) == 0 && _socket.Connected;

  /// <summary>初始化会话（由服务器创建，无需额外初始化）。</summary>
  public override void Init()
  {
  }

  /// <summary>异步向会话写入数据。</summary>
  /// <param name="buffer">待发送的数据。</param>
  /// <param name="ct">取消令牌。</param>
  public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
  {
    if (!IsConnected)
    {
      throw new InvalidOperationException("UDS session is disconnected");
    }

    await _socket.SendAsync(buffer, SocketFlags.None, ct).ConfigureAwait(false);
    DataSent(this, buffer);
  }

  /// <summary>连接会话（接受时已连接，返回当前连接状态）。</summary>
  /// <param name="ct">取消令牌。</param>
  /// <returns>是否已连接。</returns>
  protected override ValueTask<bool> ConnectCoreAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();
    return ValueTaskCompat.FromResult(IsConnected);
  }

  /// <summary>断开会话。</summary>
  /// <param name="ct">取消令牌。</param>
  protected override ValueTask DisconnectCoreAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();
    CloseSocket();
    return ValueTaskCompat.CompletedTask;
  }

  /// <summary>重连会话（会话生命周期由服务端持有，等同返回当前连接状态）。</summary>
  /// <param name="ct">取消令牌。</param>
  /// <returns>是否已连接。</returns>
  protected override ValueTask<bool> ReconnectCoreAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();
    return ValueTaskCompat.FromResult(IsConnected);
  }

  /// <inheritdoc />
  protected override void OnDispose() => CloseSocket();

  /// <inheritdoc />
  protected override async ValueTask OnDisposedAsync()
  {
    if (!TransportDisposeWait.WaitBounded(_readLoop, 2000))
    {
      SbLogger.Instance.Logger?.ZLogWarning($"UDS session read loop exit timed out");
    }

    await base.OnDisposedAsync().ConfigureAwait(false);
  }

  private async Task ReadLoopAsync(CancellationToken ct)
  {
    var buffer = ArrayPool<byte>.Shared.Rent(ReceiveBufferSize);
    try
    {
      while (!ct.IsCancellationRequested)
      {
        int read;
        try
        {
          read = await _socket.ReceiveAsync(buffer.AsMemory(), SocketFlags.None, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
          break;
        }
        catch (ObjectDisposedException)
        {
          break;
        }
        catch (SocketException)
        {
          break;
        }

        if (read <= 0)
        {
          break;
        }

        ReceiveData(buffer.AsSpan(0, read));
      }
    }
    finally
    {
      ArrayPool<byte>.Shared.Return(buffer);
      CloseSocket();
    }
  }

  private void CloseSocket()
  {
    if (Interlocked.Exchange(ref _closed, 1) != 0)
    {
      return;
    }

    try
    {
      _lifetime.Cancel();
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogWarning(ex, $"UDS session cancel failed");
    }

    try
    {
      _socket.Dispose();
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogWarning(ex, $"UDS session socket dispose failed");
    }

    SetState(TransportState.Disconnected);
    _onClosed(this);
  }
}

#else

/// <summary>UDS 会话传输 —— netstandard2.0 存根；服务端启动即抛 <see cref="PlatformNotSupportedException" />。</summary>
internal sealed class UdsSessionTransport : BaseTransport
{
  internal UdsSessionTransport(Socket socket, Action<UdsSessionTransport> onClosed) =>
    throw new PlatformNotSupportedException("Unix Domain Sockets are not supported on netstandard2.0.");

  /// <summary>会话唯一标识符。</summary>
  public Guid SessionId { get; } = Guid.Empty;

  /// <summary>UDS 会话无远端 IP 终结点。</summary>
  public IPEndPoint? RemoteEndPoint => null;

  /// <inheritdoc />
  public override bool IsConnected => false;

  /// <inheritdoc />
  public override void Init()
  {
  }

  /// <inheritdoc />
  public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) =>
    throw new PlatformNotSupportedException("Unix Domain Sockets are not supported on netstandard2.0.");

  /// <inheritdoc />
  protected override ValueTask<bool> ConnectCoreAsync(CancellationToken ct) => ValueTaskCompat.FromResult(false);

  /// <inheritdoc />
  protected override ValueTask DisconnectCoreAsync(CancellationToken ct) => ValueTaskCompat.CompletedTask;

  /// <inheritdoc />
  protected override ValueTask<bool> ReconnectCoreAsync(CancellationToken ct) => ValueTaskCompat.FromResult(false);
}

#endif
