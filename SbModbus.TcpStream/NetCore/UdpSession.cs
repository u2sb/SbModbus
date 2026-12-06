using System.Net;
using CommunityToolkit.Diagnostics;
using Microsoft.Extensions.Logging;

using SbModbus.Compatibility;

namespace SbModbus.TcpStream.NetCore;

/// <summary>UDP 服务端会话：一个远端端点对应的接收目标与发送通道。</summary>
internal sealed class UdpSession : IDisposable
{
  private readonly ILogger? _logger;
  private readonly Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask>? _sendCallback;
  private readonly ITimeSource _timeSource;
  private readonly int _writeTimeoutMs;

  private IReceiveSink? _sink;
  private int _disposed;

  internal UdpSession(
    IPEndPoint remoteEndPoint,
    ITimeSource timeSource,
    int writeTimeoutMs = 0,
    Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask>? sendCallback = null,
    ILogger? logger = null)
  {
    RemoteEndPoint = remoteEndPoint;
    _timeSource = timeSource;
    _writeTimeoutMs = Math.Max(0, writeTimeoutMs);
    _sendCallback = sendCallback;
    _logger = logger ?? SbLogger.Instance.Logger;
    LastActiveMs = timeSource.GetTimestampMs();
  }

  /// <summary>会话标识。</summary>
  internal Guid SessionId { get; } = Guid.NewGuid();

  /// <summary>远端终结点。</summary>
  internal IPEndPoint RemoteEndPoint { get; }

  /// <summary>最近活跃时间的单调时间戳（毫秒）。</summary>
  internal long LastActiveMs { get; private set; }

  /// <summary>是否仍在接收。</summary>
  internal bool IsActive => Volatile.Read(ref _disposed) == 0;

  /// <summary>绑定接收目标（由传输包装在 OnSessionCreated 内调用）。</summary>
  internal void AttachSink(IReceiveSink sink)
  {
    Guard.IsNotNull(sink);
    if (Volatile.Read(ref _disposed) == 0)
    {
      Volatile.Write(ref _sink, sink);
    }
  }

  /// <summary>解除接收目标（传输断开后不再写入其 ring）。</summary>
  internal void DetachSink(IReceiveSink sink) =>
    Interlocked.CompareExchange(ref _sink, null, sink);

  /// <summary>
  ///   交付一个数据报：写入接收 ring 并触发一次带远端地址的发布事件。
  ///   未绑定接收目标或已结束时返回 <see langword="false" />。
  /// </summary>
  internal bool Deliver(ReadOnlySpan<byte> data)
  {
    if (Volatile.Read(ref _disposed) != 0 || data.IsEmpty)
    {
      return false;
    }

    var sink = Volatile.Read(ref _sink);
    if (sink is null)
    {
      return false;
    }

    LastActiveMs = _timeSource.GetTimestampMs();
    sink.Writer.Write(data);
    sink.Publish(data.Length, true, RemoteEndPoint);
    return true;
  }

  /// <summary>向该会话的远端发送数据。</summary>
  internal async ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
  {
    if (data.IsEmpty)
    {
      return;
    }

    if (Volatile.Read(ref _disposed) != 0)
    {
      throw new InvalidOperationException("UDP session is disconnected");
    }

    if (_sendCallback is null)
    {
      throw new InvalidOperationException(
        "Send is not available; this session was not created by a UDP server.");
    }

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
      await _sendCallback(data, effectiveCt).ConfigureAwait(false);
    }
    catch (OperationCanceledException) when (!ct.IsCancellationRequested &&
                                             timeoutCts is { IsCancellationRequested: true })
    {
      throw new TimeoutException(
        $"UDP send to {RemoteEndPoint} timed out after {_writeTimeoutMs}ms");
    }
    finally
    {
      timeoutCts?.Dispose();
    }
  }

  /// <summary>结束会话（服务端移除或应用层释放）；幂等。</summary>
  internal void Shutdown()
  {
    if (Interlocked.Exchange(ref _disposed, 1) != 0)
    {
      return;
    }

    Volatile.Write(ref _sink, null);
  }

  /// <inheritdoc />
  public void Dispose()
  {
    Shutdown();
    GC.SuppressFinalize(this);
  }
}
