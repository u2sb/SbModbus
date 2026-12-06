using System.Net;
using System.Net.Sockets;
using CommunityToolkit.Diagnostics;
using Microsoft.Extensions.Logging;

using SbModbus.Compatibility;

namespace SbModbus.TcpStream.NetCore;

/// <summary>UDP 客户端：接收所有来源的数据报并写入传输 ring，默认目标用于发送。</summary>
internal sealed class BestUdpClient : IAsyncDisposable, IDisposable
{
  private const int MaxConsecutiveReceiveErrors = 10;

  private readonly EndpointLifecycle _lifecycle;
  private readonly ILogger? _logger;
  private readonly UdpClientOptions _options;
  private readonly IReceiveSink _sink;
  private readonly ITimeSource _timeSource;

  private long _emptyDatagrams;
  private long _truncatedDatagrams;

  internal BestUdpClient(IPEndPoint remoteEndPoint, UdpClientOptions options, IReceiveSink sink)
  {
    Guard.IsNotNull(remoteEndPoint);
    Guard.IsNotNull(options);
    Guard.IsNotNull(sink);

    RemoteEndPoint = remoteEndPoint;
    _options = options;
    _sink = sink;
    _logger = options.Logger ?? SbLogger.Instance.Logger;
    _timeSource = options.TimeSource ?? SystemTimeSource.Instance;
    _lifecycle = new EndpointLifecycle(() => _logger, $"BestUdpClient[{remoteEndPoint}]");
  }

  /// <summary>默认目标终结点。</summary>
  internal IPEndPoint RemoteEndPoint { get; }

  /// <summary>是否正在接收。</summary>
  internal bool IsRunning => _lifecycle.IsRunning;

  /// <summary>本地终结点。</summary>
  internal IPEndPoint? LocalEndPoint => _lifecycle.Socket?.LocalEndPoint as IPEndPoint;

  /// <summary>收到但未投递的 0 长度数据报数。</summary>
  internal long EmptyDatagrams => Interlocked.Read(ref _emptyDatagrams);

  /// <summary>因接收段不足而截断的数据报数。</summary>
  internal long TruncatedDatagrams => Interlocked.Read(ref _truncatedDatagrams);

  /// <summary>启动接收；绑定失败抛异常。</summary>
  internal Task StartAsync(CancellationToken lifetimeToken = default) =>
    _lifecycle.StartAsync(
      lifetimeToken,
      Bind,
      ReceiveLoopAsync,
      null,
      () => _logger.ZLogInformation($"Client started on {LocalEndPoint}, target {RemoteEndPoint}"));

  /// <summary>停止接收（幂等）。</summary>
  internal Task StopAsync() => _lifecycle.StopAsync();

  /// <summary>发送数据到默认目标。</summary>
  internal async ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
  {
    if (data.IsEmpty)
    {
      return;
    }

    var socket = _lifecycle.Socket ?? throw new InvalidOperationException("Not started");
    await SendToCoreAsync(socket, data, RemoteEndPoint, ct, RemoteEndPoint.ToString()).ConfigureAwait(false);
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
    var family = RemoteEndPoint.AddressFamily;
    var local = new IPEndPoint(
      family == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any,
      0);

    var socket = SocketBinder.BindUdpClient(family, local);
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

  private async Task ReceiveLoopAsync(Socket socket, CancellationToken ct)
  {
    var remoteEp = new IPEndPoint(IPAddress.Any, 0) as EndPoint;
    var consecutiveErrors = 0;

    while (!ct.IsCancellationRequested)
    {
      var memory = _sink.Writer.GetMemory(_options.BufferSize);
      if (memory.IsEmpty)
      {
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

      try
      {
        var result = await socket.ReceiveFromAsync(memory, SocketFlags.None, remoteEp, ct)
          .ConfigureAwait(false);

        consecutiveErrors = 0;
        if (result.ReceivedBytes <= 0)
        {
          // 0 长度是合法 UDP（探测/保活）：收到但不投递。
          Interlocked.Increment(ref _emptyDatagrams);
          continue;
        }

        if (result.ReceivedBytes >= memory.Length)
        {
          // 接收段被写满：报文可能被截断（ring 连续段不足或报文大于缓冲）。
          Interlocked.Increment(ref _truncatedDatagrams);
        }

        _sink.Writer.Advance(result.ReceivedBytes);
        _sink.Publish(result.ReceivedBytes, true, (IPEndPoint)result.RemoteEndPoint);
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
        // 报文大于接收段：不是端点故障，不累计连续错误。
        Interlocked.Increment(ref _truncatedDatagrams);
        _logger.ZLogTrace($"Datagram larger than receive segment, discarded");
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
          _logger.ZLogError($"Receive loop failed consecutively; stopping UDP client");
          TaskObservation.Observe(StopAsync(), _logger, "UDP client stop");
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

  private async ValueTask SendToCoreAsync(
    Socket socket,
    ReadOnlyMemory<byte> data,
    IPEndPoint remote,
    CancellationToken ct,
    string target)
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
      _logger.ZLogWarning($"Send timed out after {_options.WriteTimeoutMs}ms to {target}");
      throw new TimeoutException($"UDP send to {target} timed out after {_options.WriteTimeoutMs}ms");
    }
    catch (SocketException ex)
    {
      _logger.ZLogWarning($"Send failed to {target}: {ex.Message}");
      throw;
    }
    finally
    {
      timeoutCts?.Dispose();
    }
  }
}
