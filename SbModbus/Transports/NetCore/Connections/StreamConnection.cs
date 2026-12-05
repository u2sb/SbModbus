using System.Net.Sockets;
using Microsoft.Extensions.Logging;

using SbModbus.Compatibility;

namespace SbModbus.Transports.NetCore;

/// <summary>一次物理流式连接：socket、读循环取消源与最近活跃时间。</summary>
internal sealed class StreamConnection : IAsyncDisposable
{
  private readonly CancellationTokenSource _loopCts = new();
  private readonly ILogger? _logger;
  private int _disposed;
  private long _lastActivityMs;

  internal StreamConnection(Socket socket, long nowMs, ILogger? logger = null)
  {
    Socket = socket;
    _lastActivityMs = nowMs;
    _logger = logger;
  }

  /// <summary>底层 socket（流式收发均直接使用）。</summary>
  internal Socket Socket { get; }

  /// <summary>读循环取消令牌。</summary>
  internal CancellationToken LoopToken => _loopCts.Token;

  /// <summary>读循环任务（由启动方赋值）。</summary>
  internal Task ReadLoop { get; set; } = Task.CompletedTask;

  /// <summary>最近一次收到数据的时间戳（单调毫秒）。</summary>
  internal long LastActivityMs => Volatile.Read(ref _lastActivityMs);

  /// <summary>记录活跃时间（每个接收块调用一次）。</summary>
  internal void Touch(long nowMs) => Volatile.Write(ref _lastActivityMs, nowMs);

  /// <summary>取消读循环，让阻塞中的接收尽快返回。</summary>
  internal void CancelLoop()
  {
    try
    {
      _loopCts.Cancel();
    }
    catch (ObjectDisposedException)
    {
      _logger?.ZLogDebug($"CancelLoop: loop token source already disposed");
    }
  }

  /// <summary>关闭 socket，让阻塞中的收发立刻失败。</summary>
  internal void Close()
  {
    try
    {
      Socket.Close();
    }
    catch (Exception ex)
    {
      _logger?.ZLogDebug($"CloseSocket failed: {ex.Message}");
    }
  }

  /// <inheritdoc />
  public ValueTask DisposeAsync()
  {
    if (Interlocked.Exchange(ref _disposed, 1) != 0)
    {
      return default;
    }

    try
    {
      Socket.Dispose();
    }
    catch (Exception ex)
    {
      _logger?.ZLogDebug($"Dispose: socket dispose failed: {ex.Message}");
    }

    _loopCts.Dispose();
    return default;
  }
}
