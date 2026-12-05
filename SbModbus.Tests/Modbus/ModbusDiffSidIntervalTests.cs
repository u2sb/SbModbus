using System.Diagnostics;
using SbModbus.Protocol.Modbus.ModbusClient;

namespace SbModbus.Tests;

/// <summary>Modbus 不同站号间隔按“单客户端轮询多站号”语义生效：同一客户端内不同站号保持 <see cref="IModbusClient.DiffSidIntervalTime" />，同站号与首个命令不等待。</summary>
/// <remarks>脚本化传输（in-process），不依赖真实 socket 或串口。</remarks>
[Trait("Kind", "Protocol")]
public class ModbusDiffSidIntervalTests
{
  /// <summary>FC01 读线圈响应帧（RTU）：回显请求站号。</summary>
  private static byte[] RtuCoilsResponse(byte unit)
  {
    var frame = new byte[] { unit, 0x01, 0x01, 0xFF };
    var crc = ModbusCrc16.CalculateCrc16(frame);
    return [.. frame, (byte)(crc & 0xFF), (byte)(crc >> 8)];
  }

  /// <summary>FC01 读线圈响应帧（TCP）：回显请求 TID。</summary>
  private static byte[] TcpCoilsResponse(byte[] request)
  {
    return [request[0], request[1], 0x00, 0x00, 0x00, 0x04, request[6], 0x01, 0x01, 0xFF];
  }

  private static ModbusRtuClient CreateRtu(ScriptedTransport transport, int intervalMs) =>
    new(transport)
    {
      RetryCount = 1,
      ReadTimeout = 2000,
      WriteTimeout = 2000,
      DiffSidIntervalTime = intervalMs
    };

  /// <summary>首个命令不因客户端构造时间被误延时。</summary>
  [Fact]
  public async Task Rtu_首个命令_不因构造时间等待()
  {
    var transport = new ScriptedTransport { BinaryReplyFactory = request => RtuCoilsResponse(request[0]) };
    using var client = CreateRtu(transport, intervalMs: 400);

    var stopwatch = Stopwatch.StartNew();
    await client.ReadCoilsAsync(1, 0, 8);
    stopwatch.Stop();

    Assert.True(stopwatch.ElapsedMilliseconds < 200,
      $"首个命令不应等待不同站号间隔：{stopwatch.ElapsedMilliseconds}ms");
  }

  /// <summary>不同站号之间保持间隔（同一客户端轮询多站号）。</summary>
  [Fact]
  public async Task Rtu_不同站号_保持间隔()
  {
    var transport = new ScriptedTransport { BinaryReplyFactory = request => RtuCoilsResponse(request[0]) };
    using var client = CreateRtu(transport, intervalMs: 300);

    await client.ReadCoilsAsync(1, 0, 8);

    var stopwatch = Stopwatch.StartNew();
    await client.ReadCoilsAsync(2, 0, 8);
    stopwatch.Stop();

    Assert.True(stopwatch.ElapsedMilliseconds >= 150,
      $"不同站号应保持约 300ms 间隔：{stopwatch.ElapsedMilliseconds}ms");
  }

  /// <summary>同一站号的连续命令不等待。</summary>
  [Fact]
  public async Task Rtu_相同站号_不等待()
  {
    var transport = new ScriptedTransport { BinaryReplyFactory = request => RtuCoilsResponse(request[0]) };
    using var client = CreateRtu(transport, intervalMs: 400);

    await client.ReadCoilsAsync(1, 0, 8);

    var stopwatch = Stopwatch.StartNew();
    await client.ReadCoilsAsync(1, 0, 8);
    stopwatch.Stop();

    Assert.True(stopwatch.ElapsedMilliseconds < 200,
      $"相同站号不应等待：{stopwatch.ElapsedMilliseconds}ms");
  }

  /// <summary>TCP 同语义：不同单元标识之间保持间隔。</summary>
  [Fact]
  public async Task Tcp_不同站号_保持间隔()
  {
    var transport = new ScriptedTransport { BinaryReplyFactory = request => TcpCoilsResponse(request) };
    using var client = new ModbusTcpClient(transport)
    {
      RetryCount = 1,
      ReadTimeout = 2000,
      WriteTimeout = 2000,
      DiffSidIntervalTime = 300
    };

    await client.ReadCoilsAsync(1, 0, 8);

    var stopwatch = Stopwatch.StartNew();
    await client.ReadCoilsAsync(2, 0, 8);
    stopwatch.Stop();

    Assert.True(stopwatch.ElapsedMilliseconds >= 150,
      $"TCP 不同单元标识应保持约 300ms 间隔：{stopwatch.ElapsedMilliseconds}ms");
  }
}
