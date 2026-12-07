namespace SbModbus.Tests;

/// <summary>Modbus 服务器行为集成测试（in-process，TCP 帧型）：客户端与 <see cref="ModbusTcpServer" /> 经 <see cref="LinkTransport.CreatePair" /> 内存双工对回环，不绑定真实端口。</summary>
/// <remarks>覆盖：异常响应、未注册站号超时、广播、写事件处理器、数量上限、重试/超时与异常帧动态缩短（脚本化传输驱动）。</remarks>
[Trait("Kind", "Protocol")]
public class ModbusServerBehaviorTests : IAsyncLifetime
{
  private LinkTransport _serverTransport = null!;
  private LinkTransport _clientTransport = null!;
  private TransportServer _transportServer = null!;
  private ModbusTcpServer _server = null!;

  public async ValueTask InitializeAsync()
  {
    (_serverTransport, _clientTransport) = LinkTransport.CreatePair();
    _server = new ModbusTcpServer { UnitIdentifier = { 1 } };
    _transportServer = new TransportServer(_serverTransport);
    await _transportServer.StartAsync();
    await _server.StartAsync(_transportServer);
  }

  public async ValueTask DisposeAsync()
  {
    await _server.StopAsync();
    _server.Dispose();
    _transportServer.Dispose();
    _clientTransport.Dispose();
  }

  private ModbusTcpClient CreateClient(int retryCount = 1, int readTimeoutMs = 2000) =>
    new(_clientTransport) { RetryCount = retryCount, ReadTimeout = readTimeoutMs, WriteTimeout = 2000 };

  /// <summary>停止后立即重启：旧处理循环的收尾不得注销新代次注册的站号，请求仍需得到响应。</summary>
  [Fact]
  public async Task StopThenStart_RoutesFramesAgain()
  {
    using var client = CreateClient();

    await client.WriteSingleRegisterAsync(1, 3, new byte[] { 0x11, 0x22 }).AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    await _server.StopAsync();
    await _server.StartAsync(_transportServer);

    var data = await client.ReadHoldingRegistersAsync(1, 3, 1).AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    Assert.Equal(new byte[] { 0x11, 0x22 }, data.ToArray());
  }

  [Fact]
  public async Task ReadOutOfRangeAddress_ThrowsIllegalDataAddress()
  {
    using var client = CreateClient();

    // 起始地址 65535 + 数量 2 超出范围，服务器返回 IllegalDataAddress 异常帧
    var ex = await Assert.ThrowsAsync<ModbusException>(
      () => client.ReadHoldingRegistersAsync(1, ushort.MaxValue, 2).AsTask());

    Assert.Equal(ModbusExceptionCode.IllegalDataAddress, ex.ExceptionCode);
  }

  [Fact]
  public async Task ReadUnregisteredStation_TimesOut()
  {
    using var client = CreateClient(readTimeoutMs: 300);

    // 站号 9 未注册：服务器静默忽略（不响应），客户端读超时
    var ex = await Assert.ThrowsAsync<ModbusException>(
      () => client.ReadHoldingRegistersAsync(9, 0, 1).AsTask());

    Assert.Contains("Timeout", ex.Message, StringComparison.OrdinalIgnoreCase);
  }

  [Fact]
  public async Task WriteMultipleRegisters_RegistersWriteHandler_Fires()
  {
    using var client = CreateClient();

    var fired = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
    _server.AddHandler(new ModbusRegistersWriteHandler(5, 3, _ => fired.TrySetResult(0)));

    await client.WriteMultipleRegistersAsync(1, 5, new byte[] { 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF })
      .AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    await fired.Task.WaitAsync(TimeSpan.FromSeconds(2));
  }

  [Fact]
  public async Task WriteMultipleRegisters_HandlerOutsideRange_NotFired()
  {
    using var client = CreateClient();

    var fired = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
    _server.AddHandler(new ModbusRegistersWriteHandler(100, 3, _ => fired.TrySetResult(0)));

    await client.WriteMultipleRegistersAsync(1, 5, new byte[] { 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF })
      .AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    // 写地址 5..7 与 handler 监听区间 100..102 不重叠，不应触发（负向校验：有界观察窗口内不完成）。
    await Assert.ThrowsAnyAsync<TimeoutException>(
      () => fired.Task.WaitAsync(TimeSpan.FromMilliseconds(200)));
    Assert.False(fired.Task.IsCompleted);
  }

  [Fact]
  public async Task WriteSingleCoil_CoilsWriteHandler_Fires()
  {
    using var client = CreateClient();

    var fired = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
    _server.AddHandler(new ModbusCoilsWriteHandler(0, 10, _ => fired.TrySetResult(0)));

    await client.WriteSingleCoilAsync(1, 3, true).AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    await fired.Task.WaitAsync(TimeSpan.FromSeconds(2));
  }

  [Fact]
  public void HoldingRegisters_Lock_ReadWrite()
  {
    using var locked = _server.HoldingRegisters.Lock();
    locked[0] = 0x1234;
    Assert.Equal((ushort)0x1234, locked[0]);
  }

  // 数据区地址空间 0–65535 全部可用

  [Fact]
  public async Task ReadHoldingRegisters_Address65535_ReturnsCorrectData()
  {
    // 通信层零字节序处理：寄存器数据原样传输，数据区是什么字节就传什么字节。
    // 直接写 Data 原始字节，验证"寄存器是什么样就传什么样"（不经过索引器，索引器是应用端便利 API）。
    using (var locked = _server.HoldingRegisters.Lock())
    {
      locked.Data[ushort.MaxValue * 2] = 0xBE;
      locked.Data[ushort.MaxValue * 2 + 1] = 0xEF;
    }

    using var client = CreateClient();
    var result = await client.ReadHoldingRegistersAsync(1, ushort.MaxValue, 1).AsTask()
      .WaitAsync(TimeSpan.FromSeconds(2));

    Assert.Equal(2, result.Length);
    Assert.Equal((byte)0xBE, result.Span[0]);
    Assert.Equal((byte)0xEF, result.Span[1]);
  }

  [Fact]
  public async Task WriteSingleRegister_Address65535_ReadsBackCorrectly()
  {
    using var client = CreateClient();

    await client.WriteSingleRegisterAsync(1, ushort.MaxValue, new byte[] { 0x12, 0x34 }).AsTask()
      .WaitAsync(TimeSpan.FromSeconds(2));
    var result = await client.ReadHoldingRegistersAsync(1, ushort.MaxValue, 1).AsTask()
      .WaitAsync(TimeSpan.FromSeconds(2));

    Assert.Equal((byte)0x12, result.Span[0]);
    Assert.Equal((byte)0x34, result.Span[1]);
  }

  [Fact]
  public async Task WriteSingleCoil_Address65535_ReadsBackCorrectly()
  {
    using var client = CreateClient();

    await client.WriteSingleCoilAsync(1, ushort.MaxValue, true).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
    var result = await client.ReadCoilsAsync(1, ushort.MaxValue, 1).AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    // 位视图 Length=1（点数量），bit0=1；原始位图 1 字节 = 0x01。
    CoilBitAssert.Equal(result, true);
    CoilBitAssert.RawBytes(result, 0x01);
  }

  // quantity 上限校验（超限返回 IllegalDataValue）

  [Fact]
  public async Task ReadHoldingRegisters_Quantity126_ThrowsIllegalDataValue()
  {
    using var client = CreateClient();

    // 读保持寄存器上限 125，请求 126 个时报 IllegalDataValue
    var ex = await Assert.ThrowsAsync<ModbusException>(
      () => client.ReadHoldingRegistersAsync(1, 0, 126).AsTask());

    Assert.Equal(ModbusExceptionCode.IllegalDataValue, ex.ExceptionCode);
  }

  [Fact]
  public async Task ReadCoils_Quantity2001_ThrowsIllegalDataValue()
  {
    using var client = CreateClient();

    // 读线圈上限 2000，请求 2001 个时报 IllegalDataValue
    var ex = await Assert.ThrowsAsync<ModbusException>(
      () => client.ReadCoilsAsync(1, 0, 2001).AsTask());

    Assert.Equal(ModbusExceptionCode.IllegalDataValue, ex.ExceptionCode);
  }

  [Fact]
  public async Task ReadHoldingRegisters_Quantity125_MaxBoundary_Succeeds()
  {
    using var client = CreateClient();

    // 边界值 125 合法
    var result = await client.ReadHoldingRegistersAsync(1, 0, 125).AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    Assert.Equal(250, result.Length);
  }

  [Fact]
  public async Task ReadCoils_Quantity2000_MaxBoundary_Succeeds()
  {
    using var client = CreateClient();

    // 边界值 2000 合法
    var result = await client.ReadCoilsAsync(1, 0, 2000).AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    // 新语义：Length = 点数量（2000），不是响应位图字节数（250）。
    Assert.Equal(2000, result.Length);
    Assert.Equal(250, result.Memory.Length);
    Assert.Equal(250, result.Span.Length);
  }

  // 广播（unitId=0）

  [Fact]
  public async Task BroadcastWriteSingleRegister_ExecutesWrite_NoResponse()
  {
    using var client = CreateClient(readTimeoutMs: 300);

    // 广播写：unitId=0 执行写入但不回响应，客户端读超时
    var ex = await Assert.ThrowsAsync<ModbusException>(
      () => client.WriteSingleRegisterAsync(0, 7, new byte[] { 0xAB, 0xCD }).AsTask());

    Assert.Contains("Timeout", ex.Message, StringComparison.OrdinalIgnoreCase);

    // 但数据确实已写入：通信层“收到什么写什么”，校验数据区原始字节即可
    using (var locked = _server.HoldingRegisters.Lock())
    {
      Assert.Equal((byte)0xAB, locked.Data[7 * 2]);
      Assert.Equal((byte)0xCD, locked.Data[7 * 2 + 1]);
    }
  }

  [Fact]
  public async Task BroadcastWriteSingleCoil_ExecutesWrite_NoResponse()
  {
    using var client = CreateClient(readTimeoutMs: 300);

    // 广播写线圈：unitId=0 执行写入但不回响应，客户端读超时
    var ex = await Assert.ThrowsAsync<ModbusException>(
      () => client.WriteSingleCoilAsync(0, 3, true).AsTask());

    Assert.Contains("Timeout", ex.Message, StringComparison.OrdinalIgnoreCase);

    // 但线圈确实已写入
    using (var locked = _server.Coils.Lock())
    {
      Assert.True(locked[3]);
    }
  }

  // 客户端重试：第一次超时后重试成功，length 不被异常响应污染

  [Fact]
  public async Task ReadHoldingRegisters_FirstAttemptTimesOut_RetrySucceeds()
  {
    // 可控脚本化传输：第一次请求不响应（触发客户端读超时），第二次返回正常响应。
    var writes = 0;
    var transport = new ScriptedTransport
    {
      BinaryReplyFactory = request =>
      {
        if (Interlocked.Increment(ref writes) == 1)
        {
          return null; // 第一次不应答，客户端 100ms 读超时后重试
        }

        // 第二次请求：返回正常响应（读 1 个保持寄存器 = 0x1234，11 字节）
        var response = new byte[11];
        response[0] = request[0]; // 回显 tid
        response[1] = request[1];
        response[2] = 0;
        response[3] = 0; // 协议标识符
        response[4] = 0;
        response[5] = 5; // MBAP 长度 = unit + FC + byteCount + data(2)
        response[6] = request[6]; // 回显 unit
        response[7] = 0x03; // FC03
        response[8] = 0x02; // byteCount
        response[9] = 0x12; // 寄存器高字节
        response[10] = 0x34; // 寄存器低字节
        return response;
      }
    };

    using var client = new ModbusTcpClient(transport) { RetryCount = 2, ReadTimeout = 100, WriteTimeout = 2000 };
    var result = await client.ReadHoldingRegistersAsync(1, 0, 1).AsTask().WaitAsync(TimeSpan.FromSeconds(2));

    Assert.Equal(2, result.Length);
    Assert.Equal((byte)0x12, result.Span[0]);
    Assert.Equal((byte)0x34, result.Span[1]);
  }

  [Fact]
  public async Task ReadHoldingRegisters_ExceptionResponse_ThrowsModbusException()
  {
    // 服务端返回异常帧（9 字节）时，客户端读取长度动态调整为 9，
    // VerifyFrame 识别异常码并抛出 ModbusException（而非被截断/误判/超时）。
    var transport = new ScriptedTransport
    {
      BinaryReplyFactory = request =>
      [
        request[0], request[1], 0x00, 0x00, 0x00, 0x03, request[6],
        0x83, (byte)ModbusExceptionCode.IllegalDataAddress
      ]
    };

    using var client = new ModbusTcpClient(transport) { RetryCount = 1, ReadTimeout = 100, WriteTimeout = 2000 };
    var ex = await Assert.ThrowsAsync<ModbusException>(
      () => client.ReadHoldingRegistersAsync(1, 0, 1).AsTask());

    Assert.Equal(ModbusExceptionCode.IllegalDataAddress, ex.ExceptionCode);
  }
}
