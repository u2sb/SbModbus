using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using CommunityToolkit.Diagnostics;
using Microsoft.Extensions.Logging;

using SbModbus.Compatibility;

namespace SbModbus.TcpStream.NetCore;

/// <summary>UDP 服务端：按远端端点维护会话，每个数据报写入对应会话的接收 ring。</summary>
internal sealed class BestUdpServer : IAsyncDisposable, IDisposable
{
  private const int MaxConsecutiveReceiveErrors = 10;

  private readonly IPEndPoint _bindEndPoint;
  private readonly EndpointLifecycle _lifecycle;
  private readonly ILogger? _logger;
  private readonly int _maxSessions;
  private readonly int _maxSessionsPerRemote;
  private readonly UdpServerOptions _options;
  private readonly ConcurrentDictionary<IPAddress, int> _remoteCounts = new();
  private readonly ConcurrentDictionary<(IPAddress Address, int Port), UdpSession> _sessions = new();
  private readonly Lock _sessionsLock = new();
  private readonly ITimeSource _timeSource;
  private int _sessionCount;
  private int _idleTimeoutMs = -1;
  private long _emptyDatagrams;
  private long _rejectedDatagrams;
  private long _sessionsRejected;
  private long _truncatedDatagrams;

  internal BestUdpServer(IPEndPoint bindEndPoint, UdpServerOptions options)
  {
    Guard.IsNotNull(bindEndPoint);
    Guard.IsNotNull(options);
    _bindEndPoint = bindEndPoint;
    _options = options;
    _logger = options.Logger ?? SbLogger.Instance.Logger;
    _timeSource = options.TimeSource ?? SystemTimeSource.Instance;
    _maxSessions = options.MaxSessions;
    _maxSessionsPerRemote = options.MaxSessionsPerRemote;
    _lifecycle = new EndpointLifecycle(() => _logger, $"BestUdpServer[{bindEndPoint}]");
  }

  /// <summary>新会话创建事件（首次收到数据时，处理器内绑定接收目标）。</summary>
  internal event EventHandler<UdpSession>? OnSessionCreated;

  /// <summary>会话移除事件（空闲淘汰或服务端停止）。</summary>
  internal event EventHandler<UdpSession>? OnSessionRemoved;

  /// <summary>是否正在监听。</summary>
  internal bool IsRunning => _lifecycle.IsRunning;

  /// <summary>本地终结点。</summary>
  internal IPEndPoint? LocalEndPoint => _lifecycle.Socket?.LocalEndPoint as IPEndPoint;

  /// <summary>当前活跃会话数。</summary>
  internal int SessionCount => Volatile.Read(ref _sessionCount);

  /// <summary>因会话上限被拒绝的会话创建次数。</summary>
  internal long SessionsRejected => Interlocked.Read(ref _sessionsRejected);

  /// <summary>无法建立会话而丢弃的数据报数。</summary>
  internal long RejectedDatagrams => Interlocked.Read(ref _rejectedDatagrams);

  /// <summary>因接收缓冲不足而截断的数据报数。</summary>
  internal long TruncatedDatagrams => Interlocked.Read(ref _truncatedDatagrams);

  /// <summary>收到但未投递的 0 长度数据报数。</summary>
  internal long EmptyDatagrams => Interlocked.Read(ref _emptyDatagrams);

  /// <summary>启动监听；绑定失败抛异常。</summary>
  internal Task StartAsync(CancellationToken lifetimeToken = default) =>
    _lifecycle.StartAsync(
      lifetimeToken,
      Bind,
      RunLoopsAsync,
      StopCleanupAsync,
      () => _logger.ZLogInformation($"Server started on {LocalEndPoint}"));

  /// <summary>停止监听并移除所有会话（幂等）。</summary>
  internal Task StopAsync() => _lifecycle.StopAsync();

  /// <summary>向指定会话发送数据。</summary>
  internal async ValueTask SendAsync(UdpSession session, ReadOnlyMemory<byte> data,
    CancellationToken ct = default)
  {
    Guard.IsNotNull(session);
    if (data.IsEmpty)
    {
      return;
    }

    var socket = _lifecycle.Socket ?? throw new InvalidOperationException("Not started");
    await SendToCoreAsync(socket, session.RemoteEndPoint, data, ct).ConfigureAwait(false);
  }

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

  private Socket Bind()
  {
    var socket = SocketBinder.BindUdp(_bindEndPoint);
    try
    {
      SocketBinder.ConfigureUdp(socket, _options.ReceiveBufferSize, _logger);
      return socket;
    }
    catch
    {
      socket.Dispose();
      throw;
    }
  }

  private async Task RunLoopsAsync(Socket socket, CancellationToken ct)
  {
    // 空闲阈值启动时快照，运行期修改不生效。
    Interlocked.Exchange(ref _idleTimeoutMs, Math.Max(0, _options.SessionIdleTimeoutMs));

    var receive = ReceiveLoopAsync(socket, ct);
    if (Volatile.Read(ref _idleTimeoutMs) <= 0)
    {
      await receive.ConfigureAwait(false);
      return;
    }

    await Task.WhenAll(receive, IdleSweepLoopAsync(ct)).ConfigureAwait(false);
  }

  private async Task ReceiveLoopAsync(Socket socket, CancellationToken ct)
  {
    // 服务端需先拿到源端点才能选择会话 ring，因此先收进复用缓冲，再拷入会话 ring。
    var buffer = new byte[_options.BufferSize];
    var remoteEp = new IPEndPoint(IPAddress.Any, 0) as EndPoint;
    var consecutiveErrors = 0;

    while (!ct.IsCancellationRequested)
    {
      try
      {
        var result = await socket.ReceiveFromAsync(buffer.AsMemory(), SocketFlags.None, remoteEp, ct)
          .ConfigureAwait(false);

        consecutiveErrors = 0;
        if (result.ReceivedBytes <= 0)
        {
          Interlocked.Increment(ref _emptyDatagrams);
          continue;
        }

        if (result.ReceivedBytes >= buffer.Length)
        {
          Interlocked.Increment(ref _truncatedDatagrams);
        }

        var remote = (IPEndPoint)result.RemoteEndPoint;
        var session = GetOrCreateSession(remote);
        if (session is null)
        {
          Interlocked.Increment(ref _rejectedDatagrams);
          continue;
        }

        if (!session.Deliver(buffer.AsSpan(0, result.ReceivedBytes)))
        {
          // 无接收目标（未包装为传输）：丢弃并计数。
          Interlocked.Increment(ref _rejectedDatagrams);
        }
      }
      catch (OperationCanceledException)
      {
        break;
      }
      catch (ObjectDisposedException)
      {
        break;
      }
      catch (SocketException ex) when (ex.SocketErrorCode == SocketError.MessageSize)
      {
        Interlocked.Increment(ref _truncatedDatagrams);
        _logger.ZLogTrace($"Datagram larger than receive buffer, discarded");
      }
      catch (Exception ex)
      {
        if (!_lifecycle.IsRunning)
        {
          break;
        }

        consecutiveErrors++;
        _logger.ZLogError($"Receive error ({consecutiveErrors}/{MaxConsecutiveReceiveErrors}): {ex.Message}");

        if (consecutiveErrors >= MaxConsecutiveReceiveErrors)
        {
          _logger.ZLogError($"Receive loop failed consecutively; stopping UDP server");
          TaskObservation.Observe(StopAsync(), _logger, "UDP server stop");
          break;
        }

        try
        {
          await _timeSource.DelayAsync(
            TimeSpan.FromMilliseconds(Math.Min(1000, 10 * consecutiveErrors)), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
          break;
        }
      }
    }
  }

  private async Task IdleSweepLoopAsync(CancellationToken ct)
  {
    var interval = TimeSpan.FromMilliseconds(Math.Min(Volatile.Read(ref _idleTimeoutMs) / 2, 30_000));
    try
    {
      while (!ct.IsCancellationRequested)
      {
        await _timeSource.DelayAsync(interval, ct).ConfigureAwait(false);
        EvictIdleSessions();
      }
    }
    catch (OperationCanceledException)
    {
      // 正常停止。
    }
  }

  private void EvictIdleSessions()
  {
    var now = _timeSource.GetTimestampMs();
    var timeout = Volatile.Read(ref _idleTimeoutMs);

    foreach (var kv in _sessions)
    {
      if (now - kv.Value.LastActiveMs <= timeout)
      {
        continue;
      }

      UdpSession? removed = null;
      lock (_sessionsLock)
      {
        // 锁内复查：判定与移除之间可能刚收到新数据报。
        if (_sessions.TryGetValue(kv.Key, out var current)
            && now - current.LastActiveMs > timeout
            && _sessions.TryRemove(kv.Key, out var removedSession))
        {
          removed = removedSession;
          Interlocked.Decrement(ref _sessionCount);
          _remoteCounts.AddOrUpdate(kv.Key.Address, 0, static (_, c) => Math.Max(0, c - 1));
        }
      }

      if (removed is not null)
      {
        removed.Shutdown();
        _logger.ZLogDebug($"Session evicted after idle {timeout}ms: {removed.RemoteEndPoint}");
        EventHelper.Fire(OnSessionRemoved, this, removed);
      }
    }
  }

  private UdpSession? GetOrCreateSession(IPEndPoint remote)
  {
    var key = (remote.Address, remote.Port);
    if (_sessions.TryGetValue(key, out var existing))
    {
      return existing;
    }

    UdpSession? candidate = null;
    UdpSession actual;
    var won = false;
    lock (_sessionsLock)
    {
      if (_sessions.TryGetValue(key, out var raced))
      {
        actual = raced;
      }
      else if (!AdmitLocked(remote.Address))
      {
        return null;
      }
      else
      {
        candidate = new UdpSession(remote, _timeSource, _options.WriteTimeoutMs,
          (data, token) => SendToAsync(remote, data, token), _logger);
        actual = candidate;
        _sessions[key] = candidate;
        won = true;
        Interlocked.Increment(ref _sessionCount);
        _remoteCounts.AddOrUpdate(remote.Address, 1, static (_, c) => c + 1);
      }
    }

    if (!won)
    {
      return actual;
    }

    _logger.ZLogDebug($"Session created: {remote}");
    EventHelper.Fire(OnSessionCreated, this, actual);
    return actual;
  }

  private async ValueTask SendToAsync(IPEndPoint remote, ReadOnlyMemory<byte> data, CancellationToken ct)
  {
    var socket = _lifecycle.Socket ?? throw new InvalidOperationException("Not started");
    await SendToCoreAsync(socket, remote, data, ct).ConfigureAwait(false);
  }

  private async Task SendToCoreAsync(
    Socket socket,
    IPEndPoint remote,
    ReadOnlyMemory<byte> data,
    CancellationToken ct)
  {
    CancellationTokenSource? timeoutCts = null;
    var effectiveCt = ct;
    if (_options.WriteTimeoutMs > 0)
    {
      timeoutCts = ct.CanBeCanceled
        ? CancellationTokenSource.CreateLinkedTokenSource(ct)
        : new CancellationTokenSource();
      timeoutCts.CancelAfter(_options.WriteTimeoutMs);
      effectiveCt = timeoutCts.Token;
    }

    try
    {
      await socket.SendToAsync(data, SocketFlags.None, remote, effectiveCt).ConfigureAwait(false);
    }
    catch (OperationCanceledException) when (!ct.IsCancellationRequested &&
                                             timeoutCts is { IsCancellationRequested: true })
    {
      _logger.ZLogWarning($"Send to {remote} timed out after {_options.WriteTimeoutMs}ms");
      throw new TimeoutException($"UDP send to {remote} timed out after {_options.WriteTimeoutMs}ms");
    }
    catch (SocketException ex)
    {
      _logger.ZLogWarning($"Send to {remote} failed: {ex.Message}");
      throw;
    }
    finally
    {
      timeoutCts?.Dispose();
    }
  }

  private bool AdmitLocked(IPAddress remote)
  {
    if (_maxSessions > 0 && Volatile.Read(ref _sessionCount) >= _maxSessions)
    {
      Interlocked.Increment(ref _sessionsRejected);
      return false;
    }

    if (_maxSessionsPerRemote > 0
        && _remoteCounts.TryGetValue(remote, out var count)
        && count >= _maxSessionsPerRemote)
    {
      Interlocked.Increment(ref _sessionsRejected);
      return false;
    }

    return true;
  }

  private ValueTask StopCleanupAsync()
  {
    UdpSession[] sessions;
    lock (_sessionsLock)
    {
      sessions = [.. _sessions.Values];
      _sessions.Clear();
      _remoteCounts.Clear();
      Interlocked.Exchange(ref _sessionCount, 0);
    }

    foreach (var session in sessions)
    {
      session.Shutdown();
      EventHelper.Fire(OnSessionRemoved, this, session);
    }

    _logger.ZLogInformation($"Server stopped");
    return default;
  }
}
