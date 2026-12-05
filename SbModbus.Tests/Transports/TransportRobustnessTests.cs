namespace SbModbus.Tests;

/// <summary>传输基类清理健壮性：清理动作抛异常不能跳过后续步骤，断线通知必须照常派发。</summary>
[Trait("Kind", "Transport")]
public sealed class TransportRobustnessTests
{
  /// <summary>可注入清理/断线异常的传输。</summary>
  private sealed class ThrowingTransport : ConnectedTransportBase
  {
    public bool ThrowOnDispose { get; init; }

    public bool ThrowOnDisconnectedCore { get; init; }

    public override void Init()
    {
    }

    protected override ValueTask<bool> ConnectCoreAsync(CancellationToken ct) => ValueTask.FromResult(true);

    protected override ValueTask DisconnectCoreAsync(CancellationToken ct) => ValueTask.CompletedTask;

    protected override ValueTask<bool> ReconnectCoreAsync(CancellationToken ct) => ValueTask.FromResult(true);

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) =>
      ValueTask.CompletedTask;

    /// <summary>触发一次连接标记（模拟介质已连上）。</summary>
    public void SimulateConnect() => MarkConnected();

    /// <summary>触发一次断开标记（模拟介质关闭后的收尾）。</summary>
    public void SimulateDisconnect() => MarkDisconnected();

    protected override void OnDispose()
    {
      if (ThrowOnDispose)
      {
        throw new InvalidOperationException("dispose boom");
      }
    }

    protected override void OnDisconnectedCore()
    {
      if (ThrowOnDisconnectedCore)
      {
        throw new InvalidOperationException("disconnect boom");
      }
    }
  }

  /// <summary>OnDispose 抛异常时 Dispose 不向外抛，且重复调用幂等。</summary>
  [Fact]
  public void Dispose_CleanupThrows_DoesNotThrow_AndIsIdempotent()
  {
    var transport = new ThrowingTransport { ThrowOnDispose = true };

    transport.Dispose();
    transport.Dispose();
  }

  /// <summary>OnDisposedCore 抛异常时仍派发断开通知（上层据此重启重连），异常继续向上传递。</summary>
  [Fact]
  public void MarkDisconnected_CoreThrows_StillRaisesStateChanged()
  {
    var transport = new ThrowingTransport { ThrowOnDisconnectedCore = true };
    var states = new List<bool>();

    transport.OnConnectStateChanged += (_, connected) =>
    {
      lock (states)
      {
        states.Add(connected);
      }
    };

    transport.SimulateConnect();
    Assert.Throws<InvalidOperationException>(() => transport.SimulateDisconnect());

    lock (states)
    {
      Assert.Contains(false, states);
    }
  }

  /// <summary>Dispose 之后读取立即抛 ObjectDisposedException，不会挂在信号量上。</summary>
  [Fact]
  public async Task ReadAsync_AfterDispose_Throws()
  {
    var transport = new ThrowingTransport();
    transport.Dispose();

    await Assert.ThrowsAsync<ObjectDisposedException>(
      () => transport.ReadAsync(new byte[8]).AsTask());
  }
}
