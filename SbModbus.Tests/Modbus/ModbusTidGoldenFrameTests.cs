using System.Reflection;
using SbModbus.Protocol.Modbus.ModbusClient;

namespace SbModbus.Tests;

/// <summary>Modbus TCP 事务 ID（TID）字节序锁定（黄金帧）。</summary>
/// <remarks>读侧 <c>FrameParser</c> 按小端解析 TID，写侧 <c>CreateFrame</c> 亦按小端写 2 字节；本测试用黄金帧锁定该字节序，避免后续改成网络字节序导致无法配对。TID 由 <c>Interlocked.Increment</c> 生成并自然回绕到 0（协议允许 TID=0）。</remarks>
[Trait("Kind", "Protocol")]
public class ModbusTidGoldenFrameTests
{
  /// <summary>FC01 读线圈响应帧（TCP）：回显请求 TID。长度=4（unit+fc+byteCount+data）。</summary>
  private static byte[] TcpCoilsResponse(byte[] request) =>
    [request[0], request[1], 0x00, 0x00, 0x00, 0x04, request[6], 0x01, 0x01, 0xFF];

  private static ModbusTcpClient CreateTcp(ScriptedTransport transport) =>
    new(transport)
    {
      RetryCount = 1,
      ReadTimeout = 2000,
      WriteTimeout = 2000
    };

  /// <summary>黄金帧：TID 小端（01 00 / 02 00），其余 MBAP+PDU 字节固定。</summary>
  [Fact]
  public async Task Tcp_TID_黄金帧_小端字节序且逐次自增()
  {
    var requests = new List<byte[]>();
    var transport = new ScriptedTransport
    {
      BinaryReplyFactory = request =>
      {
        lock (requests)
        {
          requests.Add((byte[])request.Clone());
        }

        return TcpCoilsResponse(request);
      }
    };

    using var client = CreateTcp(transport);

    await client.ReadCoilsAsync(1, 0, 8);
    await client.ReadCoilsAsync(1, 0, 8);

    Assert.Equal(2, requests.Count);

    // 第 1/2 次请求 TID = 1/2，线上低字节在前（小端）：01 00 / 02 00
    Assert.Equal("0100", Convert.ToHexString(requests[0][..2]));
    Assert.Equal("0200", Convert.ToHexString(requests[1][..2]));

    // 除 TID 外的黄金尾：protocol id=0、length=6、unit=1、FC=01、addr=0、qty=8
    byte[] goldenTail = [0x00, 0x00, 0x00, 0x06, 0x01, 0x01, 0x00, 0x00, 0x00, 0x08];
    Assert.Equal(Convert.ToHexString(goldenTail), Convert.ToHexString(requests[0].AsSpan(2)));
  }

  /// <summary>TID 回绕：65535 之后是 0，不跳过 0（协议允许 TID=0）。</summary>
  [Fact]
  public async Task Tcp_TID_回绕到0_不跳过()
  {
    var requests = new List<byte[]>();
    var transport = new ScriptedTransport
    {
      BinaryReplyFactory = request =>
      {
        lock (requests)
        {
          requests.Add((byte[])request.Clone());
        }

        return TcpCoilsResponse(request);
      }
    };

    using var client = CreateTcp(transport);

    // 直接置位计数器到 65535（私有实现细节；此处锁定“回绕不跳 0”的对外字节行为）
    var field = typeof(ModbusTcpClient).GetField("_transactionsId", BindingFlags.NonPublic | BindingFlags.Instance);
    Assert.NotNull(field);
    field.SetValue(client, 0xFFFF);

    await client.ReadCoilsAsync(1, 0, 8);

    Assert.Equal("0000", Convert.ToHexString(requests[0][..2]));
  }
}
