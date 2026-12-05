using System.Net.Sockets;

namespace SbModbus.Tests;

/// <summary>回环服务端夹具：绑定端口 0 并保持监听，暴露实际端口。</summary>
/// <remarks>
/// 测试期间一直持有 listener，避免端口被并行集合或其它进程抢占；销毁时取消、有界等待、<see cref="TcpListener.Stop" />。
/// 测试类须打 <c>Kind=Network</c> 与 <c>IO=Socket</c>，并加入 <c>NetworkSerial</c> 集合。
/// </remarks>
internal sealed class LoopbackServerFixture : IAsyncLifetime, IAsyncDisposable
{
  /// <summary>等待对端接入的默认上限（2s，与 <see cref="TestWait.DefaultTimeout" /> 一致）。</summary>
  public static readonly TimeSpan DefaultAcceptTimeout = TestWait.DefaultTimeout;

  /// <summary>优雅关闭的默认上限：取消后等待挂起 accept 退出的最长时限。</summary>
  public static readonly TimeSpan DefaultShutdownTimeout = TimeSpan.FromSeconds(2);

  private readonly CancellationTokenSource _lifetime = new();
  private readonly Lock _sync = new();
  private readonly List<Task> _pendingAccepts = [];
  private readonly List<TcpClient> _clients = [];

  private TcpListener? _listener;
  private int _port;
  private bool _stopped;

  /// <summary>实际绑定的回环端口（0 表示尚未启动）。</summary>
  public int Port => _port;

  /// <summary>实际绑定的回环端点（客户端连接目标）。</summary>
  public IPEndPoint EndPoint => new(IPAddress.Loopback, _port);

  /// <summary>listener 是否仍在监听（关闭后为 <see langword="false" />）。</summary>
  public bool IsListening
  {
    get
    {
      lock (_sync)
      {
        return _listener is not null && !_stopped;
      }
    }
  }

  /// <summary>创建并立即启动夹具（失败时自动清理，不泄漏 listener）。</summary>
  /// <param name="ct">启动取消。</param>
  /// <returns>已监听的回环夹具。</returns>
  public static async Task<LoopbackServerFixture> StartAsync(CancellationToken ct = default)
  {
    var fixture = new LoopbackServerFixture();

    try
    {
      await fixture.InitializeAsync().AsTask().WaitAsync(ct).ConfigureAwait(false);
      return fixture;
    }
    catch
    {
      await fixture.StopAsync().ConfigureAwait(false);
      throw;
    }
  }

  /// <summary>启动监听：<c>TcpListener(IPAddress.Loopback, 0)</c> 并读取 <c>LocalEndpoint.Port</c>；重复调用幂等。</summary>
  public ValueTask InitializeAsync()
  {
    lock (_sync)
    {
      if (_listener is not null || _stopped)
      {
        return ValueTask.CompletedTask;
      }

      var listener = new TcpListener(IPAddress.Loopback, 0);
      listener.Start();
      _listener = listener;
      _port = ((IPEndPoint)listener.LocalEndpoint!).Port;
    }

    return ValueTask.CompletedTask;
  }

  /// <summary>有界等待一个客户端接入（TCP 三次握手完成后返回）；超时、夹具关闭或外部取消都会抛异常，不会无限挂起。</summary>
  /// <param name="timeout">上限，默认 <see cref="DefaultAcceptTimeout" />。</param>
  /// <param name="ct">外部取消。</param>
  /// <returns>已接入的客户端（由夹具跟踪，关闭时统一释放；调用方不要自行释放）。</returns>
  public async Task<TcpClient> AcceptClientAsync(TimeSpan? timeout = null, CancellationToken ct = default)
  {
    var listener = _listener ?? throw new InvalidOperationException(
      "LoopbackServerFixture 尚未启动：请用 await LoopbackServerFixture.StartAsync() 或在 InitializeAsync 之后使用。");

    using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
    var acceptTask = listener.AcceptTcpClientAsync(linked.Token).AsTask();

    lock (_sync)
    {
      _pendingAccepts.Add(acceptTask);
    }

    try
    {
      var client = await acceptTask.WaitAsync(timeout ?? DefaultAcceptTimeout, linked.Token).ConfigureAwait(false);

      lock (_sync)
      {
        _clients.Add(client);
      }

      return client;
    }
    finally
    {
      lock (_sync)
      {
        _pendingAccepts.Remove(acceptTask);
      }
    }
  }

  /// <summary>创建一个到本夹具的客户端（<see cref="TcpClient.ConnectAsync(IPAddress, int)" />，2s 有界）。</summary>
  /// <param name="timeout">连接上限，默认 <see cref="DefaultAcceptTimeout" />。</param>
  /// <param name="ct">外部取消。</param>
  /// <returns>已连接的客户端（调用方负责释放）。</returns>
  public async Task<TcpClient> ConnectClientAsync(TimeSpan? timeout = null, CancellationToken ct = default)
  {
    if (_port == 0)
    {
      throw new InvalidOperationException("LoopbackServerFixture 尚未启动（Port=0）。");
    }

    var client = new TcpClient();

    try
    {
      await client.ConnectAsync(IPAddress.Loopback, _port, ct)
        .AsTask()
        .WaitAsync(timeout ?? DefaultAcceptTimeout, ct)
        .ConfigureAwait(false);
      return client;
    }
    catch
    {
      client.Dispose();
      throw;
    }
  }

  /// <summary>创建“已关闭的”回环端点：绑定端口 0 取得端口后立即释放。</summary>
  /// <remarks>仅用于负向测试（连接立即被拒绝、无监听时返回 false）；这类测试不需要保持监听，不存在 TOCTOU 影响面。需要监听时用 <see cref="StartAsync" />。</remarks>
  public static IPEndPoint CreateClosedEndpoint()
  {
    var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();

    try
    {
      return (IPEndPoint)listener.LocalEndpoint!;
    }
    finally
    {
      listener.Stop();
    }
  }

  /// <summary>优雅关闭：取消、有界等待挂起的 accept 退出、<see cref="TcpListener.Stop" />，再释放已接入客户端。</summary>
  /// <remarks>幂等且不抛异常（清理失败不掩盖测试结论）；清理期间只做有界等待，不无限等后台读循环。</remarks>
  public async Task StopAsync()
  {
    TcpListener? listener;
    Task[] pending;
    TcpClient[] clients;

    lock (_sync)
    {
      if (_stopped)
      {
        return;
      }

      _stopped = true;
      listener = _listener;
      _listener = null;
      pending = [.. _pendingAccepts];
      clients = [.. _clients];
      _clients.Clear();
    }

    try
    {
      await _lifetime.CancelAsync().ConfigureAwait(false);
    }
    catch (ObjectDisposedException)
    {
      // 已释放：忽略。
    }

    if (pending.Length > 0)
    {
      try
      {
        // 取消后挂起的 AcceptTcpClientAsync 以 OperationCanceledException 结束；
        // 此处做有界等待，防止个别实现吞掉取消造成 Dispose 挂死。
        await Task.WhenAll(pending).WaitAsync(DefaultShutdownTimeout).ConfigureAwait(false);
      }
      catch (Exception)
      {
        // 取消、超时、客户端异常都在预期内：清理期间不抛出。
      }
    }

    try
    {
      listener?.Stop();
    }
    catch (Exception)
    {
      // Stop 在已关闭的 listener 上可能抛 SocketException：忽略。
    }

    foreach (var client in clients)
    {
      try
      {
        client.Dispose();
      }
      catch (Exception)
      {
        // 忽略：清理期间不抛出。
      }
    }

    _lifetime.Dispose();
  }

  /// <summary>xunit <see cref="IAsyncLifetime" />（继承自 <see cref="IAsyncDisposable" />）的释放钩子。</summary>
  /// <returns>关闭完成的 <see cref="ValueTask" />。</returns>
  async ValueTask IAsyncDisposable.DisposeAsync() => await StopAsync().ConfigureAwait(false);
}
