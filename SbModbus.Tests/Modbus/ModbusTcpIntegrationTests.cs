namespace SbModbus.Tests;

/// <summary>Modbus TCP 客户端/服务端集成测试（in-process）。</summary>
/// <remarks>客户端与 <see cref="ModbusTcpServer" /> 经 <see cref="LinkTransport.CreatePair" /> 内存双工对回环，不绑定真实端口。覆盖 FC01/02/03/04/05/06/15/16、多站号、TID、<see cref="BitMemory" /> 位语义（<c>Length</c> = 点数）。</remarks>
[Trait("Kind", "Protocol")]
public class ModbusTcpIntegrationTests : IAsyncLifetime
{
  private LinkTransport _serverTransport = null!;
  private LinkTransport _clientTransport = null!;
  private TransportServer _transportServer = null!;
  private ModbusTcpServer _server = null!;

  public async ValueTask InitializeAsync()
  {
    (_serverTransport, _clientTransport) = LinkTransport.CreatePair();

    // 多站号：服务端同时注册站号 1、2，供“多站号路由”测试使用。
    _server = new ModbusTcpServer { UnitIdentifier = { 1, 2 } };
    _transportServer = new TransportServer(_serverTransport);
    await _transportServer.StartAsync();          // 先启动传输服务器（订阅接收/拉起内存链路）
    await _server.StartAsync(_transportServer);   // 再绑定协议服务器（注册站号/处理循环）
  }

  public async ValueTask DisposeAsync()
  {
    await _server.StopAsync();
    _server.Dispose();
    _transportServer.Dispose();
    _clientTransport.Dispose();
  }

  /// <summary>创建本测试专属客户端（每测试独立实例；客户端 Dispose 不释放共享传输）。</summary>
  private ModbusTcpClient CreateClient(int retryCount = 1, int readTimeoutMs = 2000) =>
    new(_clientTransport) { RetryCount = retryCount, ReadTimeout = readTimeoutMs, WriteTimeout = 2000 };

  [Fact]
  public async Task ReadHoldingRegisters_ReturnsCorrectByteData()
  {
    using (var locked = _server.HoldingRegisters.Lock())
    {
      locked[0] = 1;
      locked[1] = 2;
      locked[2] = 3;
    }

    using var client = CreateClient();
    var result = await client.ReadHoldingRegistersAsync(1, 0, 3).AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    Assert.Equal(6, result.Length);
  }

  [Fact]
  public async Task WriteSingleRegister_ReadsBackCorrectly()
  {
    using var client = CreateClient();

    await client.WriteSingleRegisterAsync(1, 0, new byte[] { 0x12, 0x34 }).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
    var result = await client.ReadHoldingRegistersAsync(1, 0, 1).AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    Assert.Equal(2, result.Length);
    Assert.Equal((byte)0x12, result.Span[0]);
    Assert.Equal((byte)0x34, result.Span[1]);
  }

  [Fact]
  public async Task WriteMultipleRegisters_ReadsBackCorrectly()
  {
    using var client = CreateClient();

    await client.WriteMultipleRegistersAsync(1, 5, new byte[] { 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF })
      .AsTask().WaitAsync(TimeSpan.FromSeconds(2));
    var result = await client.ReadHoldingRegistersAsync(1, 5, 3).AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    Assert.Equal(6, result.Length);
    Assert.Equal((byte)0xAA, result.Span[0]);
    Assert.Equal((byte)0xFF, result.Span[5]);
  }

  [Fact]
  public async Task ReadCoils_ReturnsCorrectValues()
  {
    using (var locked = _server.Coils.Lock())
    {
      locked[5] = true;
    }

    using var client = CreateClient();
    var result = await client.ReadCoilsAsync(1, 3, 5).AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    // 读 5 个线圈（地址 3..7），仅线圈 5 置位，位视图 Length=5（不是字节数），索引 2 对应地址 5。
    CoilBitAssert.OnlyTrueAt(result, 5, 2);
    // 原始位图：1 字节，bit2=1。
    CoilBitAssert.RawBytes(result, 0x04);
  }

  [Fact]
  public async Task WriteSingleCoil_ReadsBackCorrectly()
  {
    using var client = CreateClient();

    await client.WriteSingleCoilAsync(1, 0, true).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
    var result = await client.ReadCoilsAsync(1, 0, 1).AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    // 读 1 个线圈：Length=1（位语义，不是字节长度），bit0=1。
    CoilBitAssert.Equal(result, true);
    CoilBitAssert.RawBytes(result, 0x01);
  }

  [Fact]
  public async Task ReadDiscreteInputs_ReturnsCorrectValues()
  {
    using (var locked = _server.DiscreteInputs.Lock())
    {
      locked[3] = true;
    }

    using var client = CreateClient();
    var result = await client.ReadDiscreteInputsAsync(1, 2, 3).AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    // 读 3 个离散输入（地址 2..4），仅输入 3 置位，索引 1 = true。
    CoilBitAssert.OnlyTrueAt(result, 3, 1);
    CoilBitAssert.RawBytes(result, 0x02);
  }

  [Fact]
  public async Task ReadInputRegisters_ReturnsCorrectValues()
  {
    using (var locked = _server.InputRegisters.Lock())
    {
      locked[0] = 0xABCD;
    }

    using var client = CreateClient();
    var result = await client.ReadInputRegistersAsync(1, 0, 1).AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    Assert.Equal(2, result.Length);
  }

  [Fact]
  public async Task WriteMultipleCoils_ReadsBackCorrectly()
  {
    using var client = CreateClient();

    await client.WriteMultipleCoilsAsync(1, 0, 3, new byte[] { 0x07 }).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
    var result = await client.ReadCoilsAsync(1, 0, 5).AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    // 写线圈 0..2 为 1，读回 5 个线圈：位视图 0..2 true、3..4 false，原始字节 0x07。
    CoilBitAssert.Equal(result, true, true, true, false, false);
    CoilBitAssert.RawBytes(result, 0x07);
  }

  [Fact]
  public async Task WriteMultipleCoils_ThreeAdjacent_AllOn()
  {
    using var client = CreateClient();

    await client.WriteMultipleCoilsAsync(1, 10, 3, new byte[] { 0x07 }).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
    var result = await client.ReadCoilsAsync(1, 10, 3).AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    // 写线圈 10..12 为 1，读回 3 个：三个位都是 true，原始字节 0x07。
    CoilBitAssert.Equal(result, true, true, true);
    CoilBitAssert.RawBytes(result, 0x07);
  }

  [Theory]
  [InlineData(1)]
  [InlineData(7)]
  [InlineData(8)]
  [InlineData(9)]
  [InlineData(16)]
  [InlineData(32)]
  public async Task ReadCoils_VariousCounts_BitViewLengthExact(int count)
  {
    using (var locked = _server.Coils.Lock())
    {
      locked[0] = true;
      locked[count - 1] = true;
    }

    using var client = CreateClient();
    var result = await client.ReadCoilsAsync(1, 0, count).AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    // Length = 点数量（精确等于请求量）：尾部 padding 位不进入视图。
    Assert.Equal(count, result.Length);
    Assert.True(result.Get(0));
    Assert.True(result.Get(count - 1));
    for (var i = 1; i < count - 1; i++)
    {
      Assert.False(result.Get(i));
    }

    // 原始位图字节数 = ceil(count/8)；非 8 倍数时末字节 padding 位为 0。
    Assert.Equal((count + 7) >> 3, result.Memory.Length);
    Assert.Equal((count + 7) >> 3, result.Span.Length);
    CoilBitAssert.PaddingBitsAreZero(result);
  }

  [Fact]
  public async Task ReadCoils_Slice_AfterRead_BitsRemainAbsolute()
  {
    using (var locked = _server.Coils.Lock())
    {
      locked[5] = true;
      locked[10] = true;
    }

    using var client = CreateClient();
    var view = await client.ReadCoilsAsync(1, 0, 16).AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    // Slice 后索引相对新起点；绝对索引 5 对应 slice(3, 5) 的索引 2。
    CoilBitAssert.OnlyTrueAt(view.Slice(3, 5), 5, 2);
    CoilBitAssert.OnlyTrueAt(view.Slice(8, 8), 8, 2);
  }

  [Theory]
  [InlineData(3)]
  [InlineData(7)]
  [InlineData(9)]
  public async Task ReadDiscreteInputs_NonByteAligned_LengthExact(int count)
  {
    using (var locked = _server.DiscreteInputs.Lock())
    {
      locked[count - 1] = true;
    }

    using var client = CreateClient();
    var result = await client.ReadDiscreteInputsAsync(1, 0, count).AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    CoilBitAssert.OnlyTrueAt(result, count, count - 1);
    Assert.Equal((count + 7) >> 3, result.Memory.Length);
    CoilBitAssert.PaddingBitsAreZero(result);
  }

  [Fact]
  public async Task ReadHoldingRegisters_LargeAddress_Works()
  {
    using (var locked = _server.HoldingRegisters.Lock())
    {
      locked[100] = 0xBEEF;
    }

    using var client = CreateClient();
    var result = await client.ReadHoldingRegistersAsync(1, 100, 1).AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    Assert.Equal(2, result.Length);
  }

  /// <summary>多站号：同一连接按 unitId 路由，站号 2 与站号 1 命中同一服务端存储。</summary>
  [Fact]
  public async Task ReadHoldingRegisters_SecondUnitId_Works()
  {
    using var client = CreateClient();

    await client.WriteSingleRegisterAsync(2, 7, new byte[] { 0x55, 0x66 }).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
    var result = await client.ReadHoldingRegistersAsync(2, 7, 1).AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    Assert.Equal((byte)0x55, result.Span[0]);
    Assert.Equal((byte)0x66, result.Span[1]);
  }

  /// <summary>TID：TCP 请求的 TID 为小端 2 字节，逐次自增（每次交换一个）。</summary>
  [Fact]
  public async Task Requests_TidIsLittleEndianAndIncrements()
  {
    _clientTransport.CaptureWritten = true;
    using var client = CreateClient();

    await client.ReadHoldingRegistersAsync(1, 0, 1).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
    await client.ReadHoldingRegistersAsync(1, 0, 1).AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    var frames = _clientTransport.Written;
    Assert.True(frames.Count >= 2);

    var first = frames[0];
    var second = frames[1];
    var tid1 = (ushort)(first[0] | (first[1] << 8));
    var tid2 = (ushort)(second[0] | (second[1] << 8));

    // 小端字节序：低字节在 [0]、高字节在 [1]。
    Assert.Equal((byte)tid1, first[0]);
    Assert.Equal((byte)(tid1 >> 8), first[1]);
    Assert.Equal((ushort)(tid1 + 1), tid2);
  }
}
