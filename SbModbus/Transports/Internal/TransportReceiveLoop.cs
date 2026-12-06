using Sb.Extensions.System.Buffers;
using SbModbus.Transports.Utils;

using SbModbus.Compatibility;

namespace SbModbus.Transports.Internal;

/// <summary>计数唤醒信号：每次 <see cref="Pulse" /> 累加一个信号，等待者逐个消费，Pulse 先于 Wait 也不会丢唤醒。</summary>
internal sealed class AsyncSignal
{
  private readonly SemaphoreSlim _signal = new(0);

  /// <summary>等待下一次唤醒；取消时抛 <see cref="OperationCanceledException" />。</summary>
  /// <param name="ct">取消令牌。</param>
  public Task WaitAsync(CancellationToken ct) => _signal.WaitAsync(ct);

  /// <summary>唤醒一个等待者；没有等待者时保留信号供下一次等待消费。</summary>
  public void Pulse()
  {
    try
    {
      _signal.Release();
    }
    catch (SemaphoreFullException)
    {
      // 计数已到上限（不会发生：等待者会持续消费）
    }
    catch (ObjectDisposedException)
    {
      // 调用方已关闭
    }
  }
}

/// <summary>
///   传输主动读取循环：用 <see cref="ITransport.OpenReader" /> 的 Peek/Advance 消费主接收环。
///   支持解析门控（<c>canRoute</c> 为 false 时不解析、不消费）与残帧等待（无进展时等新数据或注册变化，不空转）。
/// </summary>
internal sealed class TransportReceiveLoop : IDisposable
{
  // 单次 Peek 的默认窗口上限：留出较大帧长的余量（本环容量通常更小，Peek 会按可读字节数截断）
  private const int DefaultPeekBytes = 64 * 1024;

  private readonly CancellationTokenSource _lifetime = new();
  private readonly Func<bool> _canRoute;
  private readonly int _peekBytes;
  private readonly Func<ITransport, RingBufferMemory<byte>, int> _route;
  private readonly ITransport _transport;
  private readonly AsyncSignal _wakeup = new();

  private Task? _task;

  /// <summary>创建读取循环。</summary>
  /// <param name="transport">被读取的传输。</param>
  /// <param name="canRoute">当前是否具备解析条件（如已注册站号）；为 false 时只等待，不 Peek、不消费。</param>
  /// <param name="route">在 Peek 窗口上解析并返回消费字节数；返回 0 表示残帧。</param>
  /// <param name="peekBytes">单次 Peek 的窗口上限。</param>
  public TransportReceiveLoop(ITransport transport, Func<bool> canRoute,
    Func<ITransport, RingBufferMemory<byte>, int> route, int peekBytes = DefaultPeekBytes)
  {
    _transport = transport;
    _canRoute = canRoute;
    _route = route;
    _peekBytes = peekBytes;
  }

  /// <summary>启动循环（幂等；重复调用无效果）。</summary>
  public void Start()
  {
    if (_task is not null)
    {
      return;
    }

    _transport.OnDataReceived += OnTransportDataReceived;
    _task = Task.Run(() => RunAsync(_lifetime.Token));
  }

  /// <summary>唤醒循环（数据到达时由事件调用；注册条件变化时由服务器调用）。</summary>
  public void Wake() => _wakeup.Pulse();

  /// <summary>请求停止并等待循环退出（有界由调用方的取消令牌终止）。</summary>
  public async ValueTask StopAsync()
  {
    _lifetime.Cancel();

    if (_task is { } task)
    {
      try
      {
        await task.ConfigureAwait(false);
      }
      catch (OperationCanceledException)
      {
        // 正常停止
      }
      catch (Exception ex)
      {
        // 循环内已按 Error 记录过同一异常，这里只做降级留痕，避免重复告警。
        SbLogger.Instance.Logger?.ZLogDebug(ex, $"Transport receive loop exited with error");
      }
    }

    _transport.OnDataReceived -= OnTransportDataReceived;
  }

  /// <inheritdoc />
  public void Dispose() => _lifetime.Cancel();

  private void OnTransportDataReceived(ITransport sender, DataReceivedEventArgs e) => _wakeup.Pulse();

  private async Task RunAsync(CancellationToken ct)
  {
    TransportReader? reader;
    try
    {
      reader = _transport.OpenReader();
    }
    catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
    {
      // 已有主动读者或传输已释放：无法接管接收，记录后退出
      SbLogger.Instance.Logger?.ZLogWarning(ex, $"Transport receive loop could not open reader [{_transport.GetTransportInfo()}]");
      return;
    }

    using (reader)
    {
      try
      {
        while (!ct.IsCancellationRequested)
        {
          if (!_canRoute())
          {
            // 未注册站号：不 Peek、不消费，等注册条件变化后再从当前 Head 续接
            await _wakeup.WaitAsync(ct).ConfigureAwait(false);
            continue;
          }

          RingBufferMemory<byte> window;
          try
          {
            window = await reader.PeekAsync(_peekBytes, ct).ConfigureAwait(false);
          }
          catch (OperationCanceledException)
          {
            break;
          }
          catch (ObjectDisposedException)
          {
            break;
          }

          if (window.IsEmpty)
          {
            continue;
          }

          var consumed = _route(_transport, window);
          if (consumed > 0)
          {
            reader.Advance(consumed);
            continue;
          }

          // 残帧且窗口已覆盖全部可读数据：等新数据或注册变化，避免无进展空转
          if (reader.BufferedBytes > window.Length)
          {
            continue;
          }

          await _wakeup.WaitAsync(ct).ConfigureAwait(false);
        }
      }
      catch (OperationCanceledException)
      {
        // 正常停止
      }
      catch (ObjectDisposedException)
      {
        // 传输已释放
      }
      catch (Exception ex)
      {
        SbLogger.Instance.Logger?.ZLogError(ex, $"Transport receive loop failed [{_transport.GetTransportInfo()}]");
      }
    }
  }
}
