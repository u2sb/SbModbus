using System.Collections.Concurrent;
using System.Net.Sockets;
using SbModbus.TcpStream.NetCore;
using SbModbus.Transports.Utils;

using SbModbus.Compatibility;

namespace SbModbus.TcpStream;

#if !NETSTANDARD2_0 && !NET462_OR_GREATER

/// <summary>Unix Domain Socket 会话服务器：监听套接字文件并为每个客户端连接创建会话。</summary>
/// <remarks>
///   socket 文件在启动前清理残留、停止后删除；路径长度受平台限制（Linux 约 108 字节）。
///   会话数据由 <see cref="UdsSessionTransport" /> 写入接收环，由调用方的主动读取循环消费。
/// </remarks>
internal sealed class UdsSessionServer : ISessionServerFacade
{
  private readonly UnixDomainSocketEndPoint _endPoint;
  private readonly TcpSessionServerOptions _options;
  private readonly string _path;
  private readonly CancellationTokenSource _lifetime = new();
  private readonly ConcurrentDictionary<UdsSessionTransport, byte> _sessions = new();

  private Task? _acceptLoop;
  private volatile bool _isDisposed;
  private volatile bool _isListening;
  private Socket? _listener;

  internal UdsSessionServer(string path, TcpSessionServerOptions? options = null)
  {
    _path = path;
    _options = options ?? new TcpSessionServerOptions();
    _options.Validate();
    _endPoint = new UnixDomainSocketEndPoint(path);
  }

  /// <inheritdoc />
  public bool IsListening => _isListening;

  /// <inheritdoc />
  public int SessionCount => _sessions.Count;

  /// <inheritdoc />
  public System.Net.IPEndPoint? LocalEndPoint => null;

  /// <inheritdoc />
  public event Action<ITransport>? OnSessionConnected;

  /// <inheritdoc />
  public event Action<ITransport>? OnSessionDisconnected;

  /// <inheritdoc />
  public ValueTask StartAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();

    if (_isDisposed)
    {
      throw new InvalidOperationException("UDS session server has been disposed");
    }

    if (_isListening)
    {
      return ValueTaskCompat.CompletedTask;
    }

    PrepareSocketFile();

    var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
    try
    {
      socket.Bind(_endPoint);
      socket.Listen(_options.Backlog);
      RestrictSocketFileMode();
    }
    catch
    {
      socket.Dispose();
      throw;
    }

    _listener = socket;
    _isListening = true;
    _acceptLoop = Task.Run(() => AcceptLoopAsync(_lifetime.Token));
    SbLogger.Instance.Logger?.ZLogDebug($"UDS server started on {_path}");
    return ValueTaskCompat.CompletedTask;
  }

  /// <inheritdoc />
  public async ValueTask StopAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();

    _isListening = false;
    CancelLifetime();

    var listener = _listener;
    _listener = null;
    listener?.Dispose();

    if (_acceptLoop is { } acceptLoop)
    {
      try
      {
        await acceptLoop.ConfigureAwait(false);
      }
      catch (Exception ex)
      {
        SbLogger.Instance.Logger?.ZLogDebug($"UDS accept loop stop warning: {ex.Message}");
      }

      _acceptLoop = null;
    }

    foreach (var session in _sessions.Keys.ToArray())
    {
      if (_sessions.TryRemove(session, out _))
      {
        session.Dispose();
        TryNotifyDisconnected(session);
      }
    }

    TryDeleteSocketFile();
  }

  /// <inheritdoc />
  public void Dispose()
  {
    if (_isDisposed)
    {
      return;
    }

    _isDisposed = true;
    _isListening = false;

    CancelLifetime();
    _listener?.Dispose();
    _listener = null;

    foreach (var session in _sessions.Keys.ToArray())
    {
      if (_sessions.TryRemove(session, out _))
      {
        session.Dispose();
      }
    }

    TryDeleteSocketFile();
    OnSessionConnected = null;
    OnSessionDisconnected = null;
    GC.SuppressFinalize(this);
  }

  private async Task AcceptLoopAsync(CancellationToken ct)
  {
    while (!ct.IsCancellationRequested)
    {
      Socket client;
      try
      {
        var listener = _listener;
        if (listener is null)
        {
          break;
        }

        client = await listener.AcceptAsync(ct).ConfigureAwait(false);
      }
      catch (OperationCanceledException)
      {
        break;
      }
      catch (ObjectDisposedException)
      {
        break;
      }
      catch (SocketException ex)
      {
        SbLogger.Instance.Logger?.ZLogWarning(ex, $"UDS accept failed");
        break;
      }

      if (ct.IsCancellationRequested)
      {
        client.Dispose();
        break;
      }

      var transport = new UdsSessionTransport(client, HandleSessionClosed);
      _sessions[transport] = 0;
      SbLogger.Instance.Logger?.ZLogDebug($"UDS session accepted: {transport.SessionId}");

      try
      {
        OnSessionConnected?.Invoke(transport);
      }
      catch (Exception ex)
      {
        SbLogger.Instance.Logger?.ZLogError(ex, $"OnSessionConnected callback threw an exception");
      }
    }
  }

  private void HandleSessionClosed(UdsSessionTransport transport)
  {
    if (!_sessions.TryRemove(transport, out _))
    {
      return;
    }

    transport.Dispose();
    TryNotifyDisconnected(transport);
  }

  private void TryNotifyDisconnected(UdsSessionTransport transport)
  {
    try
    {
      OnSessionDisconnected?.Invoke(transport);
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogError(ex, $"OnSessionDisconnected callback threw an exception");
    }
  }

  private void CancelLifetime()
  {
    try
    {
      _lifetime.Cancel();
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogWarning(ex, $"UDS server cancel failed");
    }
  }

  /// <summary>启动前处理残留文件：普通文件拒绝启动，有活实例拒绝启动，连不上的残留 socket 删除。</summary>
  private void PrepareSocketFile()
  {
    if (!File.Exists(_path))
    {
      return;
    }

    if (IsRegularFile())
    {
      throw new InvalidOperationException(
        $"'{_path}' 已存在且是普通文件（或无法判定为 socket），未启动；请换一个路径或手工处理。");
    }

    using (var probe = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
    {
      try
      {
        probe.Connect(_endPoint);
        throw new InvalidOperationException($"'{_path}' 已有监听实例，未启动。");
      }
      catch (SocketException)
      {
        // 连不上：没有监听者的残留 socket，可以安全删除。
      }
    }

    TryDeleteSocketFile();
  }

  /// <summary>判断路径是否为普通文件（socket 无法按普通文件打开）。</summary>
  private bool IsRegularFile()
  {
    try
    {
      using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
      return true;
    }
    catch (IOException)
    {
      return false;
    }
    catch (UnauthorizedAccessException)
    {
      return true;
    }
  }

  /// <summary>收紧 socket 文件权限：默认 umask 可能让同机其它用户可连接。</summary>
  private void RestrictSocketFileMode()
  {
#if NET7_0_OR_GREATER
    if (OperatingSystem.IsWindows())
    {
      return;
    }

    try
    {
      File.SetUnixFileMode(_path,
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite);
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogDebug($"Set unix file mode failed for '{_path}': {ex.Message}");
    }
#endif
  }

  private void TryDeleteSocketFile()
  {
    try
    {
      File.Delete(_path);
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogWarning($"Failed to delete socket file '{_path}': {ex.Message}");
    }
  }
}

#else

/// <summary>Unix Domain Socket 会话服务器 —— netstandard2.0 存根，启动即抛 <see cref="PlatformNotSupportedException" />。</summary>
internal sealed class UdsSessionServer : ISessionServerFacade
{
  internal UdsSessionServer(string path, TcpSessionServerOptions? options = null) => throw CreateNotSupported();

  /// <inheritdoc />
  public bool IsListening => false;

  /// <inheritdoc />
  public int SessionCount => 0;

  /// <inheritdoc />
  public System.Net.IPEndPoint? LocalEndPoint => null;

  /// <inheritdoc />
  public event Action<ITransport>? OnSessionConnected
  {
    add { }
    remove { }
  }

  /// <inheritdoc />
  public event Action<ITransport>? OnSessionDisconnected
  {
    add { }
    remove { }
  }

  /// <inheritdoc />
  public ValueTask StartAsync(CancellationToken ct) => throw CreateNotSupported();

  /// <inheritdoc />
  public ValueTask StopAsync(CancellationToken ct) => ValueTaskCompat.CompletedTask;

  /// <inheritdoc />
  public void Dispose()
  {
  }

  private static PlatformNotSupportedException CreateNotSupported() =>
    new("Unix Domain Sockets are not supported on netstandard2.0.");
}

#endif
