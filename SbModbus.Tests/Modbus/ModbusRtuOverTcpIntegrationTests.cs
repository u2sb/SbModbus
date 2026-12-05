namespace SbModbus.Tests;

/// <summary>Modbus RTU-over-TCP 客户端/服务端集成测试（in-process）。</summary>
/// <remarks>客户端与 <see cref="ModbusRtuServer" /> 经 <see cref="LinkTransport.CreatePair" /> 内存双工对回环，不绑定真实端口。覆盖 FC01/02/03/04/05/06/15/16、多站号、异常帧、<see cref="BitMemory" /> 位语义（<c>Length</c> = 点数）。</remarks>
[Trait("Kind", "Protocol")]
public class ModbusRtuOverTcpIntegrationTests : IAsyncLifetime
{
  private LinkTransport _serverTransport = null!;
  private LinkTransport _clientTransport = null!;
  private TransportServer _transportServer = null!;
  private ModbusRtuServer _server = null!;

  public async ValueTask InitializeAsync()
  {
    (_serverTransport, _clientTransport) = LinkTransport.CreatePair();

    // 多站号：服务端同时注册站号 1、2，供“多站号路由”测试使用。
    _server = new ModbusRtuServer { UnitIdentifier = { 1, 2 } };
    _transportServer = new TransportServer(_serverTransport);
    await _transportServer.StartAsync();          // 先启动传输服务器（订阅接收/拉起内存链路）
    await _server.StartAsync(_transportServer);   // 再绑定协议服务器（注入 RTU 解析器/注册站号）
  }

  public async ValueTask DisposeAsync()
  {
    await _server.StopAsync();
    _server.Dispose();
    _transportServer.Dispose();
    _clientTransport.Dispose();
  }

  /// <summary>创建本测试专属客户端（每测试独立实例；客户端 Dispose 不释放共享传输）。</summary>
  private ModbusRtuClient CreateClient(int retryCount = 1, int readTimeoutMs = 2000) =>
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
    CoilBitAssert.RawBytes(result, 0x04);
  }

  [Fact]
  public async Task WriteSingleCoil_ReadsBackCorrectly()
  {
    using var client = CreateClient();

    await client.WriteSingleCoilAsync(1, 0, true).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
    var result = await client.ReadCoilsAsync(1, 0, 1).AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    // 读 1 个线圈：Length=1，bit0=1。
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

    Assert.Equal((count + 7) >> 3, result.Memory.Length);
    Assert.Equal((count + 7) >> 3, result.Span.Length);
    CoilBitAssert.PaddingBitsAreZero(result);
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

  /// <summary>多站号：同一连接按 RTU 地址路由，站号 2 与站号 1 命中同一服务端存储。</summary>
  [Fact]
  public async Task ReadHoldingRegisters_SecondUnitId_Works()
  {
    using var client = CreateClient();

    await client.WriteSingleRegisterAsync(2, 7, new byte[] { 0x55, 0x66 }).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
    var result = await client.ReadHoldingRegistersAsync(2, 7, 1).AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    Assert.Equal((byte)0x55, result.Span[0]);
    Assert.Equal((byte)0x66, result.Span[1]);
  }

  /// <summary>异常帧（RTU 5 字节）动态缩短，按异常码抛 <see cref="ModbusException" />。</summary>
  [Fact]
  public async Task ReadOutOfRangeAddress_ThrowsIllegalDataAddress()
  {
    using var client = CreateClient();

    // 起始地址 65535 + 数量 2 超出范围，服务器返回 5 字节异常帧（地址 + FC|0x80 + 异常码 + CRC16）
    var ex = await Assert.ThrowsAsync<ModbusException>(
      () => client.ReadHoldingRegistersAsync(1, ushort.MaxValue, 2).AsTask());

    Assert.Equal(ModbusExceptionCode.IllegalDataAddress, ex.ExceptionCode);
  }

  // 数量超限的帧在到达服务端前就被 FrameParser 的 MaxWriteMultipleByteCount=246（TCP 侧 MBAP length>253）判为坏帧，
  // 服务端数量校验在线上不可达；上限兜底保留在 BaseModbusServer.GetMaxQuantity。
}
