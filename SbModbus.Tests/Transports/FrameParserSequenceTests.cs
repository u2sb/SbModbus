using System.Buffers;
using System.Collections.Concurrent;
using System.Threading.Channels;
using SbModbus.Protocol.Modbus;
using SbModbus.Transports;
using SbModbus.Transports.Utils.Checks;

namespace SbModbus.Tests;

/// <summary>序列版解析与路由：多段序列直接解析 Modbus TCP/RTU 帧，环形缓冲绕圈时无须池化拉平。</summary>
[Trait(TestTraits.Kind, TestTraits.Kinds.Unit)]
[Trait(TestTraits.IoKind, TestTraits.Ios.Memory)]
public class FrameParserSequenceTests
{
  private static ReadOnlySequence<byte> Split(byte[] data, int splitAt)
  {
    var first = new Segment(data.AsMemory(0, splitAt), 0);
    var second = first.Append(data.AsMemory(splitAt));
    return new ReadOnlySequence<byte>(first, 0, second, data.Length - splitAt);
  }

  private static ReadOnlySequence<byte> Single(byte[] data) => new(data);

  private sealed class Segment : ReadOnlySequenceSegment<byte>
  {
    internal Segment(ReadOnlyMemory<byte> memory, long runningIndex)
    {
      Memory = memory;
      RunningIndex = runningIndex;
    }

    internal Segment Append(ReadOnlyMemory<byte> memory)
    {
      var next = new Segment(memory, RunningIndex + Memory.Length);
      Next = next;
      return next;
    }
  }

  private static byte[] BuildTcpReadRequest()
  {
    var frame = new byte[] { 0x00, 0x01, 0x00, 0x00, 0x00, 0x06, 0x01, 0x03, 0x00, 0x00, 0x00, 0x01 };
    return frame;
  }

  private static byte[] BuildRtuReadRequest()
  {
    var frame = new byte[] { 0x01, 0x03, 0x00, 0x00, 0x00, 0x01 };
    var crc = ModbusCrc16.CalculateCrc16(frame);
    return [.. frame, (byte)crc, (byte)(crc >> 8)];
  }

  /// <summary>FC16 写多寄存器：slave + fc + 起始地址(2) + 数量(2) + byteCount + 数据 + CRC。</summary>
  private static byte[] BuildRtuWriteMultiple(byte[] data)
  {
    var quantity = (ushort)(data.Length / 2);
    var frame = new byte[7 + data.Length];
    frame[0] = 0x01;
    frame[1] = 0x10;
    frame[2] = 0x00;
    frame[3] = 0x10;                       // 起始地址 0x0010
    frame[4] = (byte)(quantity >> 8);
    frame[5] = (byte)quantity;
    frame[6] = (byte)data.Length;
    data.CopyTo(frame, 7);

    var crc = ModbusCrc16.CalculateCrc16(frame);
    return [.. frame, (byte)crc, (byte)(crc >> 8)];
  }

  [Fact]
  public void TcpSequence_SingleSegment_ParsesWithoutCopy()
  {
    var frame = BuildTcpReadRequest();

    var parsed = FrameParser.TryParseTcpSequence(null!, Single(frame), out var message, out var consumed);

    Assert.True(parsed);
    Assert.Equal(frame.Length, consumed);
    Assert.Equal(1, message.UnitId);
    Assert.Equal(ModbusFunctionCode.ReadHoldingRegisters, message.FunctionCode);
    Assert.Equal(0, message.StartingAddress);
    Assert.Equal(1, message.Quantity);
  }

  [Fact]
  public void TcpSequence_FrameInFirstSegmentWithTrailingBytes_ConsumesOnlyFrame()
  {
    var frame = BuildTcpReadRequest();
    byte[] data = [.. frame, 0xDE, 0xAD, 0xBE, 0xEF];   // 共 16 字节：头部必跨段，帧仍在第一段

    var parsed = FrameParser.TryParseTcpSequence(null!, Split(data, frame.Length), out var message,
      out var consumed);

    Assert.True(parsed);
    Assert.Equal(frame.Length, consumed);
    Assert.Equal(1, message.Quantity);
  }

  [Fact]
  public void TcpSequence_HeaderInsufficient_ReportsZeroConsumed()
  {
    var frame = BuildTcpReadRequest();

    Assert.False(FrameParser.TryParseTcpSequence(null!, Single(frame[..4]), out _, out var singleConsumed));
    Assert.Equal(0, singleConsumed);

    Assert.False(FrameParser.TryParseTcpSequence(null!, Split(frame[..4], 2), out _, out var splitConsumed));
    Assert.Equal(0, splitConsumed);
  }

  [Fact]
  public void TcpSequence_BadPdu_SkipsWholeFrame()
  {
    // MBAP 声明 PDU 长度 2（仅 unit + FC），FC03 需要 6 字节 → 坏帧整帧跳过
    var bad = new byte[] { 0x00, 0x01, 0x00, 0x00, 0x00, 0x02, 0x01, 0x03 };

    Assert.False(FrameParser.TryParseTcpSequence(null!, Single(bad), out _, out var consumed));
    Assert.Equal(bad.Length, consumed);
  }

  [Fact]
  public void TcpSequence_InvalidProtocolId_ConsumesWholeWindow()
  {
    var frame = BuildTcpReadRequest();
    frame[2] = 0x01;   // 协议标识非 0 → 既有语义：丢弃整个窗口

    Assert.False(FrameParser.TryParseTcpSequence(null!, Single(frame), out _, out var consumed));
    Assert.Equal(frame.Length, consumed);
  }

  [Fact]
  public void RtuSequence_SingleSegment_ParsesWithoutCopy()
  {
    var frame = BuildRtuReadRequest();

    var parsed = FrameParser.TryParseRtuSequence(null!, Single(frame), out var message, out var consumed);

    Assert.True(parsed);
    Assert.Equal(frame.Length, consumed);
    Assert.Equal(1, message.UnitId);
    Assert.Equal(ModbusFunctionCode.ReadHoldingRegisters, message.FunctionCode);
    Assert.Equal(0, message.StartingAddress);
    Assert.Equal(1, message.Quantity);
  }

  [Fact]
  public void RtuSequence_FrameInFirstSegmentWithTrailingBytes_ConsumesOnlyFrame()
  {
    var frame = BuildRtuReadRequest();
    byte[] data = [.. frame, 0xAA, 0xBB];

    var parsed = FrameParser.TryParseRtuSequence(null!, Split(data, frame.Length), out _, out var consumed);

    Assert.True(parsed);
    Assert.Equal(frame.Length, consumed);
  }

  [Fact]
  public void RtuSequence_HeaderInsufficient_ReportsZeroConsumed()
  {
    var frame = BuildRtuReadRequest();

    Assert.False(FrameParser.TryParseRtuSequence(null!, Single(frame[..2]), out _, out var singleConsumed));
    Assert.Equal(0, singleConsumed);

    Assert.False(FrameParser.TryParseRtuSequence(null!, Split(frame[..5], 2), out _, out var splitConsumed));
    Assert.Equal(0, splitConsumed);
  }

  [Fact]
  public void RtuSequence_WriteMultiple_ParsesDeterminedLength()
  {
    var frame = BuildRtuWriteMultiple(data: [0x12, 0x34, 0x56, 0x78]);

    var parsed = FrameParser.TryParseRtuSequence(null!, Split(frame, 5), out var message, out var consumed);

    Assert.True(parsed);
    Assert.Equal(frame.Length, consumed);
    Assert.Equal(ModbusFunctionCode.WriteMultipleRegisters, message.FunctionCode);
    Assert.Equal(2, message.Quantity);
    Assert.Equal(new byte[] { 4, 0x12, 0x34, 0x56, 0x78 }, message.Data.ToArray());
  }

  [Fact]
  public void RtuSequence_MismatchedByteCount_ResyncsOneByte()
  {
    // FC16 声明 2 个寄存器（期望 byteCount=4）却写 byteCount=3 → 坏帧滑窗重同步
    var frame = new byte[] { 0x01, 0x10, 0x00, 0x10, 0x00, 0x02, 0x03, 0x12, 0x34, 0x56, 0x00, 0x00 };

    Assert.False(FrameParser.TryParseRtuSequence(null!, Single(frame), out _, out var consumed));
    Assert.Equal(1, consumed);
  }

  [Fact]
  public void TcpSequence_SplitAcrossSegments_ParsesWholeFrame()
  {
    var frame = BuildTcpReadRequest();
    var sequence = Split(frame, 5);

    var parsed = FrameParser.TryParseTcpSequence(null!, sequence, out var message, out var consumed);

    Assert.True(parsed);
    Assert.Equal(frame.Length, consumed);
    Assert.Equal(1, message.UnitId);
    Assert.Equal(ModbusFunctionCode.ReadHoldingRegisters, message.FunctionCode);
    Assert.Equal(0, message.StartingAddress);
    Assert.Equal(1, message.Quantity);
  }

  [Fact]
  public void TcpSequence_Incomplete_ReportsZeroConsumed()
  {
    var frame = BuildTcpReadRequest();
    var sequence = Split(frame[..10], 4);

    var parsed = FrameParser.TryParseTcpSequence(null!, sequence, out _, out var consumed);

    Assert.False(parsed);
    Assert.Equal(0, consumed);
  }

  [Fact]
  public void RtuSequence_SplitAcrossSegments_ParsesWholeFrame()
  {
    var frame = BuildRtuReadRequest();
    var sequence = Split(frame, 3);

    var parsed = FrameParser.TryParseRtuSequence(null!, sequence, out var message, out var consumed);

    Assert.True(parsed);
    Assert.Equal(frame.Length, consumed);
    Assert.Equal(1, message.UnitId);
    Assert.Equal(ModbusFunctionCode.ReadHoldingRegisters, message.FunctionCode);
  }

  [Fact]
  public void RtuSequence_BadCrc_SlidesOneByte()
  {
    var frame = BuildRtuReadRequest();
    frame[^1] ^= 0xFF;
    var sequence = Split(frame, 4);

    var parsed = FrameParser.TryParseRtuSequence(null!, sequence, out _, out var consumed);

    Assert.False(parsed);
    Assert.Equal(1, consumed);   // 滑窗重同步只丢 1 字节，不整帧跳过
  }

  [Fact]
  public void RtuSequence_Incomplete_ReportsZeroConsumed()
  {
    var frame = BuildRtuReadRequest();
    var sequence = Split(frame[..5], 2);

    var parsed = FrameParser.TryParseRtuSequence(null!, sequence, out _, out var consumed);

    Assert.False(parsed);
    Assert.Equal(0, consumed);
  }

  [Fact]
  public async Task Router_WrappedBuffer_RoutesWithoutPooledFlatten()
  {
    using var transport = new WrappedFakeTransport(capacity: 16);

    // 先把 Head 推到 10：写 10 字节、读走 10 字节
    transport.PushReceive([0, 1, 2, 3, 4, 5, 6, 7, 8, 9]);
    var drain = new byte[10];
    Assert.Equal(10, await transport.ReadAsync(drain));

    // 再写 12 字节 TCP 帧：Head=10、Count=12 导致绕圈，帧被拆成 6 + 6 两段
    var frame = BuildTcpReadRequest();
    transport.PushReceive(frame);

    var channel = Channel.CreateUnbounded<ModbusFrameMessage>();
    var writers = new ConcurrentDictionary<byte, ChannelWriter<ModbusFrameMessage>>();
    writers[1] = channel.Writer;

    using var reader = transport.OpenReader();
    var window = await reader.PeekAsync(256).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
    Assert.False(window.Second.IsEmpty);

    var consumed = ModbusFrameRouter.Route(transport, window, FrameParser.TryParseTcp, writers);
    reader.Advance(consumed);

    Assert.True(channel.Reader.TryRead(out var message));
    Assert.Equal(1, message.UnitId);
    Assert.Equal(ModbusFunctionCode.ReadHoldingRegisters, message.FunctionCode);
    Assert.Equal(0, transport.BufferedBytes);
  }

  [Fact]
  public async Task Router_BadTcpPdu_SkipsFrameAndRoutesNext()
  {
    using var transport = new WrappedFakeTransport(capacity: 64);
    var bad = new byte[] { 0x00, 0x01, 0x00, 0x00, 0x00, 0x02, 0x01, 0x03 };
    var good = BuildTcpReadRequest();
    transport.PushReceive([.. bad, .. good]);

    var channel = Channel.CreateUnbounded<ModbusFrameMessage>();
    var writers = new ConcurrentDictionary<byte, ChannelWriter<ModbusFrameMessage>>();
    writers[1] = channel.Writer;

    using var reader = transport.OpenReader();
    var window = await reader.PeekAsync(256).AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    var consumed = ModbusFrameRouter.Route(transport, window, FrameParser.TryParseTcp, writers);
    reader.Advance(consumed);

    Assert.Equal(bad.Length + good.Length, consumed);
    Assert.True(channel.Reader.TryRead(out var message));
    Assert.Equal(ModbusFunctionCode.ReadHoldingRegisters, message.FunctionCode);
    Assert.Equal(0, transport.BufferedBytes);
  }

  private sealed class WrappedFakeTransport : BaseTransport
  {
    private bool _connected;

    internal WrappedFakeTransport(int capacity)
    {
      ReceiveCapacity = capacity;
    }

    public override bool IsConnected => _connected;

    public override void Init()
    {
    }

    protected override ValueTask<bool> ConnectCoreAsync(CancellationToken ct)
    {
      _connected = true;
      return ValueTask.FromResult(true);
    }

    protected override ValueTask DisconnectCoreAsync(CancellationToken ct)
    {
      _connected = false;
      return ValueTask.CompletedTask;
    }

    protected override ValueTask<bool> ReconnectCoreAsync(CancellationToken ct) => ValueTask.FromResult(true);

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) =>
      ValueTask.CompletedTask;

    internal void PushReceive(ReadOnlySpan<byte> data) => ReceiveData(data);
  }
}
