# 客户端

## 三种组合

| 组合 | 传输 | 客户端 |
|---|---|---|
| Modbus RTU | `SerialPortTransport` | `ModbusRtuClient` |
| RTU over TCP | `TcpClientTransport` | `ModbusRtuClient` |
| Modbus TCP | `TcpClientTransport` | `ModbusTcpClient` |

同一个传输对象可以给多个客户端共用。客户端不拥有连接，`Dispose` 只退订协议层事件。

## 读

```csharp
using SbModbus.Protocol.Modbus.ModbusClient;

using var client = new ModbusTcpClient(transport);

BitMemory coils = await client.ReadCoilsAsync(1, 0, 16);          // FC01
BitMemory inputs = await client.ReadDiscreteInputsAsync(1, 0, 16); // FC02
ReadOnlyMemory<byte> holding = await client.ReadHoldingRegistersAsync(1, 0, 10); // FC03
ReadOnlyMemory<byte> input = await client.ReadInputRegistersAsync(1, 0, 10);    // FC04
```

线圈返回 `BitMemory`，LSB0，按位索引。寄存器返回大端原始字节，一个寄存器 2 字节，自己拼 `ushort`：

```csharp
ushort first = (ushort)((holding.Span[0] << 8) | holding.Span[1]);
```

## 写

```csharp
await client.WriteSingleCoilAsync(1, 4, true);                      // FC05
await client.WriteSingleRegisterAsync(1, 0, (ushort)0x1234);                // FC06
await client.WriteMultipleCoilsAsync(1, 0, 16, packedCoils);        // FC15
await client.WriteMultipleRegistersAsync(1, 0, data);               // FC16
```

FC15 的 `packedCoils` 是 LSB0 打包后的字节，16 个线圈占 2 字节。线圈数量、字节数、起始地址要自己对上。

`WriteMultipleRegistersAsync` 接受 `ReadOnlyMemory<byte>` 或泛型 `T`，泛型版本按 `SbBitConverter` 的默认模式编码。设备要别的字节序时，先自己编码成字节再传。

注意 `ushort` / `short` 重载的参数顺序：

```csharp
ValueTask WriteSingleRegisterAsync(int unitIdentifier, int startingAddress, ushort value,
    bool useBigEndianMode = true, CancellationToken ct = default);
```

`ct` 前面还有一个 `useBigEndianMode`。想直接传取消令牌，用命名参数：

```csharp
await client.WriteSingleRegisterAsync(1, 0, (ushort)0x1234, ct: ct);
```

位置参数写成 `(1, 0, 0x1234, ct)` 会去匹配字节重载，编译不过。`WriteMultipleRegistersAsync<T>` 同理。

## 配置

| 属性 | 默认 | 说明 |
|---|---|---|
| `RetryCount` | 3 | 总尝试次数，含首次。0 或负数按 1 处理 |
| `RetryOnCrcError` | `false` | CRC 等可重试异常时重发。协议错从不重试 |
| `ReadTimeout` | 2000 ms | 单次等待响应的上限；共享传输时也约束等锁时间，0 表示不限 |
| `WriteTimeout` | 2000 ms | 单次发送的上限 |
| `DiffSidIntervalTime` | 0 | 同一客户端轮询多个站号时的最小间隔 |

`ReadTimeout` / `WriteTimeout` 在构造客户端时从传输复制一次。构造之后再改传输的同名属性，不影响已经建好的客户端。

`RetryOnCrcError` 只对 RTU 有意义。TCP 没有 CRC，校验失败都不可重试，这个开关对它无效。

## 并发模型

一次请求-响应交换会拿传输锁。同一个传输上，无论多少个客户端、多少个线程，同一时刻只有一个请求在飞。并发调用会排队，不会交错。

这就是“协议租户”模型的边界：

- 多客户端共享一条 485 总线，靠轮询，不靠并行
- 同一个客户端多线程并发调用，也会被串行化

排队等待锁的时间算在 `ReadTimeout` 里。请求多、超时短时，后来者可能还没发出去就超时。

## 请求复用

轮询同一个地址时，`ModbusRequest` 可以建一次、反复发：

```csharp
var request = ModbusRequest.CreateReadHoldingRegisters(0, 10, slaveId: 1);

while (!ct.IsCancellationRequested)
{
    await using (var locked = await request.LockAsync(ct))
    {
        ModbusResponse response = await locked.SendAsync(client, ct);
        if (response.IsSucceed)
        {
            Consume(response.Data);
        }
    }

    await Task.Delay(100, ct);
}
```

`LockAsync` 返回句柄，同一时刻只有一个发送者。每次发送都会重新校验参数、重置响应缓冲，所以“复用”省的是对象分配，不是校验。

响应对象：

| 成员 | 含义 |
|---|---|
| `Status` | `Ready` / `Success` / `Timeout` / `Exception` 等 |
| `Data` | 数据域原始字节 |
| `ReceivedQuantity` | 从站声明的数量（寄存器数或线圈数） |
| `ReceivedByteCount` | 数据域字节数 |
| `ExceptionCode` | 从站异常码；本地错误为 255 |
| `IsSucceed` / `IsBreakdown` | 便捷判断 |

## 错误

```csharp
catch (ModbusException ex) when (ex.IsRetryable)
{
    // 链路噪声：CRC 错、帧不完整
}
catch (ModbusException ex)
{
    // 站号不在线、非法地址、设备异常响应
}
```

常见文案：

- `Not Connected`：传输没连上就发请求
- `Timeout occurred after 2000 milliseconds`：等响应超时
- `Retry more than 3 times`：重试耗尽

`ExceptionCode = 255` 表示不是从站回的异常。`RawFrame` 带原始帧十六进制，打日志时有用。

## 事件

客户端暴露协议层帧事件，不是字节流：

- `OnFrameReceived` / `OnFrameReceivedAsync`
- `OnFrameSent` / `OnFrameSentAsync`
- `OnConnectStateChanged`：共享连接时所有客户端同时收到

要抓原始字节，用传输层的 `OnDataReceived` / `OnDataSent`。

## 释放

```csharp
client.Dispose();                 // 退订事件，不断开连接
await transport.DisconnectAsync();
```

顺序反了也不会崩，但连接会多活一会儿。监听模式另有要求，见[监听](monitor.md)。

