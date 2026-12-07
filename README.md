# SbModbus

构造、校验、配对 Modbus 帧。介质交给传输包：以太网用 `SbModbus.TcpStream`，串口用 `SbModbus.SerialPortStream`，管道用 `SbModbus.PipeStream`。

[NuGet](https://www.nuget.org/packages/SbModbus/)　|　[快速上手](https://github.com/u2sb/SbModbus/blob/master/docs/getting-started.md)　|　[协议](https://github.com/u2sb/SbModbus/blob/master/docs/protocol.md)　|　[客户端](https://github.com/u2sb/SbModbus/blob/master/docs/client.md)　|　[服务端](https://github.com/u2sb/SbModbus/blob/master/docs/server.md)　|　[排障](https://github.com/u2sb/SbModbus/blob/master/docs/operations.md)

## 安装

```bash
dotnet add package SbModbus
dotnet add package SbModbus.TcpStream          # 以太网
dotnet add package SbModbus.SerialPortStream   # 串口
dotnet add package SbModbus.PipeStream         # 命名管道 / 匿名管道
```

主包加至少一个传输包。四个包版本必须完全一致，混版本能编译，运行时报 `TypeLoadException`。

## 第一个请求

```csharp
using System.Net;
using SbModbus.Protocol.Modbus.ModbusClient;
using SbModbus.TcpStream;

var transport = new TcpClientTransport
{
    RemoteAddress = IPAddress.Parse("192.168.1.101"),
    RemotePort = 502
};

transport.Init();                     // 必须先 Init
if (!await transport.ConnectAsync())   // 失败返回 false，不抛异常
{
    throw new InvalidOperationException("连接失败，原因见日志");
}

using var client = new ModbusTcpClient(transport) { RetryCount = 3 };

var registers = await client.ReadHoldingRegistersAsync(1, 0, 10);  // 大端原始字节
var coils = await client.ReadCoilsAsync(1, 0, 16);                 // BitMemory，LSB0
await client.WriteSingleRegisterAsync(1, 0, (ushort)0x1234);
```

## 三种组合

| 组合 | 传输 | 客户端 | 帧格式 | 校验 |
|---|---|---|---|---|
| Modbus RTU | `SerialPortTransport` | `ModbusRtuClient` | 地址 + PDU + CRC16 | CRC16 |
| RTU over TCP | `TcpClientTransport` | `ModbusRtuClient` | RTU 帧走 TCP | CRC16 |
| Modbus TCP | `TcpClientTransport` | `ModbusTcpClient` | MBAP + PDU | 无 |

不支持 Modbus ASCII。

## 功能码

| 功能码 | 客户端 | 服务端 |
|---|---|---|
| FC01 / 02 / 03 / 04 / 05 / 06 / 15 / 16 | 已实现 | 已实现 |
| FC07 / 20 / 21 / 22 / 23 / 24 | 仅枚举 | 回 `IllegalFunction` |

服务端支持广播站号 0：写功能码执行但不回帧，读功能码静默忽略。

## 包结构

| 包 | 内容 |
|---|---|
| `SbModbus` | 协议层与传输抽象：`ITransport` / `BaseTransport` / `TransportServer<T>` |
| `SbModbus.TcpStream` | TCP / UDP / UDS 传输与网络引擎，含会话服务器 |
| `SbModbus.SerialPortStream` | 串口传输与 RTU 服务端 |
| `SbModbus.PipeStream` | 命名管道 / 匿名管道 |

`SbModbus.Tool` 是调试助手（Avalonia），不随包发布。

## 目标框架

主包：`netstandard2.0` / `netstandard2.1` / `net6.0` / `net8.0` / `net10.0` / `net11.0`

传输包额外支持 `net462`。

## 性能

i5-12400、.NET 10、Release，单线程：

| 操作 | 平均耗时 | 分配 |
|---|---|---|
| 解析 8 字节 RTU 请求帧 | 85 ns | 0 |
| CRC16 计算，8 字节 | 3.4 ns | 0 |

这是纯帧处理的开销，不含 IO。复现方法见 [performance.md](https://github.com/u2sb/SbModbus/blob/master/docs/performance.md)。

## 状态

项目仍在开发中，接口可能调整，不建议直接上生产。传输层从 1.x 的 `IModbusStream` 体系换成了 `ITransport`，具体实现拆到三个传输包；客户端全部异步，同步方法已删除。

## 感谢

- [FluentModbus](https://github.com/Apollo3zehn/FluentModbus) - MIT
- [SbBitConverter](https://github.com/u2sb/SbBitConverter) - 端序转换与位视图

License: Apache-2.0

