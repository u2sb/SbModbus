# SbModbus — 使用指南

> 更新日期：2026-12-05

## 目录

- [1. 分层](#1-分层)
- [1.1 包版本一致性](#11-包版本一致性)
- [2. 传输层概念](#2-传输层概念)
- [3. 接收模型](#3-接收模型)
- [4. 客户端与传输的关系（协议租户模型）](#4-客户端与传输的关系协议租户模型)
- [5. 连接与恢复策略矩阵](#5-连接与恢复策略矩阵)
- [6. 异步与取消](#6-异步与取消)
- [7. 数据区管理](#7-数据区管理)
- [8. 帧解析](#8-帧解析)
- [9. 配置](#9-配置)
- [10. 注意事项](#10-注意事项)

---

## 1. 分层

| 层     | 命名空间                        | 职责                                                                 |
|--------|---------------------------------|----------------------------------------------------------------------|
| 传输抽象 | `SbModbus.Transports[.*]`     | `ITransport` 体系、接收环/重连/日志等基础设施；不含具体介质实现        |
| 网络传输 | `SbModbus.TcpStream[.NetCore]` | TCP / UDP / UDS 传输与 NetCore 网络引擎（含服务端会话）               |
| 串口传输 | `SbModbus.SerialPortStream`     | 串口（RS-232/485）传输与服务端                                       |
| 管道传输 | `SbModbus.PipeStream`           | 命名管道 / 匿名管道传输                                              |
| 协议层 | `SbModbus.Protocol.Modbus[.*]`  | Modbus 报文与会话（客户端、服务端、帧解析、请求-响应交换引擎）        |

依赖单向：协议层 → 传输抽象；三个传输包 → 传输抽象。字节序/位操作扩展来自 [SbBitConverter](https://www.nuget.org/packages/SbBitConverter)（`Sb.Extensions.*`，含 `BitMemory` / `AsyncLock` / `SpscRingBuffer`）。

### 1.1 包版本一致性

四个包（`SbModbus` 与三个传输包）必须使用完全相同的版本。主库通过 `InternalsVisibleTo` 把 `IReceiveSink`、`TransportReceiveLoop`、`TransportDisposeWait` 等内部类型暴露给传输包，二者是二进制耦合；而传输包对主库的 NuGet 依赖是开区间（`>=`），NuGet 不会拦截版本混用。混版本编译可以通过，运行时会以 `TypeLoadException` / `MissingMethodException` 失败。

## 2. 传输层概念

传输层把"如何与物理介质通信"（TCP 套接字、UDP、UDS、串口、管道）抽象为统一接口，上层协议只管构造/解析协议帧。

### 2.1 传输接口层次

| 接口                   | 职责         | 关键成员                                                                                                                       |
|------------------------|--------------|--------------------------------------------------------------------------------------------------------------------------------|
| `ITransportConnection` | 连接生命周期 | `Init()` / `ConnectAsync()` / `DisconnectAsync()` / `ReconnectAsync()`、`IsConnected`、`ReadTimeout`、`WriteTimeout`             |
| `ITransportIO`         | 数据收发     | `OnDataReceived` / `OnDataSent` 事件；`ReadAsync` / `WriteAsync` / `ClearReadBufferAsync`（普通调用方经 `LockedTransport` 使用）|
| `ITransport`           | 组合 + 锁    | 继承上述两者，追加 `TransportLock`、`LockAsync()`、`OpenReader()`、`ReceiveCapacity`、`BufferedBytes`、`State`                  |

核心用法：`ITransport.LockAsync()` 返回 RAII 锁结构体，`using` 块内保证读写线程安全：

```csharp
ITransport transport = ...;

using (var lt = await transport.LockAsync(ct))
{
    await lt.WriteAsync(data, ct);
    var read = await lt.ReadAsync(buffer, ct);
}
```

### 2.2 传输实现

| 实现类 | 命名空间 | 介质 |
|--------|----------|------|
| `TcpClientTransport` / `TcpSessionServer` / `TcpSessionTransport` | `SbModbus.TcpStream` | TCP |
| `UdpClientTransport` / `UdpSessionServer` / `UdpSessionTransport` | `SbModbus.TcpStream` | UDP |
| `UdsClientTransport` / `UdsTransportServer` / `UdsSessionTransport` | `SbModbus.TcpStream` | Unix Domain Socket（net462 与 netstandard2.0 为存根） |
| `SerialPortTransport` | `SbModbus.SerialPortStream` | 串口（RS-232/485） |
| `NamedPipeClientTransport` / `NamedPipeServerTransport` | `SbModbus.PipeStream` | 命名管道 |
| `AnonymousPipeTransport` | `SbModbus.PipeStream` | 匿名管道（流关闭后不可重连） |

### 2.3 传输状态（`TransportState`）

`ITransport.State` / `ITransport.OnStateChanged` 提供连接状态：

| 状态            | 含义               |
|-----------------|--------------------|
| `Disconnected`  | 未连接（初始状态） |
| `Connecting`    | 正在连接（TCP/UDP 客户端可观测） |
| `Connected`     | 已连接             |
| `Disconnecting` | 正在断开（TCP 客户端可观测） |

`OnStateChanged` 仅在状态真正变化时触发；`OnConnectStateChanged(bool)` 为兼容事件，`Connected`/`Disconnected` 时无条件发射。

## 3. 接收模型（SPSC 覆盖环 + 单主动读者）

接收是常开的：连接建立后字节始终进入传输的接收环。

> **默认 64KB**（`ReceiveCapacity`，取整到 2 的幂，未连接时可改）。写满时**覆盖最旧数据**，不阻塞接收。
> **收到数据后必须及时消费或复制**；长期不消费，后续写入会覆盖最旧数据。Modbus 最大帧 256/260 字节，64KB 余量充足。

消费方式在应用层选择，二者共用同一 `Head`，同一时刻只允许一个主动消费者：

- 主动读取：`OpenReader()` 的 `PeekAsync` / `Advance`（先看后取），或 `ReadAsync` 拷贝读；
- 事件通知：`OnDataReceived` 只通知新增区间（`RingBufferMemory` 两段视图），不推进 `Head`；旁听方需要数据时自行复制。

| 使用方                                       | 消费方式            | 说明                                   |
|----------------------------------------------|---------------------|----------------------------------------|
| `IModbusClient`（客户端）                    | 锁内 `ReadAsync`    | 交换引擎在传输锁内用 Peek/Advance 取整帧 |
| `IModbusTransportServer`（服务器）           | `PeekAsync`/`Advance` | 每会话一个读取循环，按站号路由后 `Advance` |
| Monitor（`ModbusRtuClient`）                 | 事件 + 本地 carry   | 复制新增字节增量解析，不消费主缓冲     |
| 自定义旁听                                   | 事件 + 复制         | 只读 `e.Data`，需要保留时复制          |

### 3.1 消费帧：主动读取（推荐）

```csharp
using var reader = transport.OpenReader();

while (!ct.IsCancellationRequested)
{
    var window = await reader.PeekAsync(4096, ct);   // 不移动 Head，可能短于请求
    var consumed = Route(window);                      // 返回已解析字节数；残帧返回 0
    reader.Advance(consumed);                          // 只消费已确认的字节
}
```

- 同一传输同一时刻只允许一个主动读者；重复 `OpenReader()` 抛 `InvalidOperationException`。
- `PeekAsync` 返回的窗口只保证到下一次写入提交前；跨 `await` 使用先复制。
- `Advance` 相对本次 Peek 的 `Head` 推进，超过可读长度时截断。

### 3.2 消费帧：事件 + 本地 carry

监听 / 旁听类代码订阅 `OnDataReceived`，把新增字节复制到自己的 carry 缓冲后增量解析（见 [modbus-guide.md](modbus-guide.md) 第 3 节监听模式）。

常见错误：

| 常见错误                               | 后果                                  |
|----------------------------------------|---------------------------------------|
| 把 `e.Data` 保存到字段或跨 `await`     | 数据被后续写入覆盖                    |
| 事件回调里做耗时操作                   | 顶住接收线程，拖慢所有会话            |
| 同时打开两个 `TransportReader`         | 第二个 `OpenReader()` 抛异常          |
| `PeekAsync` 后忘记 `Advance`           | 数据不消费，环写满后覆盖最旧数据      |

## 4. 客户端与传输的关系（协议租户模型）

客户端不拥有传输连接，这是本库的核心设计约束：

- 一个 `ITransport` 可被多个客户端共享（如 RS-485 总线轮询多个从站，各自用不同 `SlaveId`）；
- 客户端 `Dispose()` 不释放传输——连接生命周期由创建方管理；
- 共享连接时，每个客户端通过请求-响应配对只收到自己请求的帧，数据不串扰；
- 禁止绕过协议层直接 `Write` / `Read`，否则破坏请求-响应配对与锁纪律。

```csharp
// 一个连接、两个客户端（站号 1 / 站号 2）——共享同一 TcpClientTransport
var transport = new TcpClientTransport { RemoteAddress = IPAddress.Parse("192.168.1.101"), RemotePort = 502 };
transport.Init();
await transport.ConnectAsync(ct);

using var clientA = new ModbusTcpClient(transport) { RetryCount = 1 };
using var clientB = new ModbusTcpClient(transport) { RetryCount = 1 };

await clientA.WriteSingleRegisterAsync(1, 0, new byte[] { 0x11, 0x22 }, ct);
await clientB.WriteSingleRegisterAsync(2, 100, new byte[] { 0xAA, 0xBB }, ct);

clientA.Dispose();   // 只退订协议层事件，不影响 B 与传输
```

## 5. 连接与恢复策略矩阵

传输层只对显式 `Connect` / `Reconnect` 做单飞仲裁，**不内置后台自动重连**：

| 传输 | 断开感知 | 用户 `Disconnect` 后 | `ReconnectAsync` |
|---|---|---|---|
| `TcpClientTransport` | 内部网络状态事件（含过渡态） | 直接断开，不会自行恢复 | 经 `ReconnectGate` 单飞重连 |
| `UdpClientTransport` | 无"连接"概念 | 停止接收 | 内部先拆后连 |
| `UdsClientTransport` | 同 TCP | 同 TCP | 同 TCP |
| `SerialPortTransport` | 读写 IO 异常 → 置故障关端口 | 关闭端口；故障态拒绝写 | = `ConnectAsync`（清故障重开端口） |
| `NamedPipeClientTransport` | 读循环 EOF/异常 → 断开 | 关闭流 | 重建流并连接 |
| `NamedPipeServerTransport` | 客户端断开 → 保留管道 | 保留服务器管道 | 断开当前客户端 + 重新等待连接 |
| `AnonymousPipeTransport` | 读循环 EOF/异常 → 断开 | 关闭流 | 不支持（返回 `false`） |

连接仲裁（`BaseTransport`）：

- `ConnectAsync` / `DisconnectAsync` 是正常操作，直接执行核心，进入前作废在飞重连；
- 只有 `ReconnectAsync` 走 `ReconnectGate`：单飞，第一个调用者是 owner，其余请求等待同一结果；
- 协议层和传输层的恢复路径统一调用 `ReconnectAsync`，禁止自己先 `DisconnectAsync` 再 `ConnectAsync`；
- 重连进行中调用 `Init()` 会抛 `InvalidOperationException`。

服务端：`StopAsync()` 后即使底层传输自行重连也不再路由、不再派发 `OnSessionConnected`，需重新 `StartAsync` 恢复。`Stop` / `Dispose` 幂等。

## 6. 异步与取消

连接、收发、加锁、服务端启停全部是异步入口，**库内不提供同步重载**，全部接受 `CancellationToken`。

```csharp
transport.Init();
await transport.ConnectAsync(ct);
await transport.DisconnectAsync(ct);
```

## 7. 数据区管理

### 寄存器

```csharp
var registers = new ModbusRegisters();
using (var locked = registers.Lock())
{
    locked[0] = 0x1234;       // 写入（按本机字节序的便利索引器；通信层不经过它）
    locked[100] = 0xABCD;
}
```

### 线圈（`BitMemory` / `BitSpan` 视图，LSB0）

```csharp
var coils = new ModbusCoils();
using (var locked = coils.Lock())
{
    locked[5] = true;                 // 置 ON（索引器 = BitSpan.Set）
    bool isOn = locked[5];            // 读取
    BitSpan bits = locked.Data;       // Length = ModbusCoils.MaxCount（65536），LSB0
}
```

### 写处理器

```csharp
server.AddHandler(new ModbusRegistersWriteHandler(0, 10, args =>
{
    var newValue = args.Data[0];      // 最新值
    var oldValue = args.OldData[0];   // 修改前值
}));

server.AddHandler(new ModbusCoilsWriteHandler(0, 8, args =>
{
    bool before = args.OldData.Get(0);   // BitMemory，Length = 本次写入数量
    bool now = args.Data.Data.Get(0);
}));
```

## 8. 帧解析

```csharp
// RTU
byte[] data = [0x01, 0x03, 0x00, 0x00, 0x00, 0x01, 0x84, 0x0A];
var span = (ReadOnlySpan<byte>)data;
if (FrameParser.TryParseRtu(null!, ref span, out var msg))
    Console.WriteLine($"Unit={msg.UnitId}, FC={msg.FunctionCode}");

// TCP (MBAP)
```

- RTU 坏帧滑窗 1 字节重同步（CRC 失败只丢 1 字节重新对齐，不卡帧）；
- `FrameParser.ResyncUnknownFunctionCodes`（默认 `false`）：未知功能码按固定 6 字节解析，由服务端回 `IllegalFunction`；
- `ProtocolFrameValidation.Strict`（进程级全局，默认 `false`）：置 `true` 后帧校验失败点抛协议异常，仅用于受控调试；
- 服务器上另有零拷贝 sequence 版解析（`TryParseTcpSequence` / `TryParseRtuSequence`），由 `ModbusFrameRouter` 自动选用。

## 9. 配置

### 传输层

| 属性              | 默认值 | 说明                                       |
|-------------------|--------|--------------------------------------------|
| `ReadTimeout`     | 2000ms | 读取超时                                   |
| `WriteTimeout`    | 2000ms | 写入超时                                   |
| `ReceiveCapacity` | 64KB   | 接收环容量（取整到 2 的幂，未连接时可改） |
| `RetryCount`      | 3      | 客户端单次请求的总尝试次数（含首次）       |

### 服务端

| 属性 | 默认值 | 说明 |
|------|--------|------|
| `UnitIdentifier` | `{1}` | 服务端从站地址集合 |
| `ResponseTimeoutMs` | 5000 | 单帧响应超时（防假死客户端拖垮处理循环） |

### 客户端

| 属性 | 默认值 | 说明 |
|------|--------|------|
| `RetryCount` | 3 | 单次请求的总尝试次数（含首次，0 按 1 处理） |
| `RetryOnCrcError` | `false` | CRC 校验失败是否自动重发（串口/干扰环境建议开启） |
| `DiffSidIntervalTime` | 0ms | 不同从站号通信间隔（共享连接多站轮询） |
| `ReadTimeout` | 2000ms | 单次请求等待响应的最长时长 |

## 10. 注意事项

- `BaseModbusServer.StartAsync` 立即返回，处理循环后台执行；`StopAsync` / `Dispose` 停止。
- 传输与请求只有异步 API：`ConnectAsync` / `DisconnectAsync` / `ReconnectAsync` / `StartAsync` / `StopAsync` / `LockAsync` / `SendAsync`，不做同步桥接。
- 数据区（`ModbusCoils` / `ModbusRegisters`）反过来只有同步 `Lock()`：临界区是纯内存，句柄必须同线程释放，不要跨 await 持有。
- 客户端不拥有传输：`ModbusClient.Dispose()` 不释放 `ITransport`（见第 4 节）。
- 服务端数据区容量固定（线圈 8KB 位图 / 寄存器 128KB），索引最大 `ushort.MaxValue`。
- 所有数据读写为原始字节，不做端序转换；端序转换是应用层职责（可用 SbBitConverter 的 `ToUInt16(true)` / `WriteTo(span, mode)` 等）。
- `ModbusRegisters[index]` 按本机字节序读写，跨平台部署时注意。
- 日志：主库 `SbModbus.Utils.SbLogger` 为源生成单例，默认未初始化（`Logger` 为 `null`，即空操作）。通过 `SbLogger.Instance.Initialize(ILogger)`（Microsoft.Extensions.Logging）接入；三个传输包共享该实例。热点十六进制记录需 `SbLogger.Instance.IsDebugEnabled` / `SbLogger.Instance.IsTraceEnabled` 短路。
