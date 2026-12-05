using System.Threading.Channels;
using Sb.Extensions.System.Buffers;
using SbModbus.Protocol.Modbus;
using SbModbus.Transports;

namespace SbModbus.Tests.Tests.Transports;

/// <summary>帧解析注册门控：Modbus 协议 Server 未 Start 或未注册站号 Channel 时，传输层收到字节不解析、不消费，原样保留字节流；Server 启动（RegisterStation）后接着解析缓冲中的整段字节（含先到帧与残帧）。</summary>
/// <remarks>收口点：<c>ModbusFrameRouter.Route</c>。</remarks>
[Trait(TestTraits.Kind, TestTraits.Kinds.Transport)]
[Trait(TestTraits.IoKind, TestTraits.Ios.Memory)]
public sealed class TransportServerFrameParsingGateTests
{

  private static Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 2000) =>
    TestWait.WaitUntilAsync(condition, TimeSpan.FromMilliseconds(timeoutMs), pollInterval: TimeSpan.FromMilliseconds(20));

  /// <summary>一条完整的 Modbus TCP 读保持寄存器请求（MBAP len=6，总长 12 字节）。</summary>
  private static readonly byte[] TcpFrame =
  [
    0x00, 0x01, 0x00, 0x00, 0x00, 0x06, 0x01, 0x03, 0x00, 0x00, 0x00, 0x01
  ];

  [Fact]
  public async Task NotRunning_NoParseAndBytesPreserved_UntilStart()
  {
    var (serverTransport, clientTransport) = LinkTransport.CreatePair();
    var frames = 0;

    // 真实帧型解析替身：长度足够且 MBAP 长度吻合时消费整帧并计数
    bool TcpParser(ITransport session, ref ReadOnlySpan<byte> buffer, out ModbusFrameMessage message)
    {
      message = default;
      if (buffer.Length < 12)
      {
        return false;   // 残帧：不消费
      }

      var mbapLength = (buffer[4] << 8) | buffer[5];
      var total = 6 + mbapLength;
      if (buffer.Length < total)
      {
        return false;   // 残帧：不消费
      }

      frames++;
      buffer = buffer.Slice(total);
      return true;
    }

    using var transportServer = new TransportServer(serverTransport, TcpParser);
    var channel = Channel.CreateUnbounded<ModbusFrameMessage>();

    try
    {
      // 传输服务器已监听，但协议 Server 未 Start（无站号注册）
      await transportServer.StartAsync();

      // 先到一帧：不解析（帧计数为 0）
      await clientTransport.WriteAsync(TcpFrame);
      await Task.Delay(300);
      Assert.Equal(0, frames);

      // Server 启动（注册站号）后：先到那帧仍留在缓冲，被后续数据触发后从头部续接解析
      transportServer.RegisterStation(1, channel.Writer);
      await clientTransport.WriteAsync(TcpFrame);
      await WaitUntilAsync(() => frames >= 2);
      Assert.Equal(2, frames);   // 启动前那帧与启动后这帧都被完整解析，字节流未被破坏
    }
    finally
    {
      await transportServer.StopAsync();
      transportServer.Dispose();
      channel.Writer.TryComplete();
      clientTransport.Dispose();
      serverTransport.Dispose();
    }
  }

  [Fact]
  public async Task Register_BufferedFrame_ParsedWithoutFurtherArrival()
  {
    var (serverTransport, clientTransport) = LinkTransport.CreatePair();
    var frames = 0;

    bool TcpParser(ITransport session, ref ReadOnlySpan<byte> buffer, out ModbusFrameMessage message)
    {
      message = default;
      if (buffer.Length < TcpFrame.Length)
      {
        return false;
      }

      frames++;
      buffer = buffer.Slice(TcpFrame.Length);
      return true;
    }

    using var transportServer = new TransportServer(serverTransport, TcpParser);
    var channel = Channel.CreateUnbounded<ModbusFrameMessage>();

    try
    {
      await transportServer.StartAsync();

      // 未注册站号：字节留在环里，不解析
      await clientTransport.WriteAsync(TcpFrame);
      await WaitUntilAsync(() => serverTransport.BufferedBytes == TcpFrame.Length);
      Assert.Equal(0, frames);

      // 注册站号即唤醒读取循环，无需再等到新数据才从 Head 续接
      transportServer.RegisterStation(1, channel.Writer);
      await WaitUntilAsync(() => frames == 1);
      Assert.Equal(1, frames);
    }
    finally
    {
      await transportServer.StopAsync();
      transportServer.Dispose();
      channel.Writer.TryComplete();
      clientTransport.Dispose();
      serverTransport.Dispose();
    }
  }

  [Fact]
  public async Task Stop_Restart_FramesBufferedAcrossBoundary_ArePreserved()
  {
    var (serverTransport, clientTransport) = LinkTransport.CreatePair();
    var frames = 0;

    bool TcpParser(ITransport session, ref ReadOnlySpan<byte> buffer, out ModbusFrameMessage message)
    {
      message = default;
      if (buffer.Length < 12)
      {
        return false;
      }

      var mbapLength = (buffer[4] << 8) | buffer[5];
      var total = 6 + mbapLength;
      if (buffer.Length < total)
      {
        return false;
      }

      frames++;
      buffer = buffer.Slice(total);
      return true;
    }

    using var transportServer = new TransportServer(serverTransport, TcpParser);
    var channel = Channel.CreateUnbounded<ModbusFrameMessage>();

    try
    {
      await transportServer.StartAsync();

      // 运行期：正常解析
      transportServer.RegisterStation(1, channel.Writer);
      await clientTransport.WriteAsync(TcpFrame);
      await WaitUntilAsync(() => frames == 1);

      // Server 停止（注销站号）：之后到达的帧不解析、不清空（保留在缓冲）
      transportServer.UnregisterStation(1);
      await clientTransport.WriteAsync(TcpFrame);
      await Task.Delay(300);
      Assert.Equal(1, frames);   // 停止期间未解析

      // Server 重启（重新注册）：新数据触发后，停止期间保留的帧被续接解析
      transportServer.RegisterStation(1, channel.Writer);
      await clientTransport.WriteAsync(TcpFrame);
      await WaitUntilAsync(() => frames == 3);
      Assert.Equal(3, frames);   // 停止期 1 帧 + 重启后 2 帧（含停止期缓冲），结构完好
    }
    finally
    {
      await transportServer.StopAsync();
      transportServer.Dispose();
      channel.Writer.TryComplete();
      clientTransport.Dispose();
      serverTransport.Dispose();
    }
  }
}
