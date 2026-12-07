using System.IO.Ports;
using SbModbus.SerialPortStream;

namespace SbModbus.Tests;

/// <summary>串口可靠性：写超时置故障并关端口、拒绝后续写、抛 <see cref="TimeoutException" />（不串帧）；写与接收 IO 异常断链；未连接写抛 <see cref="InvalidOperationException" />；Open 前订阅 DataReceived；WriteTimeout 小于等于 0 的语义；Close 失败仍断开；调用方取消不置故障；故障后可重新 Connect。</summary>
[Collection(TransportSerialCollection.Name)]
[Trait(TestTraits.Kind, TestTraits.Kinds.Transport)]
[Trait(TestTraits.IoKind, TestTraits.Ios.Serial)]
public class SerialPortTransportTests
{
  private static SerialPortTransport Create(FakeSerialIo io, int writeTimeout = 2000)
  {
    var transport = new SerialPortTransport(io) { PortName = "COM-TEST", WriteTimeout = writeTimeout };
    transport.Init();
    return transport;
  }

  /// <summary>写阻塞超时：抛 TimeoutException + 置故障 + 关端口 + 拒绝后续写（底层 WriteCalls 不增加）。</summary>
  [Fact]
  public async Task 写超时_置故障关端口并拒绝后续写()
  {
    var io = new FakeSerialIo { WriteBlock = new TaskCompletionSource().Task };
    using var transport = Create(io, writeTimeout: 50);

    Assert.True(transport.Connect());

    await Assert.ThrowsAsync<TimeoutException>(async () =>
    {
      await transport.WriteAsync(new byte[] { 0x01, 0x02, 0x03 });
    });

    Assert.False(transport.IsConnected);
    Assert.True(io.CloseCount >= 1, "写超时后必须关闭端口");

    // 拒绝后续写：不触碰底层 IO（否则在途写与新写会串帧）
    await Assert.ThrowsAsync<InvalidOperationException>(async () =>
    {
      await transport.WriteAsync(new byte[] { 0x04 });
    });
    Assert.Equal(1, io.WriteCalls);
  }

  /// <summary>写 IO 异常（拔插或驱动错误）时断链，后续写被拒绝。</summary>
  [Fact]
  public async Task 写IO异常_断链并拒绝后续写()
  {
    var io = new FakeSerialIo { WriteError = new IOException("模拟拔插") };
    using var transport = Create(io);

    Assert.True(transport.Connect());

    await Assert.ThrowsAsync<IOException>(async () =>
    {
      await transport.WriteAsync(new byte[] { 0x01 });
    });

    Assert.False(transport.IsConnected);
    Assert.True(io.CloseCount >= 1);

    await Assert.ThrowsAsync<InvalidOperationException>(async () =>
    {
      await transport.WriteAsync(new byte[] { 0x02 });
    });
    Assert.Equal(1, io.WriteCalls);
  }

  /// <summary>未连接写抛 InvalidOperationException（与 TCP 传输一致），不触碰底层 IO。</summary>
  [Fact]
  public async Task 未连接写_抛InvalidOperationException()
  {
    var io = new FakeSerialIo();
    using var transport = Create(io);

    await Assert.ThrowsAsync<InvalidOperationException>(async () =>
    {
      await transport.WriteAsync(new byte[] { 0x01 });
    });

    Assert.Equal(0, io.WriteCalls);
  }

  /// <summary>DataReceived 须在端口 Open 前订阅，避免连接即推送的首帧滞留。</summary>
  [Fact]
  public void 连接_Open前已订阅DataReceived()
  {
    var io = new FakeSerialIo();
    using var transport = Create(io);

    Assert.True(transport.Connect());

    Assert.True(io.HadSubscriberAtOpen);
  }

  /// <summary>接收路径 IO 异常（拔插）时置故障并断开，不必等上层命令超时才发现。</summary>
  /// <remarks>置故障同步生效；关闭端口与断开通知不能在 SerialPort 事件回调里同步执行，故延后到线程池，需有界等待。</remarks>
  [Fact]
  public async Task 接收IO异常_置故障断开()
  {
    var io = new FakeSerialIo();
    using var transport = Create(io);

    Assert.True(transport.Connect());

    io.Push("abc");
    io.ReadError = new IOException("模拟拔插");
    io.RaiseData();

    Assert.False(transport.IsConnected);
    Assert.Equal(1, io.ReadCalls);

    await TestWait.WaitUntilAsync(() => io.CloseCount >= 1);
  }

  /// <summary>WriteTimeout&lt;=0 视为无限：应用 -1 到串口，写路径不强加超时。</summary>
  [Fact]
  public async Task 写超时非正_视为无限()
  {
    var io = new FakeSerialIo();
    using var transport = Create(io, writeTimeout: 0);

    Assert.Equal(Timeout.Infinite, io.WriteTimeout);

    Assert.True(transport.Connect());
    Assert.Equal(Timeout.Infinite, io.WriteTimeout);

    await transport.WriteAsync(new byte[] { 0x01 });

    Assert.Equal(1, io.WriteCalls);
    Assert.True(transport.IsConnected);
  }

  /// <summary>Close 抛异常也必须完成断开（07：Close 保护），不能仍报“已连接”。</summary>
  [Fact]
  public void 断开_Close失败仍断链()
  {
    var io = new FakeSerialIo();
    using var transport = Create(io);

    Assert.True(transport.Connect());
    io.CloseThrows = true;

    Assert.True(transport.Disconnect());
    Assert.False(transport.IsConnected);
  }

  /// <summary>调用方取消写不置链路故障（由调用方重试/放弃，不影响后续命令）。</summary>
  [Fact]
  public async Task 调用方取消写_不置故障()
  {
    var io = new FakeSerialIo { WriteBlock = new TaskCompletionSource().Task };
    using var transport = Create(io, writeTimeout: 5000);

    Assert.True(transport.Connect());

    using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

    await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
    {
      await transport.WriteAsync(new byte[] { 0x01 }, cts.Token);
    });

    Assert.True(transport.IsConnected);
    Assert.Equal(0, io.CloseCount);
  }

  /// <summary>故障后重新 Connect 清除故障状态并可继续写。</summary>
  [Fact]
  public async Task 故障后重连_恢复写入()
  {
    var io = new FakeSerialIo { WriteBlock = new TaskCompletionSource().Task };
    using var transport = Create(io, writeTimeout: 50);

    Assert.True(transport.Connect());

    await Assert.ThrowsAsync<TimeoutException>(async () =>
    {
      await transport.WriteAsync(new byte[] { 0x01 });
    });
    Assert.False(transport.IsConnected);

    io.WriteBlock = null;
    Assert.True(transport.Connect());
    Assert.True(transport.IsConnected);

    await transport.WriteAsync(new byte[] { 0x02 });

    Assert.Equal(2, io.OpenCount);
    Assert.Single(io.Writes);
  }
}
