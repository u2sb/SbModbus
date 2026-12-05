using System.Net.Sockets;
using Microsoft.Extensions.Logging;

using SbModbus.Compatibility;

namespace SbModbus.Transports.NetCore;

/// <summary>端点启停生命周期（TCP/UDP 客户端与服务端共用）。</summary>
/// <remarks>
/// <list type="bullet">
/// <item>启动顺序：绑定、发布 socket、置运行标志、启动循环；任一步失败都不留下半初始化状态。</item>
/// <item>停止幂等且并发安全：多个调用者等待同一个停止任务；判据是资源是否还在，而非运行标志（循环异常退出后 <see cref="IsRunning" /> 已为 false，停止仍须关闭 socket、清会话、释放 CTS）。</item>
/// <item>生命周期令牌取消等价于一次正常的 <see cref="StopAsync" />，不直接杀掉接收循环（后者会绕过全部清理）。</item>
/// <item><see cref="DisposeAsync" /> 之后不可再启动。</item>
/// </list>
/// </remarks>
internal sealed class EndpointLifecycle : IAsyncDisposable
{
  private readonly Lock _gate = new();
  private readonly Func<ILogger> _loggerAccessor;
  private readonly string _source;

  private CancellationTokenSource? _lifecycleCts;
  private CancellationTokenRegistration _lifetimeRegistration;
  private Task? _loopTask;
  private Socket? _socket;
  private Func<ValueTask>? _stopCleanup;
  private Task? _stopTask;
  private int _disposed;
  private volatile bool _isRunning;

  internal EndpointLifecycle(Func<ILogger> loggerAccessor, string source)
  {
    _loggerAccessor = loggerAccessor;
    _source = source;
  }

  private ILogger Logger => _loggerAccessor();

  /// <summary>是否正在运行（循环退出后会置 false，但停止仍需执行清理）。</summary>
  internal bool IsRunning => _isRunning;

  /// <summary>是否已销毁（销毁后不可再启动）。</summary>
  internal bool IsDisposed => Volatile.Read(ref _disposed) != 0;

  /// <summary>当前 socket；未启动或已停止时为 <see langword="null" />。</summary>
  internal Socket? Socket => Volatile.Read(ref _socket);

  /// <summary>启动端点。</summary>
  /// <param name="lifetimeToken">生命周期令牌：取消等价于 <see cref="StopAsync" />；启动动作本身同步，不支持启动期取消。</param>
  /// <param name="bindAndListen">创建并绑定 socket；抛异常表示启动失败（该类不释放其已创建的资源，绑定实现需自行回滚）。</param>
  /// <param name="runLoop">运行循环（接收/接受）；收到取消令牌后应尽快退出。</param>
  /// <param name="stopCleanup">停止时执行的端点自有清理（关会话、完成通道等）；可为 <see langword="null" />。</param>
  /// <param name="onStarted">启动成功后的回调（如打印启动日志）；可为 <see langword="null" />。</param>
  internal Task StartAsync(
    CancellationToken lifetimeToken,
    Func<Socket> bindAndListen,
    Func<Socket, CancellationToken, Task> runLoop,
    Func<ValueTask>? stopCleanup,
    Action? onStarted = null)
  {
    if (IsDisposed)
    {
      throw new ObjectDisposedException(_source, "端点已销毁，不能再次启动。");
    }

    // 宿主已在关闭中：不要启动（否则会绑定端口后立刻停机，徒增资源抖动）
    lifetimeToken.ThrowIfCancellationRequested();

    using (_gate.EnterScope())
    {
      if (_isRunning)
      {
        throw new InvalidOperationException($"{_source} 已在运行。");
      }

      if (_stopTask is { IsCompleted: false })
      {
        throw new InvalidOperationException($"{_source} 正在停止，请等待 StopAsync 完成后再启动。");
      }

      var socket = bindAndListen();
      var cts = new CancellationTokenSource();

      _socket = socket;
      _lifecycleCts = cts;
      _stopCleanup = stopCleanup;

      if (lifetimeToken.CanBeCanceled)
      {
        // 只触发一次正常停机，不把令牌链进循环（链进去会让"循环静默退出"绕过清理）。
        // 回调在取消所属线程上执行，StopAsync 的故障必须被观察（否则成为 UnobservedTaskException）
        _lifetimeRegistration = lifetimeToken.Register(
          static state => ((EndpointLifecycle)state!).StopFromLifetimeToken(),
          this);
      }

      _isRunning = true;
      onStarted?.Invoke();
      _loopTask = RunLoopAsync(runLoop, socket, cts.Token);
    }

    return Task.CompletedTask;
  }

  /// <summary>停止端点（幂等、并发合并）；即使循环已异常退出也会完成全部清理。</summary>
  internal Task StopAsync()
  {
    using (_gate.EnterScope())
    {
      if (_stopTask is { IsCompleted: false })
      {
        return _stopTask;
      }

      if (_socket is null && _loopTask is null && _lifecycleCts is null)
      {
        return Task.CompletedTask;
      }

      _stopTask = StopCoreAsync();
      return _stopTask;
    }
  }

  /// <inheritdoc />
  public async ValueTask DisposeAsync()
  {
    await StopAsync().ConfigureAwait(false);
    Interlocked.Exchange(ref _disposed, 1);
  }

  /// <summary>生命周期令牌取消时停止端点；故障记日志，取消回调中的 fire-and-forget 不能被静默吞掉。</summary>
  private void StopFromLifetimeToken() => TaskObservation.Observe(StopAsync(), Logger, "Lifetime stop");

  private async Task RunLoopAsync(Func<Socket, CancellationToken, Task> runLoop, Socket socket, CancellationToken ct)
  {
    try
    {
      await runLoop(socket, ct).ConfigureAwait(false);
    }
    catch (OperationCanceledException)
    {
      // 正常停止
    }
    catch (Exception ex)
    {
      Logger.ZLogError($"{_source} 循环异常退出：{ex.Message}");
    }
    finally
    {
      _isRunning = false;
    }
  }

  private async Task StopCoreAsync()
  {
    _isRunning = false;

    // 先摘掉字段再关闭：避免外部读到"已摘掉但已 Dispose 的 socket"（LocalEndPoint 会抛 ODE）
    var cts = _lifecycleCts;
    var socket = _socket;
    var loop = _loopTask;
    var cleanup = _stopCleanup;

    _lifecycleCts = null;
    _socket = null;
    _loopTask = null;
    _stopCleanup = null;

    try
    {
      if (cts is not null)
      {
        try
        {
          await cts.CancelAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
          Logger.ZLogDebug($"{_source} 取消令牌失败：{ex.Message}");
        }
      }

      // 先关 socket：让阻塞中的 Accept/Receive 立刻退出，再等待循环
      try
      {
        socket?.Close();
      }
      catch (Exception ex)
      {
        Logger.ZLogDebug($"{_source} 关闭 socket 失败：{ex.Message}");
      }

      try
      {
        socket?.Dispose();
      }
      catch (Exception ex)
      {
        Logger.ZLogDebug($"{_source} 释放 socket 失败：{ex.Message}");
      }

      if (loop is not null)
      {
        try
        {
          await loop.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
          Logger.ZLogDebug($"{_source} 循环退出时抛出：{ex.Message}");
        }
      }

      if (cleanup is not null)
      {
        try
        {
          await cleanup().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
          Logger.ZLogError($"{_source} 停止清理失败：{ex.Message}");
        }
      }

      _lifetimeRegistration.Dispose();
      cts?.Dispose();
    }
    finally
    {
      _socket = null;
      _lifecycleCts = null;
      _loopTask = null;
      _stopCleanup = null;
    }
  }
}
