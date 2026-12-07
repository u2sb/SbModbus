using System.Diagnostics;

namespace SbModbus.Tests;

/// <summary>Modbus TCP 交换循环接入 internal <c>BusExchangeEngine</c> 后公共行为保持测试。</summary>
/// <remarks>覆盖：黄金 MBAP 请求帧字节不变；9B 异常响应帧动态缩短后按异常码抛 <see cref="ModbusException" />；TID 校验失败消息保持；超时重试时每次尝试各派发一次 Sent；成功交换即记录上次站号，使 <c>DiffSidIntervalTime</c> 对后续请求生效。</remarks>
[Trait("Kind", "Protocol")]
public sealed class ModbusTcpEngineMigrationTests
{
  /// <summary>按请求回显 TID 构造 MBAP 响应帧（MBAP 7B + FC + 数据 PDU）。</summary>
  private static byte[] TcpResponse(byte[] request, byte unitId, ModbusFunctionCode functionCode,
    ReadOnlySpan<byte> pduData)
  {
    var pduLength = 1 + pduData.Length; // FC + 数据
    var frame = new byte[7 + pduLength];
    frame[0] = request[0]; // 回显 TID 两个字节
    frame[1] = request[1];
    frame[4] = (byte)((pduLength + 1) >> 8); // MBAP 长度 = unitId + PDU
    frame[5] = (byte)(pduLength + 1);
    frame[6] = unitId;
    frame[7] = (byte)functionCode;
    pduData.CopyTo(frame.AsSpan(8));
    return frame;
  }

  /// <summary>构造 TCP 异常响应帧（9 字节：MBAP 7B + FC|0x80 + 异常码）。</summary>
  private static byte[] TcpExceptionResponse(byte[] request, byte unitId, ModbusFunctionCode functionCode,
    ModbusExceptionCode code) =>
  [
    request[0], request[1], 0x00, 0x00, 0x00, 0x03, unitId,
    (byte)((byte)functionCode | 0x80), (byte)code
  ];

  /// <summary>引擎路径仍按旧规则构造 MBAP 请求帧（TID 大端、长度=unit+PDU），并解析正常响应。</summary>
  [Fact]
  public async Task Tcp_引擎路径_黄金MBAP请求帧与响应解析保持()
  {
    var transport = new ScriptedTransport
    {
      BinaryReplyFactory = request => TcpResponse(request, 1, ModbusFunctionCode.ReadHoldingRegisters,
        new byte[] { 0x02, 0x12, 0x34 })
    };
    using var client = new ModbusTcpClient(transport)
    {
      RetryCount = 1,
      ReadTimeout = 500,
      WriteTimeout = 1000
    };

    var data = await client.ReadHoldingRegistersAsync(1, 0, 1);

    Assert.Equal(new byte[] { 0x12, 0x34 }, data.ToArray());
    Assert.Single(transport.WrittenBytes);

    var request = transport.WrittenBytes[0];
    var tid = (ushort)((request[0] << 8) | request[1]);
    var golden = GoldenFrames.ModbusTcpFrame(tid, 1, new byte[] { 0x03, 0x00, 0x00, 0x00, 0x01 });
    Assert.Equal(Convert.ToHexString(golden), Convert.ToHexString(request));
  }

  /// <summary>异常响应帧（期望 11B、实际 9B）由引擎动态缩短，按异常码抛 <see cref="ModbusException" />。</summary>
  [Fact]
  public async Task Tcp_异常响应帧_动态缩短并抛ModbusException()
  {
    var transport = new ScriptedTransport
    {
      BinaryReplyFactory = request => TcpExceptionResponse(request, 1, ModbusFunctionCode.ReadHoldingRegisters,
        ModbusExceptionCode.IllegalDataAddress)
    };
    using var client = new ModbusTcpClient(transport)
    {
      RetryCount = 1,
      ReadTimeout = 500,
      WriteTimeout = 1000
    };

    var ex = await Assert.ThrowsAsync<ModbusException>(() => client.ReadHoldingRegistersAsync(1, 0, 1).AsTask());

    Assert.Equal(ModbusExceptionCode.IllegalDataAddress, ex.ExceptionCode);
    Assert.Equal(1, transport.WriteCount);
  }

  /// <summary>TID 不匹配仍抛带既有消息的 <see cref="ModbusException" />（配对校验行为不变）。</summary>
  [Fact]
  public async Task Tcp_TID不匹配_抛ModbusException且消息保持()
  {
    var transport = new ScriptedTransport
    {
      BinaryReplyFactory = request =>
      {
        var response = TcpResponse(request, 1, ModbusFunctionCode.ReadHoldingRegisters,
          new byte[] { 0x02, 0x12, 0x34 });
        response[0] ^= 0xFF; // 破坏 TID
        response[1] ^= 0xFF;
        return response;
      }
    };
    using var client = new ModbusTcpClient(transport)
    {
      RetryCount = 1,
      ReadTimeout = 500,
      WriteTimeout = 1000
    };

    var ex = await Assert.ThrowsAsync<ModbusException>(() => client.ReadHoldingRegistersAsync(1, 0, 1).AsTask());

    Assert.Contains("TransactionsId", ex.Message, StringComparison.Ordinal);
  }

  /// <summary>读超时重试：每次成功写出各派发一次 Sent（锁外、按序），成功后派发 Received。</summary>
  [Fact]
  public async Task Tcp_超时重试_每次尝试派发Sent_成功后派发Received()
  {
    var writes = 0;

    var transport = new ScriptedTransport
    {
      BinaryReplyFactory = request =>
      {
        // 第一次不应答（触发读超时），第二次返回正常响应
        if (Interlocked.Increment(ref writes) == 1)
        {
          return null;
        }

        return TcpResponse(request, 1, ModbusFunctionCode.ReadHoldingRegisters,
          new byte[] { 0x02, 0x12, 0x34 });
      }
    };
    using var client = new ModbusTcpClient(transport)
    {
      RetryCount = 2,
      ReadTimeout = 50,
      WriteTimeout = 1000
    };

    var events = new List<string>();
    client.OnFrameSent += (_, _) => events.Add("sent");
    client.OnFrameReceived += (_, _) => events.Add("recv");

    var data = await client.ReadHoldingRegistersAsync(1, 0, 1);

    Assert.Equal(new byte[] { 0x12, 0x34 }, data.ToArray());
    Assert.Equal(["sent", "sent", "recv"], events);
    Assert.Equal(2, transport.WriteCount);
  }

  /// <summary>TCP 统一租户模型后，成功交换会记录上次站号，同一客户端轮询不同 unitId 时 <c>DiffSidIntervalTime</c> 真正生效。</summary>
  [Fact]
  public async Task Tcp_不同站号_成功记录后保持间隔()
  {
    var transport = new ScriptedTransport
    {
      BinaryReplyFactory = request => TcpResponse(request, request[6],
        ModbusFunctionCode.ReadHoldingRegisters, new byte[] { 0x02, 0x12, 0x34 })
    };
    using var client = new ModbusTcpClient(transport)
    {
      RetryCount = 1,
      ReadTimeout = 500,
      WriteTimeout = 1000,
      DiffSidIntervalTime = 300
    };

    // 首个命令不因构造时间等待
    await client.ReadHoldingRegistersAsync(1, 0, 1);

    var stopwatch = Stopwatch.StartNew();
    await client.ReadHoldingRegistersAsync(2, 0, 1);
    stopwatch.Stop();

    Assert.True(stopwatch.ElapsedMilliseconds >= 150,
      $"不同站号应保持约 300ms 间隔：{stopwatch.ElapsedMilliseconds}ms");
  }
}
