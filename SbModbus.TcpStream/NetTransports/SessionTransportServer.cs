using System.Collections.Concurrent;
using SbModbus.Transports.Utils;
using CommunityToolkit.Diagnostics;

using SbModbus.Compatibility;

namespace SbModbus.TcpStream;

/// <summary>
///   多会话传输服务器内部基类：管理监听启停、会话字典、会话事件与资源释放。
///   会话数据传输由下游主动读取会话传输（<c>OpenReader</c> / <c>ReadAsync</c>），基类不做推送分发。
/// </summary>
/// <typeparam name="TServer">NetCore 服务器类型。</typeparam>
/// <typeparam name="TSession">NetCore 会话类型。</typeparam>
internal abstract class SessionTransportServer<TServer, TSession> : IDisposable
  where TServer : class
  where TSession : class
{
  private readonly Lock _gate = new();
  private readonly ConcurrentDictionary<Guid, BaseTransport> _sessions = new();

  private volatile bool _isDisposed;
  private volatile bool _isListening;
  private TServer? _server;

  /// <summary>当前 NetCore 服务器实例（未启动或已停止时为 null）。</summary>
  protected TServer? Server => Volatile.Read(ref _server);

  /// <summary>获取服务器当前是否在监听连接。</summary>
  internal bool IsListening => _isListening;

  /// <summary>获取当前活跃的会话数量。</summary>
  internal int SessionCount => _sessions.Count;

  /// <summary>新会话连接事件。</summary>
  internal event Action<ITransport>? OnSessionConnected;

  /// <summary>会话断开事件。</summary>
  internal event Action<ITransport>? OnSessionDisconnected;

  /// <summary>异步启动服务器。绑定 / 启动失败异常向调用方传播。</summary>
  /// <param name="ct">取消令牌：仅用于启动前的取消检查，不绑定服务器生命周期。</param>
  internal async ValueTask StartAsync(CancellationToken ct = default)
  {
    ct.ThrowIfCancellationRequested();

    if (_isDisposed)
    {
      ThrowHelper.ThrowInvalidOperationException("Transport server has been disposed");
    }

    if (_isListening)
    {
      return;
    }

    TServer server;
    lock (_gate)
    {
      server = CreateServerCore();
      _server = server;
    }

    try
    {
      AttachSessionEvents(server);
      await StartServerCoreAsync(server, CancellationToken.None).ConfigureAwait(false);
    }
    catch
    {
      DetachSessionEvents(server);
      lock (_gate)
      {
        _server = null;
      }

      (server as IDisposable)?.Dispose();
      throw;
    }

    _isListening = true;
    SbLogger.Instance.Logger?.ZLogInformation($"Transport server started: {typeof(TServer).Name}");
  }

  /// <summary>异步停止服务器并断开所有会话。</summary>
  /// <param name="ct">取消令牌。</param>
  internal async ValueTask StopAsync(CancellationToken ct = default)
  {
    ct.ThrowIfCancellationRequested();

    TServer? server;
    lock (_gate)
    {
      server = _server;
      _server = null;
      _isListening = false;
    }

    if (server is null)
    {
      return;
    }

    DetachSessionEvents(server);
    await StopServerCoreAsync(server).ConfigureAwait(false);
    (server as IDisposable)?.Dispose();

    await DisconnectAllSessionsAsync().ConfigureAwait(false);
    SbLogger.Instance.Logger?.ZLogInformation($"Transport server stopped: {typeof(TServer).Name}");
  }

  /// <summary>释放服务器与所有会话资源。</summary>
  public void Dispose()
  {
    if (_isDisposed)
    {
      return;
    }

    _isDisposed = true;

    TServer? server;
    lock (_gate)
    {
      server = _server;
      _server = null;
      _isListening = false;
    }

    if (server is not null)
    {
      DetachSessionEvents(server);
      (server as IDisposable)?.Dispose();
    }

    foreach (var kv in _sessions)
    {
      try
      {
        kv.Value.Dispose();
      }
      catch (Exception ex)
      {
        SbLogger.Instance.Logger?.ZLogDebug($"Session dispose warning: {ex.Message}");
      }
    }

    _sessions.Clear();
    OnSessionConnected = null;
    OnSessionDisconnected = null;

    GC.SuppressFinalize(this);
  }

  /// <summary>创建 NetCore 服务器实例（尚未启动）。</summary>
  protected abstract TServer CreateServerCore();

  /// <summary>订阅 NetCore 服务器的会话建立 / 移除事件。</summary>
  protected abstract void AttachSessionEvents(TServer server);

  /// <summary>退订会话事件（必须幂等）。</summary>
  protected abstract void DetachSessionEvents(TServer server);

  /// <summary>启动 NetCore 服务器。</summary>
  protected abstract ValueTask StartServerCoreAsync(TServer server, CancellationToken ct);

  /// <summary>停止 NetCore 服务器（幂等）。</summary>
  protected abstract ValueTask StopServerCoreAsync(TServer server);

  /// <summary>会话唯一标识。</summary>
  protected abstract Guid GetSessionId(TSession session);

  /// <summary>会话描述（日志用）。</summary>
  protected abstract string DescribeSession(TSession session);

  /// <summary>为会话创建传输包装（同时绑定接收目标）。</summary>
  protected abstract BaseTransport CreateSessionTransportCore(TServer server, TSession session);

  /// <summary>注册新会话并触发会话连接事件。</summary>
  protected void OnSessionCreated(TSession session)
  {
    var server = _server;
    if (server is null || _isDisposed)
    {
      return;
    }

    var transport = CreateSessionTransportCore(server, session);
    if (!_sessions.TryAdd(GetSessionId(session), transport))
    {
      SbLogger.Instance.Logger?.ZLogWarning($"Failed to add session {DescribeSession(session)} to collection");
      transport.Dispose();
      return;
    }

    SbLogger.Instance.Logger?.ZLogDebug($"Session accepted: {DescribeSession(session)}");

    try
    {
      OnSessionConnected?.Invoke(transport);
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogError(ex, $"OnSessionConnected callback threw an exception");
    }
  }

  /// <summary>移除会话、异步断开包装并触发会话断开事件。</summary>
  protected void OnSessionRemoved(TSession session)
  {
    if (!_sessions.TryRemove(GetSessionId(session), out var transport))
    {
      return;
    }

    // 本方法运行在 NetCore 的会话断开回调里：同步等待断开会自等待同一清理过程，因此只发起不等待。
    _ = DisconnectSessionAsync(transport);

    SbLogger.Instance.Logger?.ZLogDebug($"Session closed: {DescribeSession(session)}");

    try
    {
      OnSessionDisconnected?.Invoke(transport);
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogError(ex, $"OnSessionDisconnected callback threw an exception");
    }
  }

  private static async Task DisconnectSessionAsync(BaseTransport transport)
  {
    try
    {
      await transport.DisconnectAsync().ConfigureAwait(false);
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogDebug($"Session disconnect warning: {ex.Message}");
    }
  }

  private async ValueTask DisconnectAllSessionsAsync()
  {
    foreach (var key in _sessions.Keys.ToArray())
    {
      if (!_sessions.TryRemove(key, out var transport))
      {
        continue;
      }

      try
      {
        await transport.DisconnectAsync().ConfigureAwait(false);
      }
      catch (Exception ex)
      {
        SbLogger.Instance.Logger?.ZLogDebug($"Session disconnect warning: {ex.Message}");
      }

      try
      {
        OnSessionDisconnected?.Invoke(transport);
      }
      catch (Exception ex)
      {
        SbLogger.Instance.Logger?.ZLogError(ex, $"OnSessionDisconnected callback threw an exception");
      }
    }
  }
}
