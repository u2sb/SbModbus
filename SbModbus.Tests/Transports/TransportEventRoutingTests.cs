using System.Threading.Channels;
using SbModbus.Protocol.Modbus;
using SbModbus.Transports;

namespace SbModbus.Tests;

/// <summary>传输事件与读路径：接收事件只通知新数据（不补发历史）；服务端 Stop 后传输自行重连不路由、不派发 OnSessionConnected；Stop/Dispose 幂等；重新 Start 恢复路由。</summary>
[Trait(TestTraits.Kind, TestTraits.Kinds.Transport)]
[Trait(TestTraits.IoKind, TestTraits.Ios.Memory)]
public class TransportEventRoutingTests
{
  /// <summary>Modbus TCP 读保持寄存器请求（unit=1，length=6）。</summary>
  private static byte[] ReadHoldingRegistersFrame(byte unit = 1) =>
    [0x00, 0x01, 0x00, 0x00, 0x00, 0x06, unit, 0x03, 0x00, 0x00, 0x00, 0x01];

  /// <summary>
  ///   统一事件模型：订阅不补发历史数据，订阅后的新数据才派发；已缓冲的历史字节仍可主动读取。
  /// </summary>
  [Fact]
  public async Task 订阅后_只派发新数据_历史仍可读取()
  {
    using var transport = new TestRoutingTransport();
    transport.Init();
    transport.Connect();

    // 无订阅者时先到达的数据留在缓冲区
    transport.Push([0x0A, 0x0B, 0x0C]);

    var handlerCalls = 0;
    transport.OnDataReceived += (_, e) =>
    {
      handlerCalls++;
      Assert.Equal(2, e.Data.Length);
    };

    transport.Push([0x0D, 0x0E]);

    Assert.Equal(1, handlerCalls);

    var buffer = new byte[8];
    Assert.Equal(5, await transport.ReadAsync(buffer));
    Assert.Equal(new byte[] { 0x0A, 0x0B, 0x0C, 0x0D, 0x0E }, buffer[..5]);
  }

  /// <summary>
  ///   真实 bug：传输自行断开后服务端 Stop 提前返回、留下接收订阅；传输随后自动重连会恢复路由。
  ///   修复后 Stop 取消读取循环与监听标志解耦，且 _userStopped 阻止重连再次开启路由。
  /// </summary>
  [Fact]
  public async Task 服务端Stop后_传输自动重连不再路由()
  {
    var transport = new TestRoutingTransport();
    using var server = new TransportServer(transport);
    var channel = Channel.CreateUnbounded<ModbusFrameMessage>();
    server.RegisterStation(1, channel.Writer);

    var sessionConnectedCount = 0;
    server.OnSessionConnected += _ => sessionConnectedCount++;

    server.Start();
    Assert.True(server.IsListening);

    // 正常运行时可路由
    transport.Push(ReadHoldingRegistersFrame());
    var frame = await channel.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
    Assert.Equal((byte)1, frame.UnitId);

    // 传输自行断开（拔插/对端关闭）：状态回调把监听标志置 false
    transport.AutoDisconnect();
    Assert.False(server.IsListening);

    // 用户 Stop 后读取循环停止，不会遗留到下一次自动重连
    server.Stop();
    var connectedAfterStop = sessionConnectedCount;

    // 传输自行重连后既不恢复路由，也不派发 OnSessionConnected
    transport.AutoReconnect();
    Assert.False(server.IsListening);
    Assert.Equal(connectedAfterStop, sessionConnectedCount);

    // 重连后再到数据不进入路由（读取循环已停止）
    transport.Push(ReadHoldingRegistersFrame());
    await Task.Delay(150);
    Assert.Equal(0, channel.Reader.Count);
  }

  /// <summary>Stop 与 Dispose 可重复调用（幂等），不抛异常。</summary>
  [Fact]
  public void Stop与Dispose_幂等()
  {
    var transport = new TestRoutingTransport();
    var server = new TransportServer(transport);

    server.Start();
    server.Stop();
    server.Stop();
    server.Dispose();
    server.Dispose();

    Assert.False(server.IsListening);
  }

  /// <summary>Stop 后重新 Start 必须恢复路由（_userStopped 在 Start 时清除）。</summary>
  [Fact]
  public async Task Stop后重新Start_恢复路由()
  {
    var transport = new TestRoutingTransport();
    using var server = new TransportServer(transport);
    var channel = Channel.CreateUnbounded<ModbusFrameMessage>();
    server.RegisterStation(1, channel.Writer);

    server.Start();
    transport.Push(ReadHoldingRegistersFrame());
    _ = await channel.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    server.Stop();
    transport.Push(ReadHoldingRegistersFrame());
    // 读取循环已停止：等待一个检测窗口后仍不应路由
    await Task.Delay(150);
    Assert.Equal(0, channel.Reader.Count);

    // 丢弃 Stop 期间未派发的残留字节，验证重新 Start 后新数据可正常路由
    await transport.ClearReadBufferAsync();

    server.Start();
    transport.Push(ReadHoldingRegistersFrame());
    _ = await channel.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
    Assert.Equal(0, channel.Reader.Count);
  }

  /// <summary>最小可路由传输：可模拟"自行断开 / 自行重连"（不经过服务端 Start/Stop）。</summary>
  private sealed class TestRoutingTransport : ConnectedTransportBase
  {
    private bool _connected;

    public override bool IsConnected => _connected;

    public override void Init()
    {
    }

    protected override ValueTask<bool> ConnectCoreAsync(CancellationToken ct)
    {
      if (_connected)
      {
        return ValueTask.FromResult(true);
      }

      _connected = true;
      MarkConnected();
      return ValueTask.FromResult(true);
    }

    protected override ValueTask DisconnectCoreAsync(CancellationToken ct)
    {
      if (!_connected)
      {
        return ValueTask.CompletedTask;
      }

      _connected = false;
      MarkDisconnected();
      return ValueTask.CompletedTask;
    }

    protected override ValueTask<bool> ReconnectCoreAsync(CancellationToken ct) => ConnectCoreAsync(ct);

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) =>
      ValueTask.CompletedTask;

    /// <summary>模拟收到数据（写入接收环形缓冲并触发接收事件）。</summary>
    public void Push(ReadOnlySpan<byte> data) => ReceiveData(data);

    /// <summary>模拟链路自行断开（无用户 Stop）。</summary>
    public void AutoDisconnect()
    {
      if (!_connected)
      {
        return;
      }

      _connected = false;
      MarkDisconnected();
    }

    /// <summary>模拟底层自动重连（不经用户 Start）。</summary>
    public void AutoReconnect()
    {
      if (_connected)
      {
        return;
      }

      _connected = true;
      MarkConnected();
    }

    /// <summary>同步连接（测试便捷入口）。</summary>
    public void Connect() => ConnectAsync().AsTask().GetAwaiter().GetResult();
  }
}
