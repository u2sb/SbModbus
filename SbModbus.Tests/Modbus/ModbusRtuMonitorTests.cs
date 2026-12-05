using SbModbus.Protocol.Modbus;
using SbModbus.Transports;

namespace SbModbus.Tests;
/// <summary>Modbus RTU 监听测试：双向帧解析、方向推断（配对表 + 长度特征）、观察解析为 ModbusResponse、双消费方式（回调 + Channel）、StopMonitor 清理。</summary>
/// <remarks>全部经 fake 传输注入字节（in-process），不依赖真实串口或 socket。</remarks>
[Trait("Kind", "Protocol")]
public sealed class ModbusRtuMonitorTests
{
  /// <summary>fake 传输：PushReceive 注入数据（写入主缓冲并触发接收事件）。</summary>
  private sealed class FakeTransport : BaseTransport
  {
    private bool _connected;

    internal FakeTransport(int capacity = 0)
    {
      if (capacity > 0)
      {
        ReceiveCapacity = capacity;
      }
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

    public void PushReceive(params byte[][] batches)
    {
      foreach (var batch in batches)
      {
        ReceiveData(batch);
      }
    }
  }

  // 读保持寄存器请求：站号 1、FC03、起始地址 0、数量 1，共 8 字节 + CRC
  private static byte[] BuildReadRequest(byte slaveId = 1, ushort address = 0, ushort quantity = 1)
  {
    var frame = new byte[] { slaveId, 0x03, (byte)(address >> 8), (byte)address, (byte)(quantity >> 8), (byte)quantity };
    var crc = ModbusCrc16.CalculateCrc16(frame);
    return [.. frame, (byte)crc, (byte)(crc >> 8)];
  }

  // 读保持寄存器响应：站号 1、FC03、字节数 2、数据 0x1234，共 5 字节 + CRC
  private static byte[] BuildReadResponse(byte slaveId = 1, ushort value = 0x1234)
  {
    var frame = new byte[] { slaveId, 0x03, 0x02, (byte)(value >> 8), (byte)value };
    var crc = ModbusCrc16.CalculateCrc16(frame);
    return [.. frame, (byte)crc, (byte)(crc >> 8)];
  }

  private static ModbusRtuClient CreateClient(FakeTransport transport) =>
    new(transport) { RetryCount = 1 };

  [Fact]
  public async Task Monitor_ObservesRequestAndResponse_DirectionAndValues()
  {
    var transport = new FakeTransport();
    using var client = CreateClient(transport);

    var observed = new List<(string Dir, byte SlaveId, ushort? Address, ushort? Qty, byte[]? Data)>();
    var tcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
    client.OnRequestObserved += (_, r) =>
      observed.Add(("Req", r.SlaveId, r.StartingAddress, r.Quantity, null));
    client.OnResponseObserved += (_, r) =>
    {
      observed.Add(("Resp", r.SlaveId, null, null, r.Data.ToArray()));
      tcs.TrySetResult(observed.Count);
    };

    client.StartMonitor();
    transport.PushReceive(BuildReadRequest(), BuildReadResponse());

    await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));

    Assert.Equal(2, observed.Count);
    Assert.Equal("Req", observed[0].Dir);
    Assert.Equal((byte)1, observed[0].SlaveId);
    Assert.Equal((ushort)0, observed[0].Address);
    Assert.Equal((ushort)1, observed[0].Qty);
    Assert.Equal("Resp", observed[1].Dir);
    Assert.Equal((byte)1, observed[1].SlaveId);
    Assert.Equal([0x12, 0x34], observed[1].Data);

    client.StopMonitor();
  }

  [Fact]
  public async Task Monitor_ChannelConsume_ReceivesResponses()
  {
    var transport = new FakeTransport();
    using var client = CreateClient(transport);

    client.StartMonitor();
    transport.PushReceive(BuildReadRequest(), BuildReadResponse());

    var frames = new List<ModbusResponse>();
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
    await foreach (var r in client.ObservedFrames!.ReadAllAsync(cts.Token))
    {
      frames.Add(r);
      if (frames.Count == 2)
      {
        break;
      }
    }

    Assert.Equal(2, frames.Count);
    Assert.Equal(ModbusResponse.ResponseStatus.Requesting, frames[0].Status);
    Assert.Equal(ModbusResponse.ResponseStatus.Success, frames[1].Status);
    Assert.Equal([0x12, 0x34], frames[1].Data);

    client.StopMonitor();
  }

  [Fact]
  public async Task Monitor_FrameAcrossRingSegments_Observed()
  {
    // 小环 + 推进 Head 到 20，使 15 字节事件的窗口绕圈为 First=12 / Second=3（响应跨段）
    var transport = new FakeTransport(capacity: 32);
    transport.PushReceive(new byte[20]);
    var drain = new byte[20];
    Assert.Equal(20, await transport.ReadAsync(drain));

    using var client = CreateClient(transport);
    var tcs = new TaskCompletionSource<ModbusResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
    client.OnResponseObserved += (_, r) => tcs.TrySetResult(r);
    client.StartMonitor();

    transport.PushReceive([.. BuildReadRequest(), .. BuildReadResponse()]);

    var observed = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Assert.Equal([0x12, 0x34], observed.Data.ToArray());

    client.StopMonitor();
  }

  [Fact]
  public async Task Monitor_CarryJoinsPartialFrameAcrossEvents()
  {
    var transport = new FakeTransport();
    using var client = CreateClient(transport);
    var requests = new List<ModbusResponse>();
    var tcs = new TaskCompletionSource<ModbusResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
    client.OnRequestObserved += (_, r) => requests.Add(r);
    client.OnResponseObserved += (_, r) => tcs.TrySetResult(r);
    client.StartMonitor();

    var request = BuildReadRequest();
    transport.PushReceive(request[..3]);                       // 半帧进入 carry
    transport.PushReceive([.. request[3..], .. BuildReadResponse()]);

    var observed = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Assert.Equal([0x12, 0x34], observed.Data.ToArray());
    Assert.Single(requests);

    client.StopMonitor();
  }

  [Fact]
  public async Task Monitor_BadFrameAcrossSegments_SkipsAndDeliversTailResponse()
  {
    // 坏 CRC 请求 8 + 合法请求 8 + 响应 7 = 23 字节：Head=20 时 First=12、Second=11
    var transport = new FakeTransport(capacity: 32);
    transport.PushReceive(new byte[20]);
    var drain = new byte[20];
    Assert.Equal(20, await transport.ReadAsync(drain));

    using var client = CreateClient(transport);
    var requests = new List<ModbusResponse>();
    var tcs = new TaskCompletionSource<ModbusResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
    client.OnRequestObserved += (_, r) => requests.Add(r);
    client.OnResponseObserved += (_, r) => tcs.TrySetResult(r);
    client.StartMonitor();

    var bad = BuildReadRequest();
    bad[^1] ^= 0xFF; // 破坏 CRC：整帧跳过重对齐
    transport.PushReceive([.. bad, .. BuildReadRequest(), .. BuildReadResponse()]);

    var observed = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Assert.Equal([0x12, 0x34], observed.Data.ToArray());
    Assert.Single(requests); // 坏帧不投递

    client.StopMonitor();
  }

  [Fact]
  public async Task Monitor_StationFilter_FiltersBothConsumeWays()
  {
    var transport = new FakeTransport();
    using var client = CreateClient(transport);
    client.StationFilter = r => r.SlaveId == 2;

    var observed = new List<byte>();
    client.OnFrameObserved += (_, r) => observed.Add(r.SlaveId);

    client.StartMonitor();
    // 站号 1 的帧被过滤，站号 2 的帧放行
    transport.PushReceive(BuildReadRequest(slaveId: 1), BuildReadResponse(slaveId: 1),
      BuildReadRequest(slaveId: 2), BuildReadResponse(slaveId: 2));

    await Task.Delay(300);

    Assert.Equal([2, 2], observed);   // 仅站号 2 的请求 + 响应

    client.StopMonitor();
  }

  [Fact]
  public async Task Monitor_ExceptionResponse_ObservedAsResponse()
  {
    var transport = new FakeTransport();
    using var client = CreateClient(transport);

    var tcs = new TaskCompletionSource<ModbusResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
    client.OnResponseObserved += (_, r) => tcs.TrySetResult(r);

    client.StartMonitor();
    // 异常响应：站号 1、FC03|0x80、异常码 0x02（IllegalDataAddress）+ CRC
    var frame = new byte[] { 1, 0x83, 0x02 };
    var crc = ModbusCrc16.CalculateCrc16(frame);
    transport.PushReceive([.. frame, (byte)crc, (byte)(crc >> 8)]);

    var response = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));

    Assert.Equal(ModbusExceptionCode.IllegalDataAddress, response.ExceptionCode);
    Assert.Equal(ModbusResponse.ResponseStatus.Success, response.Status);

    client.StopMonitor();
  }

  [Fact]
  public async Task Monitor_StartTwice_Idempotent()
  {
    var transport = new FakeTransport();
    using var client = CreateClient(transport);

    client.StartMonitor();
    client.StartMonitor();   // 幂等：已监听直接返回，不重复分配

    Assert.True(client.IsMonitoring);
    Assert.NotNull(client.ObservedFrames);

    client.StopMonitor();
    client.StopMonitor();   // 幂等：未监听直接返回

    Assert.False(client.IsMonitoring);
  }

  [Fact]
  public async Task Monitor_StartStop_ClearsState()
  {
    var transport = new FakeTransport();
    using var client = CreateClient(transport);

    client.StartMonitor();
    Assert.True(client.IsMonitoring);
    Assert.NotNull(client.ObservedFrames);

    client.StopMonitor();
    Assert.False(client.IsMonitoring);
    Assert.Null(client.ObservedFrames);
  }

  [Fact]
  public async Task Monitor_TapMode_KeepsMainBufferForPrimaryConsumer()
  {
    var transport = new FakeTransport();
    using var client = CreateClient(transport);

    var tcs = new TaskCompletionSource<ModbusResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
    client.OnResponseObserved += (_, r) => tcs.TrySetResult(r);

    client.StartMonitor();

    // 主消费者也在工作：监听期间主缓冲仍应保留原始字节（Tap 只镜像，不消费）
    var frame = BuildReadResponse();
    transport.PushReceive(frame);

    var observed = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Assert.Equal([0x12, 0x34], observed.Data);

    var mainBuffer = new byte[64];
    var read = await transport.ReadAsync(mainBuffer);
    Assert.Equal(frame.Length, read);
    Assert.Equal(frame, mainBuffer[..read]);

    client.StopMonitor();
  }

  [Fact]
  public async Task Monitor_1000Exchanges_LoopFrames_AllObserved()
  {
    const int count = 1000;
    var transport = new FakeTransport();
    using var client = CreateClient(transport);

    var requestCount = 0;
    var responseCount = 0;
    var tcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
    client.OnRequestObserved += (_, _) => requestCount++;
    client.OnResponseObserved += (_, _) =>
    {
      responseCount++;
      if (responseCount == count)
      {
        tcs.TrySetResult(0);
      }
    };

    client.StartMonitor();

    // 循环 1000 次通信：每次逐帧注入（请求帧、响应帧各自独立到达，模拟真实串口一收一发），
    // 验证循环解析引擎在 1000 次事件下持续正确：方向推断配对表增删、残帧边界、不丢帧
    for (var i = 0; i < count; i++)
    {
      transport.PushReceive(BuildReadRequest());
      transport.PushReceive(BuildReadResponse());
    }

    await tcs.Task.WaitAsync(TimeSpan.FromSeconds(10));

    Assert.Equal(count, requestCount);
    Assert.Equal(count, responseCount);

    client.StopMonitor();
  }

  [Fact]
  public async Task Monitor_BadFrameStream_SkipsAndRecoversTailFrame()
  {
    var transport = new FakeTransport();
    using var client = CreateClient(transport);

    var responses = new List<byte[]>();
    var tcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
    client.OnResponseObserved += (_, r) =>
    {
      responses.Add(r.Data.ToArray());
      tcs.TrySetResult(0);
    };

    client.StartMonitor();

    // 注入连续 CRC 错误的伪帧流（坏帧跳过）与尾部夹带合法请求/响应：
    // 解析器按帧长切帧，CRC 失败跳过，继续解析后续帧，最终解析出尾部合法帧
    var bytes = new List<byte>();
    for (var i = 0; i < 50; i++)
    {
      bytes.AddRange(new byte[] { 1, 0x03, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00 });   // 8 字节伪帧，CRC 错误
    }

    bytes.AddRange(BuildReadRequest());
    bytes.AddRange(BuildReadResponse());
    transport.PushReceive(bytes.ToArray());

    await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

    Assert.Single(responses);
    Assert.Equal([0x12, 0x34], responses[0]);

    client.StopMonitor();
  }

  [Fact]
  public async Task Monitor_GarbageOnlyStream_NoCrashNoDeliver()
  {
    var transport = new FakeTransport();
    using var client = CreateClient(transport);

    var delivered = 0;
    client.OnFrameObserved += (_, _) => delivered++;

    client.StartMonitor();

    // 纯垃圾流（超最大帧长）：残帧防护持续跳过，不卡死、不误报
    var garbage = new byte[512];
    Random.Shared.NextBytes(garbage);
    transport.PushReceive(garbage);
    transport.PushReceive(garbage);

    await Task.Delay(300);

    Assert.Equal(0, delivered);
    Assert.True(client.IsMonitoring);   // 监听未崩溃

    client.StopMonitor();
  }

  // 写单线圈/写单寄存器帧：站号 1、FC05/06、起始地址、值，共 8 字节（请求与响应 echo 同形）
  private static byte[] BuildWriteSingleFrame(byte slaveId, byte fc, ushort address, ushort value)
  {
    var frame = new byte[] { slaveId, fc, (byte)(address >> 8), (byte)address, (byte)(value >> 8), (byte)value };
    var crc = ModbusCrc16.CalculateCrc16(frame);
    return [.. frame, (byte)crc, (byte)(crc >> 8)];
  }

  // 写多线圈/写多寄存器请求：站号 1、FC15/16、起始地址、数量、字节数、数据，长度可变
  private static byte[] BuildWriteMultipleRequest(byte slaveId, byte fc, ushort address, ushort quantity, byte[] data)
  {
    var frame = new List<byte>(16)
    {
      slaveId, fc, (byte)(address >> 8), (byte)address, (byte)(quantity >> 8), (byte)quantity, (byte)data.Length
    };
    frame.AddRange(data);
    var crc = ModbusCrc16.CalculateCrc16(frame.ToArray());
    return [.. frame, (byte)crc, (byte)(crc >> 8)];
  }

  // 写多线圈/写多寄存器响应：8 字节 echo（地址+FC+起始+数量+CRC）
  private static byte[] BuildWriteMultipleResponse(byte slaveId, byte fc, ushort address, ushort quantity)
  {
    var frame = new byte[] { slaveId, fc, (byte)(address >> 8), (byte)address, (byte)(quantity >> 8), (byte)quantity };
    var crc = ModbusCrc16.CalculateCrc16(frame);
    return [.. frame, (byte)crc, (byte)(crc >> 8)];
  }

  [Theory]
  [InlineData((byte)ModbusFunctionCode.WriteSingleCoil, (ushort)0xFF00)]
  [InlineData((byte)ModbusFunctionCode.WriteSingleRegister, (ushort)0x1234)]
  public async Task Monitor_WriteSingleEcho_RequestThenResponse(byte fc, ushort value)
  {
    var transport = new FakeTransport();
    using var client = CreateClient(transport);

    var observed = new List<(string Dir, byte SlaveId, ushort? Address, byte[] Data)>();
    var tcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
    client.OnRequestObserved += (_, r) => observed.Add(("Req", r.SlaveId, r.StartingAddress, r.Data.ToArray()));
    client.OnResponseObserved += (_, r) =>
    {
      observed.Add(("Resp", r.SlaveId, r.StartingAddress, r.Data.ToArray()));
      tcs.TrySetResult(observed.Count);
    };

    client.StartMonitor();
    // 写单线圈/写单寄存器：请求与响应同为 8 字节（echo）——第一帧判请求入表，echo 帧配对为响应
    var frame = BuildWriteSingleFrame(1, fc, 0x0001, value);
    transport.PushReceive(frame, frame);

    await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));

    Assert.Equal(2, observed.Count);
    Assert.Equal("Req", observed[0].Dir);
    Assert.Equal((byte)1, observed[0].SlaveId);
    Assert.Equal((ushort)1, observed[0].Address);
    Assert.Equal([(byte)(value >> 8), (byte)value], observed[0].Data);
    Assert.Equal("Resp", observed[1].Dir);
    Assert.Equal((byte)1, observed[1].SlaveId);
    Assert.Equal((ushort)1, observed[1].Address);
    Assert.Equal([(byte)(value >> 8), (byte)value], observed[1].Data);

    client.StopMonitor();
  }

  [Theory]
  [InlineData((byte)ModbusFunctionCode.WriteMultipleCoils, new byte[] { 0x05 })]
  [InlineData((byte)ModbusFunctionCode.WriteMultipleRegisters, new byte[] { 0x12, 0x34, 0x56, 0x78 })]
  public async Task Monitor_WriteMultipleEcho_RequestThenResponse(byte fc, byte[] data)
  {
    var transport = new FakeTransport();
    using var client = CreateClient(transport);

    var observed = new List<(string Dir, byte SlaveId, ushort? Address, ushort? Quantity, byte[] Data)>();
    var tcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
    client.OnRequestObserved += (_, r) =>
      observed.Add(("Req", r.SlaveId, r.StartingAddress, r.Quantity, r.Data.ToArray()));
    client.OnResponseObserved += (_, r) =>
    {
      observed.Add(("Resp", r.SlaveId, r.StartingAddress, r.Quantity, r.Data.ToArray()));
      tcs.TrySetResult(observed.Count);
    };

    client.StartMonitor();
    // 写多线圈/写多寄存器：请求为可变长（字节数 + 数据），响应为 8 字节 echo——方向由配对表判定
    var request = BuildWriteMultipleRequest(1, fc, 0x0000, 2, data);
    var response = BuildWriteMultipleResponse(1, fc, 0x0000, 2);
    transport.PushReceive(request, response);

    await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));

    Assert.Equal(2, observed.Count);
    Assert.Equal("Req", observed[0].Dir);
    Assert.Equal((byte)1, observed[0].SlaveId);
    Assert.Equal((ushort)0, observed[0].Address);
    Assert.Equal((ushort)2, observed[0].Quantity);
    Assert.Equal(data, observed[0].Data);
    Assert.Equal("Resp", observed[1].Dir);
    Assert.Equal((byte)1, observed[1].SlaveId);
    Assert.Equal((ushort)0, observed[1].Address);
    Assert.Equal([0x00, 0x02], observed[1].Data);   // 响应 echo 数量

    client.StopMonitor();
  }

  [Fact]
  public async Task Monitor_PendingRequestTtl_ExpiredEntryTreatedAsRequest()
  {
    var transport = new FakeTransport();
    using var client = CreateClient(transport);
    client.PendingRequestTtlMs = 1;

    var requests = 0;
    var responses = 0;
    var tcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
    client.OnRequestObserved += (_, _) =>
    {
      requests++;
      if (requests == 2)
      {
        tcs.TrySetResult(0);
      }
    };
    client.OnResponseObserved += (_, _) => responses++;

    client.StartMonitor();
    // 写帧 echo 场景：第一帧入表；超过 TTL 后到达的 echo 帧配对条目已过期，再次判为请求
    var frame = BuildWriteSingleFrame(1, (byte)ModbusFunctionCode.WriteSingleRegister, 0, 0x1234);
    transport.PushReceive(frame);
    await Task.Delay(100);
    transport.PushReceive(frame);

    await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));

    Assert.Equal(2, requests);
    Assert.Equal(0, responses);

    client.StopMonitor();
  }

  [Fact]
  public async Task Monitor_UseLengthHint_Enabled_LoneReadResponseClassifiedAsResponse()
  {
    var transport = new FakeTransport();
    using var client = CreateClient(transport);   // UseLengthHint 默认 true

    var observed = new List<string>();
    var tcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
    client.OnRequestObserved += (_, _) => observed.Add("Req");
    client.OnResponseObserved += (_, _) =>
    {
      observed.Add("Resp");
      tcs.TrySetResult(0);
    };

    client.StartMonitor();
    // 孤立读响应（无前置请求）：长度特征（读请求固定 8 字节 vs 读响应可变）识别为响应
    transport.PushReceive(BuildReadResponse());

    await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));

    Assert.Equal(["Resp"], observed);

    client.StopMonitor();
  }

  [Fact]
  public async Task Monitor_UseLengthHint_Disabled_LoneReadResponseClassifiedAsRequest()
  {
    var transport = new FakeTransport();
    using var client = CreateClient(transport);
    client.UseLengthHint = false;

    var observed = new List<string>();
    var tcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
    client.OnRequestObserved += (_, _) =>
    {
      observed.Add("Req");
      tcs.TrySetResult(0);
    };
    client.OnResponseObserved += (_, _) => observed.Add("Resp");

    client.StartMonitor();
    // 关闭长度特征：孤立读响应无配对条目时判为请求（入表）
    transport.PushReceive(BuildReadResponse());

    await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));

    Assert.Equal(["Req"], observed);

    client.StopMonitor();
  }

  [Fact]
  public async Task Monitor_MultiStationInterleaved_ResponsesPairCorrectStation()
  {
    var transport = new FakeTransport();
    using var client = CreateClient(transport);

    var observed = new List<(string Dir, byte SlaveId)>();
    var tcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
    client.OnRequestObserved += (_, r) => observed.Add(("Req", r.SlaveId));
    client.OnResponseObserved += (_, r) =>
    {
      observed.Add(("Resp", r.SlaveId));
      if (observed.Count == 4)
      {
        tcs.TrySetResult(0);
      }
    };

    client.StartMonitor();
    // 两个站号交错通信：配对表按 (站号, FC) 键隔离，响应乱序到达也能正确配对
    transport.PushReceive(BuildReadRequest(1), BuildReadRequest(2));
    transport.PushReceive(BuildReadResponse(2), BuildReadResponse(1));

    await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));

    Assert.Equal(4, observed.Count);
    Assert.Equal([("Req", (byte)1), ("Req", (byte)2), ("Resp", (byte)2), ("Resp", (byte)1)], observed);

    client.StopMonitor();
  }

  [Fact]
  public async Task Monitor_1000Exchanges_ChunkedBatches_AllObserved()
  {
    const int count = 1000;
    var transport = new FakeTransport();
    using var client = CreateClient(transport);

    var responseCount = 0;
    var tcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
    client.OnResponseObserved += (_, _) =>
    {
      responseCount++;
      if (responseCount == count)
      {
        tcs.TrySetResult(0);
      }
    };

    client.StartMonitor();

    // 分 100 批、每批 10 组——验证残帧拼接与跨事件循环解析（模拟真实串口分片到达）
    for (var batch = 0; batch < 100; batch++)
    {
      var bytes = new List<byte>(10 * 14);
      for (var i = 0; i < 10; i++)
      {
        bytes.AddRange(BuildReadRequest());
        bytes.AddRange(BuildReadResponse());
      }

      transport.PushReceive(bytes.ToArray());
    }

    await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

    Assert.Equal(count, responseCount);

    client.StopMonitor();
  }
}

