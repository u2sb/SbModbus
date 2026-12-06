# SbModbus

也许是性能最好的 Modbus 库

[Nuget](https://www.nuget.org/packages/SbModbus/)

[文档](https://www.u2sb.com/OpenSw/SbModbus/)　|　[使用指南](docs/guide.md)　|　[Modbus 指南](docs/modbus-guide.md)

## 特点

- 高性能 使用 Span / Memory / 零拷贝位视图（`BitMemory`）构建高性能 Modbus 库
- 异步优先 客户端 / 服务端 / 传输层全异步 API（`ValueTask` + `CancellationToken`），不做同步桥接
- 协议租户模型 一个传输连接可被多个客户端共享（多从站轮询），客户端不拥有连接
- 传输与协议分离 `ITransport` 三接口抽象（TCP / UDP / UDS / 串口 / 命名管道 / 匿名管道），帧边界归协议层
- 可靠的请求-响应交换 统一交换引擎：重试、写超时、按帧内声明动态定长、校验后才消费、CRC 可选重发
- 完整服务端 有界帧队列、响应超时保护、广播站号、写事件 handler、TCP/UDP/UDS 多会话
- 监听模式 仅 `ModbusRtuClient` 提供多主站旁听（回调 + Channel 双消费方式）
- 依托 [SbBitConverter](https://www.nuget.org/packages/SbBitConverter)（DCBA/ABCD/BADC/CDAB 四种端序、`BitMemory` / `AsyncLock` / SPSC 环）

## 包结构

| 包 | 内容 |
|----|------|
| `SbModbus` | 协议层与传输抽象（`ITransport` / `BaseTransport` / `TransportServer<T>`），不含具体介质 |
| `SbModbus.TcpStream` | TCP / UDP / UDS 传输与 NetCore 网络引擎 |
| `SbModbus.SerialPortStream` | 串口（RS-232/485）传输与服务端 |
| `SbModbus.PipeStream` | 命名管道 / 匿名管道传输 |

三个传输包共享主库的 `SbModbus.Utils.SbLogger` 日志单例。

## 三种客户端组合

| 组合 | 传输 | 客户端 | 帧格式 | 校验 |
|------|------|--------|--------|------|
| ModbusRTU | `SerialPortTransport` | `ModbusRtuClient` | RTU（地址+FC+数据+CRC16） | CRC16 |
| ModbusRtuOverTCP | `TcpClientTransport` | `ModbusRtuClient` | RTU 帧经 TCP 承载 | CRC16 |
| ModbusTCP | `TcpClientTransport` | `ModbusTcpClient` | MBAP 头 + PDU | 无 |

```csharp
var transport = new TcpClientTransport
{
    RemoteAddress = IPAddress.Parse("192.168.1.101"),
    RemotePort = 502
};
transport.Init();
await transport.ConnectAsync(ct);

using var client = new ModbusTcpClient(transport) { RetryCount = 3 };

var registers = await client.ReadHoldingRegistersAsync(1, 0, 10, ct);   // ReadOnlyMemory<byte>，大端原始字节
var coils = await client.ReadCoilsAsync(1, 0, 16, ct);                   // BitMemory 零拷贝位视图（LSB0）
await client.WriteSingleRegisterAsync(1, 0, 0x1234, ct);
```

更多用法（`ModbusRequest` 复用轮询、服务端、监听模式）见 [docs/modbus-guide.md](docs/modbus-guide.md)。

## 目标框架

netstandard2.0 / netstandard2.1 / net6.0 / net8.0 / net10.0 / net11.0

传输实现包（`SbModbus.TcpStream` / `SbModbus.SerialPortStream` / `SbModbus.PipeStream`）额外支持 net462。

## 2.0 破坏性变更（相对 1.x）

- 传输层完全重写：`IModbusStream` / `ModbusStream` 体系被 `ITransport` / `BaseTransport` 取代（`SbModbus.Transports.*` 命名空间）；主库只保留传输抽象，具体实现拆分为 `SbModbus.TcpStream`（TCP/UDP/UDS）、`SbModbus.SerialPortStream`、`SbModbus.PipeStream` 三个包；
- 客户端全异步：同步方法与 `ModbusRtuClientAsync` / `ModbusTcpClientAsync` 独立类删除（partial 合并）；线圈/离散输入读返回 `BitMemory`；构造参数为 `ITransport`；
- 服务端 `StartAsync` 立即返回（后台处理循环）；`ModbusCoils.Lock()` 只有同步形态；
- TCP 不再内置自动重连，统一走 `ReconnectAsync` 单飞仲裁；
- 默认接收环 4KB（覆盖最旧语义），`ReceiveCapacity` 可调；
- 日志改为 Microsoft.Extensions.Logging（`SbModbus.Utils.SbLogger.Instance.Initialize(ILogger)`），源生成单例，默认未初始化（空操作）；
- `SbModbusException` 更名 `ModbusException`（含 `IsRetryable`）。

## 注意事项

本项目仍处于开发阶段，存在部分已知和未知 BUG，后续接口可能会有修改，不建议用于生产环境。

This project is still under development and contains some known and unknown bugs. Future interfaces may undergo changes,
so it is not recommended for use in production environments.

## 感谢

- [FluentModbus](https://github.com/Apollo3zehn/FluentModbus) - [MIT](https://github.com/Apollo3zehn/FluentModbus/blob/dev/LICENSE.md)
- [SbBitConverter](https://github.com/u2sb/SbBitConverter) - 端序转换与位视图基础件
