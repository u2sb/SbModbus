namespace SbModbus.Tests;

/// <summary>传输状态（<see cref="TransportState" /> / <c>SetState</c> / <c>OnStateChanged</c>）测试。</summary>
/// <remarks>核心不变量：布尔兼容事件与状态记账互不耦合，布尔事件无条件发射，状态事件只在真正变化时发射；若把布尔事件挂在状态变化之内，状态未变化的断开通知会被吞掉，导致服务端无法重连。</remarks>
[Trait(TestTraits.Kind, TestTraits.Kinds.Transport)]
[Trait(TestTraits.IoKind, TestTraits.Ios.Memory)]
public class TransportStateEventTests
{
  /// <summary>测试替身：纯内存传输，可手动推进状态 / 触发布尔通知。</summary>
  private sealed class FakeTransport : BaseTransport
  {
    public override bool IsConnected => State == TransportState.Connected;

    public override void Init()
    {
    }

    protected override ValueTask<bool> ConnectCoreAsync(CancellationToken ct)
    {
      ConnectStateChanged(this, true);
      return ValueTask.FromResult(true);
    }

    protected override ValueTask DisconnectCoreAsync(CancellationToken ct)
    {
      ConnectStateChanged(this, false);
      return ValueTask.CompletedTask;
    }

    protected override ValueTask<bool> ReconnectCoreAsync(CancellationToken ct) => ConnectCoreAsync(ct);

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) =>
      ValueTask.CompletedTask;

    public void PushState(TransportState state) => SetState(state);

    public void PushConnectStateChanged(bool isConnected) => ConnectStateChanged(this, isConnected);
  }

  [Fact]
  public void State_Default_IsDisconnected()
  {
    using var transport = new FakeTransport();

    Assert.Equal(TransportState.Disconnected, transport.State);
  }

  [Fact]
  public void SetState_OnlyRaisesStateEvent_NotBoolEvent()
  {
    using var transport = new FakeTransport();
    var states = new List<TransportState>();
    var bools = new List<bool>();
    transport.OnStateChanged += (_, state) => states.Add(state);
    transport.OnConnectStateChanged += (_, connected) => bools.Add(connected);

    transport.PushState(TransportState.Connecting);

    Assert.Equal([TransportState.Connecting], states);
    Assert.Empty(bools);
  }

  [Fact]
  public void SetState_SameStateTwice_RaisesStateEventOnce()
  {
    using var transport = new FakeTransport();
    var count = 0;
    transport.OnStateChanged += (_, _) => count++;

    transport.PushState(TransportState.Connected);
    transport.PushState(TransportState.Connected);

    Assert.Equal(1, count);
  }

  [Fact]
  public void ConnectStateChanged_RaisesBoolUnconditionally()
  {
    using var transport = new FakeTransport();
    var bools = new List<bool>();
    transport.OnConnectStateChanged += (_, connected) => bools.Add(connected);

    // 与改造前一致：布尔事件不去重（这正是保证断开通知不丢的关键）
    transport.PushConnectStateChanged(true);
    transport.PushConnectStateChanged(true);

    Assert.Equal([true, true], bools);
  }

  [Fact]
  public void ConnectStateChanged_UpdatesStateAndRaisesStateEventOnce()
  {
    using var transport = new FakeTransport();
    var states = new List<TransportState>();
    transport.OnStateChanged += (_, state) => states.Add(state);

    transport.PushConnectStateChanged(true);
    transport.PushConnectStateChanged(true);
    transport.PushConnectStateChanged(false);

    Assert.Equal([TransportState.Connected, TransportState.Disconnected], states);
    Assert.Equal(TransportState.Disconnected, transport.State);
  }

  [Fact]
  public void OnStateChanged_OneHandlerThrows_OtherHandlersStillInvoked()
  {
    using var transport = new FakeTransport();
    var invoked = new List<int>();
    transport.OnStateChanged += (_, _) => throw new InvalidOperationException("boom");
    transport.OnStateChanged += (_, _) => invoked.Add(1);

    transport.PushState(TransportState.Connected);

    Assert.Single(invoked);
  }
}

/// <summary>
///   TCP 客户端的真实状态事件序列（<see cref="TransportState.Connecting" /> / <see cref="TransportState.Disconnecting" /> 全保真）。
///   真实 socket 回环，故独立成 Network 类并入 <see cref="NetworkSerialCollection" /> 串行执行。
/// </summary>
[Collection(NetworkSerialCollection.Name)]
[Trait(TestTraits.Kind, TestTraits.Kinds.Network)]
[Trait(TestTraits.IoKind, TestTraits.Ios.Socket)]
public class TcpTransportStateEventTests
{
  [NetworkFact]
  public async Task TcpClientTransport_ConnectAndDisconnect_EmitsRichStatesAndBoolEdges()
  {
    // 端口 0：内核分配，Start 后取实际端口传给客户端（不使用 GetFreeTcpPort 的 TOCTOU）
    using var server = new TcpSessionServer(IPAddress.Loopback, 0);
    await server.StartAsync();
    var port = (ushort)server.ListenEndPoint!.Port;

    var transport = new TcpClientTransport
    {
      RemoteAddress = IPAddress.Loopback,
      RemotePort = port
    };
    transport.Init();

    var states = new List<TransportState>();
    var bools = new List<bool>();
    transport.OnStateChanged += (_, state) => states.Add(state);
    transport.OnConnectStateChanged += (_, connected) => bools.Add(connected);

    try
    {
      Assert.True(await transport.ConnectAsync());
      await transport.DisconnectAsync();

      // TCP 客户端是全保真的：含 Connecting / Disconnecting
      Assert.Equal(
        [TransportState.Connecting, TransportState.Connected, TransportState.Disconnecting, TransportState.Disconnected],
        states);
      Assert.Equal([true, false], bools);
    }
    finally
    {
      transport.Dispose();
    }
  }
}
