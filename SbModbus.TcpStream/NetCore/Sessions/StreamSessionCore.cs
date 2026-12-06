using System.Net.Sockets;
using SbModbus.TcpStream.NetCore.Events;
using Microsoft.Extensions.Logging;

using SbModbus.Compatibility;

namespace SbModbus.TcpStream.NetCore;

/// <summary>
///   流式会话核心：一条已连接 socket 的接收循环、发送、空闲检测与断开清理。
///   接收直接把 socket 数据写入 <see cref="IReceiveSink.Writer" /> 的连续段，提交后只触发一次发布事件。
/// </summary>
internal sealed class StreamSessionCore : IAsyncDisposable
{
  private readonly IReceiveSink _sink;
  private readonly ILogger? _logger;
  private readonly ITimeSource _timeSource;
  private readonly int _bufferSize;
  private readonly int _writeTimeoutMs;
  private readonly int _idleTimeoutMs;
  private readonly string _target;
  private readonly SemaphoreSlim _sendLock = new(1, 1);
  private readonly Lock _gate = new();
  private readonly AsyncLocal<bool> _inCleanup = new();
  private readonly StreamConnection _connection;

  private Task? _cleanupTask;
  private int _connected;
  private int _receiveStarted;
  private int _disposed;

  internal StreamSessionCore(
    IReceiveSink sink,
    StreamConnection connection,
    ILogger? logger,
    ITimeSource timeSource,
    string target,
    int bufferSize,
    int writeTimeoutMs,
    int idleTimeoutMs)
  {
    _sink = sink;
    _connection = connection;
    _logger = logger;
    _timeSource = timeSource;
    _target = target;
    _bufferSize = Math.Max(1, bufferSize);
    _writeTimeoutMs = Math.Max(0, writeTimeoutMs);
    _idleTimeoutMs = Math.Max(0, idleTimeoutMs);
  }

  /// <summary>连接建立事件（读循环启动后触发）。</summary>
  internal event EventHandler? OnConnected;

  /// <summary>断开事件（清理完成后触发一次）。</summary>
  internal event EventHandler<DisconnectedEventArgs>? OnDisconnected;

  /// <summary>底层 socket。</summary>
  internal Socket Socket => _connection.Socket;

  /// <summary>是否已连接。</summary>
  internal bool IsConnected => Volatile.Read(ref _connected) != 0 && Volatile.Read(ref _disposed) == 0;

  /// <summary>最近一次收到数据的时间戳（单调毫秒）。</summary>
  internal long LastActivityMs => _connection.LastActivityMs;

  /// <summary>启动接收循环（幂等）。服务端在完成订阅装配后调用，客户端在连接成功后调用。</summary>
  internal void BeginReceive()
  {
    if (Interlocked.Exchange(ref _receiveStarted, 1) != 0)
    {
      return;
    }

    Volatile.Write(ref _connected, 1);
    _connection.Touch(_timeSource.GetTimestampMs());

    var ct = _connection.LoopToken;
    if (ct.IsCancellationRequested)
    {
      return;
    }

    Task loop = _idleTimeoutMs > 0
      ? Task.WhenAll(ReadLoopAsync(ct), IdleWatchdogAsync(ct))
      : ReadLoopAsync(ct);
    _connection.ReadLoop = loop;
    TaskObservation.Observe(loop, _logger, "Receive loop");

    EventHelper.Fire(OnConnected, this);
  }

  /// <summary>发送数据；写超时与网络异常会触发断开。</summary>
  internal async ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
  {
    if (data.IsEmpty)
    {
      return;
    }

    if (Volatile.Read(ref _disposed) != 0)
    {
      throw new ObjectDisposedException(nameof(StreamSessionCore));
    }

    if (!IsConnected)
    {
      throw new InvalidOperationException("Not connected");
    }

    try
    {
      await _sendLock.WaitAsync(ct).ConfigureAwait(false);
    }
    catch (ObjectDisposedException)
    {
      throw new ObjectDisposedException(nameof(StreamSessionCore));
    }

    try
    {
      if (!IsConnected)
      {
        throw new InvalidOperationException("Not connected");
      }

      var socket = _connection.Socket;
      CancellationTokenSource? timeoutCts = null;
      var effectiveCt = ct;
      if (_writeTimeoutMs > 0)
      {
        timeoutCts = ct.CanBeCanceled
          ? CancellationTokenSource.CreateLinkedTokenSource(ct)
          : new CancellationTokenSource();
        timeoutCts.CancelAfter(_writeTimeoutMs);
        effectiveCt = timeoutCts.Token;
      }

      try
      {
        while (!data.IsEmpty)
        {
          int sent;
          try
          {
            sent = await socket.SendAsync(data, SocketFlags.None, effectiveCt).ConfigureAwait(false);
          }
          catch (OperationCanceledException) when (!ct.IsCancellationRequested &&
                                                   timeoutCts is { IsCancellationRequested: true })
          {
            _logger.ZLogWarning($"Send timed out after {_writeTimeoutMs}ms");
            RequestDisconnect(DisconnectReason.Timeout, null);
            throw new TimeoutException($"Send to {_target} timed out after {_writeTimeoutMs}ms");
          }

          if (sent <= 0)
          {
            throw new SocketException((int)SocketError.ConnectionReset);
          }

          data = data[sent..];
        }
      }
      catch (Exception ex) when (ex is SocketException or IOException)
      {
        _logger.ZLogError($"Send failed: {ex.Message}");
        RequestDisconnect(MapDisconnectReason(ex), ex);
        throw;
      }
      finally
      {
        timeoutCts?.Dispose();
      }
    }
    finally
    {
      try
      {
        _sendLock.Release();
      }
      catch (ObjectDisposedException)
      {
        // 实例已释放：忽略。
      }
    }
  }

  /// <summary>发起断开（不等待）。</summary>
  internal void RequestDisconnect(DisconnectReason reason, Exception? ex) =>
    _ = RequestDisconnectAsync(reason, ex);

  /// <summary>发起断开并返回清理任务；并发调用共享同一任务。</summary>
  internal Task RequestDisconnectAsync(DisconnectReason reason, Exception? ex)
  {
    lock (_gate)
    {
      return _cleanupTask ??= CleanupAsync(reason, ex);
    }
  }

  /// <summary>断开并等待清理完成；在清理回调内调用时立即返回，避免自等待。</summary>
  internal async Task DisconnectAsync(DisconnectReason reason, Exception? ex)
  {
    var task = RequestDisconnectAsync(reason, ex);
    if (_inCleanup.Value)
    {
      return;
    }

    await task.ConfigureAwait(false);
  }

  /// <inheritdoc />
  public async ValueTask DisposeAsync()
  {
    if (Interlocked.Exchange(ref _disposed, 1) != 0)
    {
      return;
    }

    await DisconnectAsync(DisconnectReason.Normal, null).ConfigureAwait(false);
    _sendLock.Dispose();
  }

  private async Task ReadLoopAsync(CancellationToken ct)
  {
    while (!ct.IsCancellationRequested)
    {
      Memory<byte> memory;
      try
      {
        memory = _sink.Writer.GetMemory(_bufferSize);
      }
      catch (ObjectDisposedException)
      {
        break;
      }

      if (memory.IsEmpty)
      {
        // ring 已满且无连续段：让出后重试，避免空转。
        try
        {
          await _timeSource.DelayAsync(TimeSpan.FromMilliseconds(1), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
          break;
        }

        continue;
      }

      int received;
      try
      {
        received = await _connection.Socket.ReceiveAsync(memory, SocketFlags.None, ct).ConfigureAwait(false);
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
        if (ct.IsCancellationRequested)
        {
          break;
        }

        _logger.ZLogWarning($"Receive failed: {ex.Message}");
        RequestDisconnect(MapDisconnectReason(ex), ex);
        break;
      }

      if (received == 0)
      {
        RequestDisconnect(DisconnectReason.ServerDown, null);
        break;
      }

      _connection.Touch(_timeSource.GetTimestampMs());
      _sink.Writer.Advance(received);
      _sink.Publish(received);
    }
  }

  private async Task IdleWatchdogAsync(CancellationToken ct)
  {
    var interval = Math.Max(50, Math.Min(_idleTimeoutMs / 2, 30_000));
    try
    {
      while (!ct.IsCancellationRequested)
      {
        await _timeSource.DelayAsync(TimeSpan.FromMilliseconds(interval), ct).ConfigureAwait(false);

        var idleMs = _timeSource.GetTimestampMs() - _connection.LastActivityMs;
        if (idleMs >= _idleTimeoutMs)
        {
          _logger.ZLogWarning(
            $"Idle timeout: no inbound data for {idleMs}ms (threshold {_idleTimeoutMs}ms), disconnecting {_target}");
          RequestDisconnect(DisconnectReason.Timeout, null);
          return;
        }
      }
    }
    catch (OperationCanceledException)
    {
      // 正常停止。
    }
  }

  private async Task CleanupAsync(DisconnectReason reason, Exception? ex)
  {
    Interlocked.Exchange(ref _connected, 0);

    var previous = _inCleanup.Value;
    _inCleanup.Value = true;
    try
    {
      _logger.ZLogDebug($"Disconnecting {_target} ({reason})");

      _connection.CancelLoop();
      _connection.Close();

      var loop = _connection.ReadLoop;
      if (!ReferenceEquals(loop, Task.CompletedTask))
      {
        try
        {
          await loop.ConfigureAwait(false);
        }
        catch (Exception loopEx)
        {
          _logger.ZLogDebug($"Read loop exit: {loopEx.Message}");
        }
      }

      await _connection.DisposeAsync().ConfigureAwait(false);

      EventHelper.Fire(OnDisconnected, this, new DisconnectedEventArgs(reason, ex));
    }
    finally
    {
      _inCleanup.Value = previous;
    }
  }

  private static DisconnectReason MapDisconnectReason(Exception ex) => ex switch
  {
    SocketException se => se.SocketErrorCode switch
    {
      SocketError.ConnectionReset => DisconnectReason.ResetByPeer,
      SocketError.TimedOut => DisconnectReason.Timeout,
      SocketError.ConnectionRefused => DisconnectReason.ServerDown,
      SocketError.OperationAborted or SocketError.Interrupted or SocketError.Shutdown => DisconnectReason.Normal,
      SocketError.HostUnreachable or SocketError.NetworkUnreachable or SocketError.NetworkDown or
        SocketError.NetworkReset => DisconnectReason.NetworkError,
      _ => DisconnectReason.NetworkError
    },
    IOException => DisconnectReason.NetworkError,
    ObjectDisposedException => DisconnectReason.Normal,
    _ => DisconnectReason.Unknown
  };
}
