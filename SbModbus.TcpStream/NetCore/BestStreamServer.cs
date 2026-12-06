using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using SbModbus.TcpStream.NetCore.Events;
using CommunityToolkit.Diagnostics;
using Microsoft.Extensions.Logging;

using SbModbus.Compatibility;

namespace SbModbus.TcpStream.NetCore;

/// <summary>流式服务端基类：监听、准入、会话登记与断开清理；子类负责绑定 socket。</summary>
internal abstract class BestStreamServer : IAsyncDisposable, IDisposable
{
  private readonly EndpointLifecycle _lifecycle;
  private readonly ILogger? _logger;
  private readonly int _maxSessions;
  private readonly int _maxSessionsPerRemote;
  private readonly ConcurrentDictionary<IPAddress, int> _remoteCounts = new();
  private readonly ConcurrentDictionary<Guid, TcpSession> _sessions = new();
  private readonly Lock _sessionsLock = new();
  private readonly string _source;
  private TcpSession[] _sessionsSnapshot = [];
  private int _sessionCount;
  private long _sessionsRejected;

  /// <summary>初始化基类（Options 构造期校验并按值使用）。</summary>
  protected BestStreamServer(TcpServerOptions options, string source)
  {
    Guard.IsNotNull(options);
    options.Validate();
    Options = options;
    _source = source;
    _logger = options.Logger ?? SbLogger.Instance.Logger;
    _maxSessions = options.MaxSessions;
    _maxSessionsPerRemote = options.MaxSessionsPerRemote;
    _lifecycle = new EndpointLifecycle(() => _logger, source);
  }

  /// <summary>当前配置。</summary>
  protected TcpServerOptions Options { get; }

  /// <summary>日志来源标识。</summary>
  protected string Source => _source;

  /// <summary>日志实例。</summary>
  protected ILogger? Logger => _logger;

  /// <summary>新客户端连接事件（处理器内完成传输包装与接收目标绑定）。</summary>
  internal event EventHandler<TcpSession>? OnClientConnected;

  /// <summary>客户端断开事件。</summary>
  internal event EventHandler<TcpSession>? OnClientDisconnected;

  /// <summary>是否正在监听。</summary>
  internal bool IsRunning => _lifecycle.IsRunning;

  /// <summary>监听终结点。</summary>
  internal IPEndPoint? ListenEndPoint => _lifecycle.Socket?.LocalEndPoint as IPEndPoint;

  /// <summary>当前活跃会话数。</summary>
  internal int SessionCount => Volatile.Read(ref _sessionCount);

  /// <summary>当前活跃会话快照。</summary>
  internal IReadOnlyCollection<TcpSession> Sessions => Volatile.Read(ref _sessionsSnapshot);

  /// <summary>因会话上限被拒绝的连接数。</summary>
  internal long SessionsRejected => Interlocked.Read(ref _sessionsRejected);

  /// <summary>启动监听；绑定失败抛异常。</summary>
  internal Task StartAsync(CancellationToken lifetimeToken = default)
  {
    BeforeStart();
    return _lifecycle.StartAsync(
      lifetimeToken,
      CreateAndBindListenSocket,
      AcceptLoopAsync,
      StopSessionsAsync,
      LogStartMessage);
  }

  /// <summary>停止监听并释放全部会话（幂等）。</summary>
  internal Task StopAsync() => _lifecycle.StopAsync();

  /// <inheritdoc />
  public async ValueTask DisposeAsync()
  {
    await _lifecycle.DisposeAsync().ConfigureAwait(false);
    GC.SuppressFinalize(this);
  }

  /// <inheritdoc />
  public void Dispose()
  {
    DisposeAsync().AsTask().GetAwaiter().GetResult();
    GC.SuppressFinalize(this);
  }

  /// <summary>创建并绑定监听 socket（失败自行回滚）。</summary>
  protected abstract Socket CreateAndBindListenSocket();

  /// <summary>启动前钩子（UDS 清理残留文件）。</summary>
  protected virtual void BeforeStart()
  {
  }

  /// <summary>停止后钩子（UDS 删除 socket 文件）。</summary>
  protected virtual void AfterStop()
  {
  }

  /// <summary>启动日志。</summary>
  protected virtual void LogStartMessage() =>
    _logger.ZLogInformation($"Server started on {ListenEndPoint}");

  private async Task AcceptLoopAsync(Socket listenSocket, CancellationToken ct)
  {
    var consecutiveErrors = 0;

    while (!ct.IsCancellationRequested)
    {
      Socket clientSocket;
      try
      {
        clientSocket = await listenSocket.AcceptAsync(ct).ConfigureAwait(false);
        consecutiveErrors = 0;
      }
      catch (OperationCanceledException)
      {
        break;
      }
      catch (ObjectDisposedException)
      {
        break;
      }
      catch (Exception ex)
      {
        if (!_lifecycle.IsRunning)
        {
          break;
        }

        consecutiveErrors++;
        _logger.ZLogError($"Accept error ({consecutiveErrors}): {ex.Message}");
        try
        {
          await Task.Delay(Math.Min(1000, 10 * consecutiveErrors), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
          break;
        }

        continue;
      }

      if (!TryAdmit(clientSocket.RemoteEndPoint as IPEndPoint))
      {
        Interlocked.Increment(ref _sessionsRejected);
        _logger.ZLogDebug($"Session rejected (max {_maxSessions} total / {_maxSessionsPerRemote} per remote)");
        clientSocket.Dispose();
        continue;
      }

      TcpSession? session = null;
      try
      {
        session = new TcpSession(clientSocket, Options);
        session.OnDisconnected += HandleSessionDisconnected;
        AddSession(session);

        // 顺序契约：先让订阅方完成传输包装与接收目标绑定，再开始接收。
        EventHelper.Fire(OnClientConnected, this, session);
        session.BeginReceive();
        _logger.ZLogDebug($"Client connected: {session.RemoteEndPoint?.ToString() ?? "(uds)"}");
      }
      catch (Exception ex)
      {
        _logger.ZLogError($"Session assembly failed: {ex.Message}");
        if (session is not null)
        {
          session.OnDisconnected -= HandleSessionDisconnected;
          RemoveSession(session);
          await session.DisposeAsync().ConfigureAwait(false);
        }
        else
        {
          try
          {
            clientSocket.Dispose();
          }
          catch (Exception disposeEx)
          {
            _logger.ZLogDebug($"Accept socket cleanup error: {disposeEx.Message}");
          }
        }
      }
    }
  }

  private bool TryAdmit(IPEndPoint? remote)
  {
    if (_maxSessions > 0 && Volatile.Read(ref _sessionCount) >= _maxSessions)
    {
      return false;
    }

    if (_maxSessionsPerRemote > 0
        && remote is not null
        && _remoteCounts.TryGetValue(remote.Address, out var count)
        && count >= _maxSessionsPerRemote)
    {
      return false;
    }

    return true;
  }

  private void AddSession(TcpSession session)
  {
    lock (_sessionsLock)
    {
      if (_sessions.TryAdd(session.SessionId, session))
      {
        Interlocked.Increment(ref _sessionCount);
        if (session.RemoteEndPoint is { } remote)
        {
          _remoteCounts.AddOrUpdate(remote.Address, 1, static (_, c) => c + 1);
        }
      }

      Volatile.Write(ref _sessionsSnapshot, _sessions.Values.ToArray());
    }
  }

  private void RemoveSession(TcpSession session)
  {
    lock (_sessionsLock)
    {
      if (_sessions.TryRemove(session.SessionId, out _))
      {
        Interlocked.Decrement(ref _sessionCount);
        if (session.RemoteEndPoint is { } remote)
        {
          _remoteCounts.AddOrUpdate(remote.Address, 0, static (_, c) => Math.Max(0, c - 1));
        }
      }

      Volatile.Write(ref _sessionsSnapshot, _sessions.Values.ToArray());
    }
  }

  private void HandleSessionDisconnected(object? sender, DisconnectedEventArgs e)
  {
    if (sender is not TcpSession session)
    {
      return;
    }

    session.OnDisconnected -= HandleSessionDisconnected;
    RemoveSession(session);
    EventHelper.Fire(OnClientDisconnected, this, session);
  }

  private async ValueTask StopSessionsAsync()
  {
    foreach (var session in _sessions.Values.ToArray())
    {
      try
      {
        await session.DisposeAsync().ConfigureAwait(false);
      }
      catch (Exception ex)
      {
        _logger.ZLogDebug($"Session dispose failed: {ex.Message}");
      }
    }

    lock (_sessionsLock)
    {
      _sessions.Clear();
      _remoteCounts.Clear();
      Interlocked.Exchange(ref _sessionCount, 0);
      Volatile.Write(ref _sessionsSnapshot, []);
    }

    AfterStop();
    _logger.ZLogInformation($"Server stopped");
  }
}
