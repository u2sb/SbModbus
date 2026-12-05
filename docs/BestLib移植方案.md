# SbModbus 按 BestLib 设计移植回写 — 调研与更新方案

> 日期：2026-12-05（v2，按用户反馈修订）　参考基准：`参考/BestLib`（`src/Best.Hardware` 下的 `Protocol/Modbus`、`Protocol/Bus`、`Transports` 与 `Best.Hardware.Transports` 项目）
>
> 已确认的约束：
> 1. 接受破坏性更新，完全依照 BestLib 设计思想（协议租户模型、异步 only、交换引擎、覆盖环接收模型）。
> 2. Transport 以 BestLib 为准完全重写，**不新建项目，全部在 SbModbus 主项目内**（传输层作为命名空间分区 `SbModbus.Transports.*`）。
> 3. 介质范围：**网络（TCP/UDP/UDS）+ 串口 + 管道（NamedPipe/AnonymousPipe）**；不做 File / MMF。
> 4. 默认接收缓冲从 BestLib 的 64KB 缩小到 **4KB**（如需更省可再调 1K；`ReceiveCapacity` 连接前可改）。
> 5. 端序与位操作扩展用 **SbBitConverter 0.9.0**（随包的 `Sb.Extensions.dll`）。
> 6. API 设计以 BestLib 为准。
> 7. Tools（SbModbus.Tool）本轮不动。
> 8. 目标框架：保持 5 个并增加 **net11.0** → `netstandard2.0;netstandard2.1;net6.0;net8.0;net10.0;net11.0`。
> 9. 日志：直接依赖 **Microsoft.Extensions.Logging.Abstractions**。

---

## 1. 调研结论

### 1.1 BestLib 目标架构（移植基准）

```
┌────────────────────────────────────────────────────────────┐
│ 协议层（SbModbus 主项目，命名空间 SbModbus.Protocol.*）       │
│  IModbusClient / BaseModbusClient / ModbusRtuClient(+Monitor)│
│  ModbusTcpClient / ModbusRequest / ModbusResponse           │
│  IModbusServer / BaseModbusServer / ModbusRtu/TcpServer      │
│  FrameParser(span+sequence) / ModbusFrameRouter              │
│  IModbusTransportServer / TransportServer / Tcp|Udp|Uds|     │
│  SerialPort|Pipe TransportServer 包装                         │
│  internal BusExchangeEngine（唯一请求-响应交换循环）           │
├────────────────────────────────────────────────────────────┤
│ 传输层（同项目，命名空间 SbModbus.Transports.*）               │
│  ITransport = ITransportConnection + ITransportIO + AsyncLock│
│  BaseTransport：SPSC 覆盖环(默认 4KB) + OpenReader 租约       │
│  TransportReader(Peek/Advance/WaitForData) + ReconnectGate    │
│  TcpClient/UdpClient/UdsClient/SerialPort/NamedPipe*/        │
│  AnonymousPipe Transport                                      │
│  Tcp/Udp/Uds SessionServer + SessionTransport                │
│  NetCore 网络引擎（internal，socket → 接收环）                 │
├────────────────────────────────────────────────────────────┤
│ 基础件（SbBitConverter 包 = Sb.Extensions）                   │
│  SpscRingBuffer / RingBufferWriter / RingBufferMemory        │
│  AsyncLock / BitMemory / BitSpan / ReadOnlyBitSpan           │
│  SbBitConverter 端序扩展 / PooledBufferWriter                 │
└────────────────────────────────────────────────────────────┘
```

核心设计要点（BestLib 已验证的语义，全部照搬）：

| 设计点 | 内容 |
|---|---|
| 协议租户模型 | 客户端不拥有传输：一个 `ITransport` 可被多个客户端共享，`Dispose()` 只退订事件不断开；`DiffSidIntervalTime` 是每客户端实例状态（内部 `BusTenantModel`） |
| 接收模型 | 接收常开写入 SPSC 覆盖环；**单主动读者**（`OpenReader` 租约 / `ReadAsync` 拷贝读互斥）；事件只通知新增区间（`RingBufferMemory` 两段视图）不推进 Head；默认容量 4KB（Modbus 最大帧 256/260 字节，余量充足），`ReceiveCapacity` 仅未连接时可改 |
| 交换引擎 | internal `BusExchangeEngine`：连接检查→租户等待→传输锁→重试→写超时→读路径 Peek/Advance 按帧内声明动态定长→校验后才消费→帧事件锁外派发。RTU/TCP 差异全部收敛在 `IBusExchangeHooks` |
| 响应定长 | 请求给期望长度，接收按帧内声明修正（MBAP 长度字段 / RTU byteCount / 异常帧 5 字节）；少回报协议异常，多回报真实长度 |
| 重连仲裁 | `ConnectAsync`/`DisconnectAsync` 直接执行核心并作废在飞重连；只有 `ReconnectAsync` 走 `ReconnectGate` 单飞（owner/等待者/代次作废/补偿断开）；禁止“先 Disconnect 再 Connect” |
| 客户端 API | 全异步（`ValueTask`），无同步重载；寄存器读返回 `ReadOnlyMemory<byte>`，线圈/离散输入返回 `BitMemory`（零拷贝视图，LSB0） |
| 高层 API | `ModbusRequest` 静态工厂 + `LockAsync()` RAII + `SendAsync(client)` 不抛异常、填 `ModbusResponse.Status`；响应数据复制为 `byte[]` 可缓存 |
| 服务端 | 有界帧 Channel（64，DropOldest）、`ResponseTimeoutMs` 防假死客户端、广播站号 0（只写不回）、协议数量上限兜底、`StartAsync` 立即返回（后台循环）、写事件 handler 范围重叠触发 |
| 服务器传输 | `IModbusTransportServer`（FrameParser 注入 + 站号注册路由）→ `TransportServer`（单会话包装，串口/管道走这条）/ `ModbusSessionServer`（多会话引擎，每会话一个 `TransportReceiveLoop`，TCP/UDP/UDS 走这条）；未注册站号不解析不消费 |
| 帧解析 | `FrameParser.TryParseTcp/TryParseRtu`（span 版 + 零拷贝 sequence 版）；RTU 坏帧滑窗 1 字节重同步；`ProtocolFrameValidation.Strict` 严格模式开关 |
| 监听模式 | 仅 `ModbusRtuClient`：订阅接收事件 + 本地 carry 增量解析，方向推断（未决请求配对表 + TTL + 长度特征），双消费方式（回调 + Channel） |

### 1.2 现状 SbModbus 与目标的差距

| 维度 | 现状 | 目标（BestLib） |
|---|---|---|
| 传输抽象 | `IModbusStream`（AutoReceive + 2KB FixedSizeRingBuffer 满丢最旧 + BufferLock/RingBufferSpan 解析） | `ITransport` 三接口 + 4KB 覆盖环 + Peek/Advance 主动读取 |
| 请求-响应 | 锁 + 清缓冲 + 定长读（RTU/TCP 两份重复代码）；tid 校验形同虚设 | `BusExchangeEngine` 单循环 + hooks + 动态定长 + 可重试异常分类 |
| 客户端方法签名 | `ValueTask<Memory<byte>>` | `ValueTask<ReadOnlyMemory<byte>>` / `ValueTask<BitMemory>` |
| 事件 | `OnDataReceived/OnDataSent` | `OnFrameReceived/OnFrameSent`(+Async)，事件前复制载荷 |
| 同步 API | `ModbusRequest.Send`（经 `SbThreading.Jtf` 全局后台线程） | 无同步；`SbThreading`/`SbBackgroundThread` 删除 |
| 重试 | 无 | `RetryCount` + `RetryOnCrcError`（`ModbusException.IsRetryable`） |
| 服务端 | `StartAsync` 阻塞跑循环；无界 Channel；无响应超时；Start/Stop 同步接口 | 立即返回；有界 DropOldest；`ResponseTimeoutMs`；全异步启停 |
| RTU 帧同步 | 无坏帧重同步（CRC 错消费整帧） | 滑窗 1 字节重同步 + sequence 零拷贝解析 |
| 监听模式 | 无 | `ModbusRtuClient.StartMonitor` 全套 |
| 串口 | `SerialPort.DataReceived` 直读，ReadTimeout 失效、写超时不置故障 | `SerialPortTransport`：故障置位关端口拒绝写、写超时 CTS、`ISerialPortIo` 测试缝 |
| 断线重连 | TCP 流内置指数退避自动重连 | 传输层无自动重连，`ReconnectAsync` 仲裁单飞 |
| 管道 | 无 | 新增：`NamedPipeClientTransport` / `NamedPipeServerTransport` / `AnonymousPipeTransport` |
| 基础件 | 自研 `Logger`/`RentedBuffer`(300 固定)/`Crc16`/`SbThreading` | MEL 日志 + `PooledBufferWriter`/`HwArrayPool` + `ModbusCrc16` + 仲裁工具 |

现状约 40 个公开类型 + 适配层 10 个类型全部重构；`SbModbus.SerialPortStream` / `SbModbus.TcpStream` 两个项目删除（功能并入主项目传输层命名空间）。

### 1.3 SbBitConverter 0.9.0 可覆盖面（关键结论）

包内 `Sb.Extensions.dll` 与 Best.Extensions 的 API **几乎逐成员一致**（位视图、转换、锁、环全部对齐，LSB0 约定相同），只需换命名空间：

| Best.Extensions（BestLib 用） | Sb.Extensions（直接用） |
|---|---|
| `Utils.System` 的 BitMemory/BitSpan/ReadOnlyBitSpan/BitOrder/BitSpanExtensions | `Sb.Extensions.System` 同名类型（成员全对齐） |
| `Utils.System.BestBitConverter`（`WriteTo(span, ABCD)`/`ToUInt16`/`ToByteArray(bool)`/`WithEndianness`） | `Sb.Extensions.System`（签名一致） |
| `Utils.System.Threading.AsyncLock`（含 InnerLock） | `Sb.Extensions.System.Threading.AsyncLock`（0.9.0 契约一致） |
| `Utils.System.Buffers` 的 SpscRingBuffer/RingBufferWriter/RingBufferMemory/Span/PooledBufferWriter | `Sb.Extensions.System.Buffers` 同名（0.9.0 已扁平化命名空间） |

**无需 vendor Best.Extensions**。少量需自带：
1. `Compatibility` polyfill（`ValueTaskCompat` 等）→ 只保留实际用到的几个，多数 BCL 已有；
2. `System.Threading.Lock` shim（net8 及以下）→ 现有 `Backport.System.Threading.Lock` + MSBuild alias 方案已就绪，照搬；
3. `RingBufferWriter<T>.Write(span)` 之类小扩展（若 Sb.Extensions 未提供便捷写方法，用 `GetSpan+Copy+Advance` 写一个 internal 扩展）；
4. **移植时逐个核对** `SpscRingBuffer<T>` 的成员名（`TryPeekMemory`/`AdvanceFrom`/`GetSnapshot`/`GetWindow` 等）与 0.9.0 实际 API，缺失/不同名处优先在 SbBitConverter 补小版本，其次在 SbModbus 内写适配扩展。

---

## 2. 目标结构（单项目）

### 2.1 项目与目录布局

```
SbModbus/                        （仓库根）
├─ SbModbus/                     ★ 唯一的库项目（NuGet: SbModbus 2.0.0）
│  ├─ Transports/                传输层分区（命名空间 SbModbus.Transports.*）
│  │  ├─ ITransport.cs / ITransportConnection.cs / ITransportIO.cs
│  │  ├─ TransportReader.cs / DataReceivedEventArgs.cs / ReceiveSink.cs
│  │  ├─ BaseTransport.cs / TransportBases.cs
│  │  ├─ Reconnect/ReconnectGate.cs
│  │  ├─ Buffers/SpscByteRingBuffer.cs        （DefaultCapacity = 4KB）
│  │  ├─ NetCore/…                            （BestTcpClient/BestStreamClient/BestUdp*/BestUds*/
│  │  │                                        TcpSession/UdpSession/Sessions/Lifecycle/…）
│  │  ├─ NetTransports/…                      （TcpClientTransport/UdpClientTransport/UdsClientTransport/
│  │  │                                        TcpSessionServer/UdpSessionServer/SessionTransportServer/
│  │  │                                        TransportOptions）
│  │  ├─ SerialPortTransports/…               （SerialPortTransport/SerialPortIo）
│  │  ├─ PipeTransports/…                     ★（NamedPipeClientTransport/NamedPipeServerTransport/
│  │  │                                        AnonymousPipeTransport）
│  │  └─ Utils/…                              （SbLogger(MEL)/HwArrayPool+PooledBufferWriter/
│  │                                           Checks/ModbusCrc16）
│  ├─ Transports/（Modbus 服务器包装，命名空间仍是 SbModbus.Transports.*，镜像 BestLib）
│  │  ├─ IModbusTransportServer.cs / TransportServer.cs(+Generic) / Internal/TransportReceiveLoop.cs
│  │  ├─ NetTransports/ModbusSessionServer.cs(internal)/ISessionServerFacade/TcpTransportServer/
│  │  │   TcpClientTransportServer/UdpTransportServer/UdpClientTransportServer/UdsSessionServer/
│  │  │   UdsSessionTransport/UdsTransportServer
│  │  └─ SerialPortTransports/SerialPortTransportServer.cs
│  ├─ Protocol/
│  │  ├─ Modbus/                 （FrameParser/ModbusFrameRouter/ModbusFrameMessage/Exception/…）
│  │  ├─ Modbus/ModbusClient/    （IModbusClient/Base/Rtu(+Monitor/Async)/Tcp(+Async)）
│  │  ├─ Modbus/ModbusServer/    （IModbusServer/Base/Rtu/Tcp Server、ModbusCoils/Registers）
│  │  ├─ Modbus/ModbusRequest.cs / ModbusResponse.cs / ModbusClientAndSid.cs / ModbusStreamEvents.cs
│  │  ├─ Bus/BusExchangeEngine.cs（internal 交换引擎）
│  │  └─ ProtocolFrameValidation.cs
│  └─ （删除：Transport\ 整个目录、Utils\Logger|SbThreading|SbBackgroundThread|RentedBuffer|Crc16、
│        Protocol 旧件、Services\ 旧目录）
├─ SbModbus.Tests/               （xUnit v3，按阶段重建）
├─ SbModbus.Tool/                （本轮不动，移出 slnx，后续单独迁移）
└─ SbModbus.SerialPortStream/ 、 SbModbus.TcpStream/   ★ 删除（并入主项目）
```

要点：
- **不新建项目**：传输层与协议层同属 `SbModbus` 程序集，用目录 + 命名空间分区（`SbModbus.Transports.*` / `SbModbus.Protocol.*`），文件结构仍逐文件镜像 BestLib，方便对照回移；
- BestLib 因“传输层独立成包”把 `IModbusTransportServer`/`TransportServer`/各 `*TransportServer` 放在协议项目里而命名空间不变——单项目下天然合流，目录上仍按 `Transports/`（Modbus 服务器包装）与 `Protocol/` 分开，与 BestLib 一一对应；
- 命名空间映射：`SbModbus.Services.ModbusClient` → `SbModbus.Protocol.Modbus.ModbusClient`；`SbModbus.Services.ModbusServer` → `SbModbus.Protocol.Modbus.ModbusServer`；BestLib 的 `Best.Extensions.Utils.System.*` → `Sb.Extensions.*`；
- `InternalsVisibleTo`：仅保留 `SbModbus.Tests`；
- 管道：BestLib 也没有专门的 Pipe Modbus 服务器 —— `NamedPipeServerTransport` / `NamedPipeClientTransport` / `AnonymousPipeTransport` 都是 `ITransport`，Modbus over 管道直接用通用单会话包装 `TransportServer(pipeTransport, FrameParser.TryParseRtu/TryParseTcp)`，不新增 `PipeTransportServer` 类型。

### 2.2 包依赖（项目 TFM：netstandard2.0;netstandard2.1;net6.0;net8.0;net10.0;net11.0）

`SbModbus.csproj` 合并依赖：SbBitConverter 0.9.0+、System.IO.Ports、CommunityToolkit.HighPerformance、CommunityToolkit.Diagnostics、Microsoft.Extensions.Logging.Abstractions、System.Threading.Channels 11、PolySharp + Backport.System.Threading.Lock（非 net10 兼容 TFM，沿用现有 MSBuild alias 方案）。

对照 BestLib 取舍：**不引入** ZLogger / Best.Logger / MessagePack / Zio（日志走 MEL 抽象）；`Guard` 用 CommunityToolkit.Diagnostics（BestLib 代码大量使用，保留以最小化 diff）。单项目无需 CPM（`Directory.Packages.props` 可选，不加也行）。

### 2.3 日志设计（MEL 后端）

```csharp
// SbModbus/Transports/Utils/SbLogger.cs（替代 BestLib 的 HwLogger）
public static class SbLogger
{
    public static ILogger? Logger;                        // 默认 null，全部 no-op
    public static void Initialize(ILogger? logger);
    public static bool IsDebugEnabled / IsTraceEnabled;   // 热点短路（十六进制格式化前）
    public static string ToHexString(ReadOnlySpan<byte>);
}
// internal static class ZLogExtensions：为移植代码提供同形调用点
//   logger?.ZLogDebug/ZLogInformation/ZLogWarning/ZLogError/ZLogTrace(msg) / (ex, msg)
//   内部 => Logger.Log(level, ex, msg)，避免逐行改写 BestLib 源码
```

---

## 3. 分阶段实施计划

> 每阶段验收 = 全 6 个 TFM `dotnet build` 通过 + 对应测试绿 + 可提交。阶段顺序即依赖顺序；P2+P3 可合并为一次提交。

### P0 — 工程准备（0.5 天）
- `SbModbus.csproj` 增补包依赖（Diagnostics、Logging.Abstractions、System.IO.Ports）；
- slnx：**移出** SbModbus.Tool、SbModbus.SerialPortStream、SbModbus.TcpStream（旧两项目文件夹保留至 P5 删除）；
- `InternalsVisibleTo` 收敛为仅 Tests；
- 建目录骨架 `Transports/`、`Protocol/`；
- 冒烟：写一个临时测试确认 Sb.Extensions 0.9.0 的 `SpscRingBuffer<byte>` 成员（`TryPeekMemory`/`AdvanceFrom`/`GetSnapshot`/`GetWindow`/`Head`/`Count`/`Clear`）与 `RingBufferWriter<T>.Write` 可用性 → 决定适配方式。

### P1 — 传输层（最重，~6.2k 行）
移植清单（源 → `SbModbus/Transports/`，统一改命名空间 + ZLog shim）：
- 契约：`ITransport`（含 `LockedTransport` + ns2.0 `TransportLockExtensions`）、`ITransportConnection`、`ITransportIO`、`TransportReader`、`DataReceivedEventArgs`、`ReceiveSink`(internal)；
- 基座：`BaseTransport`（**`SpscByteRingBuffer.DefaultCapacity` 改为 4KB**，其余语义不动）、`TransportBases`（ConnectedTransportBase/StreamTransportBase/TransportDisposeWait）、`ReconnectGate`(internal)；
- NetCore 引擎（全量）：`BestTcpClient/BestTcpServer/BestStreamClient/BestStreamServer/BestUdpClient/BestUdpServer/BestUdsClient/BestUdsServer`、`TcpSession/UdpSession`、`StreamConnection/StreamSessionCore/EndpointLifecycle/SocketBinder/Options/EventHelper/NetLogger/NetStandardPolyfills/TaskObservation/SocketExtensions/Enums/Events/Time`；
- 传输实现：`TcpClientTransport`、`UdpClientTransport`、`UdsClientTransport`、`TcpSessionServer`、`UdpSessionServer`、`SessionTransportServer`(internal)、`TransportOptions`、`SerialPortTransport`、`SerialPortIo`(ISerialPortIo 测试缝)；
- **管道**：`NamedPipeClientTransport`、`NamedPipeServerTransport`、`AnonymousPipeTransport`（均为 `ITransport`；NamedPipe 走 `StreamTransportBase` 读循环，AnonymousPipe 同理且不可重连——BestLib 语义照搬）；
- Utils：`SbLogger`（MEL 版 HwLogger）+ `ZLogExtensions`、`HwArrayPool`+`PooledBufferWriter`(internal)、`Checks/ModbusCrc16`（含 `WriteCrc16` 扩展）；
- 自写适配：`RingBufferWriter` 写扩展、最小 `Compatibility`（`ValueTaskCompat` 等）。
- **不移植**：`FileTransports/*`（含 FileMailbox/MMF）、`Configuration/TransportConfig|TransportFactory`、`Utils/Checks/BestbusCrc32|Mb660Checksum`。

测试（自 BestLib 移植改命名空间）：`FakeSerialIo`、`SerialPortTransportTests`、`ReconnectGateTests`、`TransportBasesTests`、`TransportReaderWaitTests`、`TransportStateEventTests`、`ReceiveAlwaysOnTests`、`StreamTransportLifecycleTests`、`TransportDisposeRaceTests`、`TransportEventRoutingTests`、`NetTransportCancellationTests`、`UdpClientTransportAsyncTests`、`NamedPipeReconnectRobustnessTests`（UDS 相关测试加 Unix 平台标记；NamedPipe 测试 Windows 优先）。

### P2 — 协议层公共件（~1.5k 行）
- `ModbusFrameMessage`（含 `TryParseFrameDelegate`/`TryParseSequenceFrameDelegate`）、`ModbusFunctionCode`、`ModbusExceptionCode`；
- `ModbusException`（含 `IsRetryable`、`Throw` 工厂、文件尾部 `ModbusErrorMessages` 常量）——替代旧 `SbModbusException`/`ErrorMessages`/`SbModbusThrow`；
- `ProtocolFrameValidation`；`Bus/BusExchangeEngine.cs`（internal）；
- `FrameParser`（span + sequence + `GetSequenceParser`）、`ModbusFrameRouter`。
- 测试：`FrameParserSequenceTests`、`GoldenFrameTests`(+`GoldenFrames`)。

### P3 — Modbus 客户端（~2.1k 行）
- `IModbusClient`、`BaseModbusClient`（租户模型/事件/Guard/便捷重载）、`ModbusClientAndSid`、`ModbusStreamEvents`（委托）、`ModbusObservedHandler`；
- `ModbusRtuClient`（partial×3：帧构造校验 / FC 实现+`RtuExchangeHooks` / Monitor 监听全套）、`ModbusTcpClient`（partial×2 + `TcpExchangeHooks`）；
- `ModbusRequest`（静态工厂/Validate/LockAsync）、`ModbusResponse`（`ReceivedByteCount`/`ReceivedQuantity`）。
- 测试：`ModbusRtuEngineMigrationTests`、`ModbusTcpEngineMigrationTests`、`ModbusDynamicResponseLengthTests`、`ModbusDiffSidIntervalTests`、`ModbusEventDispatchTests`、`ModbusTidGoldenFrameTests`、`ModbusRtuResponseFramingTests`、`ModbusNetworkSmokeTests`；旧 `ModbusTcpE2ETests` 以新 API 重写为 TCP 回环版。

### P4 — Modbus 服务端 + 传输服务器（~2.8k 行）
- `IModbusServer`、`BaseModbusServer`（有界 Channel DropOldest、`ResponseTimeoutMs`、广播站号 0、`StartAsync` 立即返回）、`ModbusRtuServer`、`ModbusTcpServer`、`ModbusCoils`/`ModbusRegisters`（同步 `Lock()`、写 handler）；
- `Transports/`（Modbus 服务器包装）：`IModbusTransportServer`、`TransportServer`(+Generic)、`Internal/TransportReceiveLoop`、`NetTransports/ModbusSessionServer`(internal)+`ISessionServerFacade`+`TcpTransportServer`+`TcpClientTransportServer`+`UdpTransportServer`+`UdpClientTransportServer`+`UdsSessionServer`+`UdsSessionTransport`+`UdsTransportServer`、`SerialPortTransports/SerialPortTransportServer`；
- 管道服务端 = 通用 `TransportServer(pipeTransport, …)` 组合，无新类型（P1 已备好传输）。
- 测试：`LoopbackServerFixture`/`LinkTransport`/`TestWait`/`SyncTestExtensions`/`LiveAttribute`（按需）、`TransportServerFrameParsingGateTests`、`TransportServerGenericTests`、`NetSessionTransportServerTests`、服务端读写回环 E2E（TCP / RTU-over-TCP，可加 NamedPipe 回环用例）。

### P5 — 清理、收尾（0.5~1 天）
- 删除旧文件：`SbModbus\Transport\`（IModbusStream/ModbusStream/IBuffer/RingBufferStreamBuffer/IModbusStreamServer/ModbusStreamServer/TryParseFrameDelegate）、`Utils\{Logger,SbModbusLogger,SbThreading,SbBackgroundThread,RentedBuffer,Crc16}.cs`、`Protocol\{ErrorMessages,SbModbusThrow,旧 ModbusException/ModbusFrameMessage/ModbusRequest/ModbusResponse}.cs`、`Services\` 旧目录；
- 删除项目 `SbModbus.SerialPortStream`、`SbModbus.TcpStream`（连同文件夹），更新 slnx / `build.ps1`（只 pack 一个库）；
- 文档：把 BestLib `docs/modbus-guide.md`、`guide.md` 改写为 `docs/`（命名空间/类型名替换），README 更新（破坏性变更说明）；
- 版本：**SbModbus 2.0.0**；
- 旧测试清理：`SbThreadingTests` 删除（基础件退役）、`FakeStream` 版 `FrameParserTests` 以新委托重写或并入 P2 测试。

---

## 4. 破坏性变更对照表（旧 → 新）

| 旧（1.x） | 新（2.0） |
|---|---|
| `IModbusStream` / `ModbusStream` / `LockedModbusStream` | `SbModbus.Transports.ITransport` / `BaseTransport` / `ITransport.LockedTransport` |
| `IBuffer` / `RingBufferStreamBuffer` / `BufferLock` | `SpscByteRingBuffer`（默认 4KB）+ `OpenReader()`→`TransportReader`（Peek/Advance） |
| `IModbusStreamServer` / `ModbusStreamServer<T>`（同步 Start/Stop） | `IModbusTransportServer` / `TransportServer(+<T>)`（`StartAsync`/`StopAsync`） |
| `SbTcpClientStream` | `TcpClientTransport`（无自动重连，显式 `ReconnectAsync`） |
| `SbTcpSessionStream` / `SbTcpStreamServer` | `TcpSessionTransport` / `TcpTransportServer` |
| `SbSerialPortStream` / `SbSerialPortStreamServer` | `SerialPortTransport` / `SerialPortTransportServer` |
| `SbUdpClientStream` / `SbUdpStreamServer` | `UdpClientTransport` / `UdpTransportServer` |
| `SbTcpClientStreamServer` / `SbUdpClientStreamServer` | `TcpClientTransportServer` / `UdpClientTransportServer` |
| `ModbusRtuClientAsync` / `ModbusTcpClientAsync` 独立类 | 并入 `ModbusRtuClient` / `ModbusTcpClient`（partial），**无独立 Async 类** |
| `ModbusRtuClient(IModbusStream)` 同步方法 | `ModbusRtuClient(ITransport)` 全异步 `ValueTask` API |
| 读返回 `ValueTask<Memory<byte>>` | 寄存器 `ValueTask<ReadOnlyMemory<byte>>`；线圈/离散输入 `ValueTask<BitMemory>` |
| `OnDataReceived/OnDataSent` | `OnFrameReceived/OnFrameSent`(+`Async` 事件) |
| `SbModbusException` / `SbModbusIOException` | `ModbusException`（+`ExceptionCode`/`IsRetryable`/`Throw` 工厂） |
| `ModbusRequest.Send`（同步，JTF） | 仅 `LockAsync()` + `SendAsync(client)`；响应含 `ReceivedQuantity`/`ReceivedByteCount` |
| `ModbusCoils.Lock(ct)` / `LockAsync` | `Lock()`（同步，临界区纯内存） |
| `FrameParser.TryParse*(IModbusStream, ref RingBufferSpan<byte>, …)` | `TryParse*(ITransport, ref ReadOnlySpan<byte>, …)` + sequence 重载 |
| 服务端 `StartAsync` 阻塞运行 | 立即返回（fire-and-forget 语义内置，`StopAsync`/`Dispose` 停止） |
| — | 新增：监听模式（`StartMonitor` 等）、`RetryOnCrcError`、`TransportState`/`OnStateChanged`、`ReconnectAsync`、`ProtocolFrameValidation.Strict`、`ReceiveCapacity`（默认 4KB） |
| — | 新增介质：`NamedPipeClientTransport` / `NamedPipeServerTransport` / `AnonymousPipeTransport`（Modbus over 管道用 `TransportServer` 包装） |
| 项目 `SbModbus.SerialPortStream` / `SbModbus.TcpStream` | 主项目内 `SbModbus.Transports.*` 命名空间分区（无新项目/新包） |
| `Utils`：`Logger`/`SbThreading`/`SbBackgroundThread`/`RentedBuffer`/`Crc16` | 删除；`SbLogger`(MEL) + `ModbusCrc16` + `PooledBufferWriter` |

---

## 5. 风险与注意事项

1. **Sb.Extensions API 微差**：`SpscRingBuffer<T>`/`RingBufferWriter<T>` 个别成员名可能与 Best.Extensions 不同 → P0 冒烟先行；缺口优先给 SbBitConverter 发 0.9.x 补齐（同作者包），其次库内 internal 适配扩展。
2. **`Backport.System.Threading.Lock`**：BestLib 代码使用 `EnterScope()`/`Enter()`/`Exit()`，需确认 backport 包覆盖；不行则补一个 internal `LockCompat`。
3. **netstandard2.0/2.1**：`ITransport.Lock` 默认接口方法在 ns2.0 走 `TransportLockExtensions` 扩展（BestLib 已带 `#if` 分支，照搬）；`required` 成员（`BusExchangeContext`）在旧 TFM 用 `init` + 构造函数或 PolySharp。
4. **UDS**：仅 Unix 可用；相关测试加平台特性标记，Windows CI 跳过。
5. **4KB 默认接收环**：Modbus 最大帧 256/260 字节，4KB 余量约 15 帧，配合“覆盖最旧”语义足够；需要突发大流量或旁听场景用 `ReceiveCapacity` 调大（仅未连接时可改）。管道/串口按块接收同样适用覆盖语义。
6. **管道平台语义**：`AnonymousPipeTransport` 流关闭后不可重连（`ReconnectAsync` 返回 false）、`NamedPipeServerTransport` 断开后保留管道等下一个连接（BestLib 语义照搬）；Windows 优先验证。
7. **`ModbusRegisters[index]` 按机器字节序**（BestLib 语义）：保留但在 XML 文档标注；通信层不经过索引器。
8. **接收环覆盖语义**：慢消费者会丢旧数据（`OverwrittenBytes`）——文档强调“收到即消费或复制”。
9. **服务端语义变化**：`StartAsync` 立即返回、UDP 服务器行为与旧 `SbUdpStreamServer` 不完全等价（BestLib 为“绑定端点的会话服务器”）→ 文档里写清楚，Tool 迁移时再对齐。
10. **Tool 断链**：P5 起 Tool 从 slnx 移除，主库发布 2.0.0 后 Tool 继续引用 1.x 旧包可用；等后续单独迁移（用户已拍板本轮不做）。

## 6. 工作量量级

| 阶段 | 移植源码量 | 新写/适配 | 主要工作量 |
|---|---|---|---|
| P1 | ~6.2k 行（58 文件，含管道 3 件 ~470 行） | 日志 shim、RingBuffer 适配、csproj | 最大；NetCore 引擎机械移植为主 |
| P2 | ~1.5k 行（8 文件） | 命名空间替换 | 小 |
| P3 | ~2.1k 行（11 文件） | 命名空间替换 + MEL shim 落点 | 中 |
| P4 | ~2.8k 行（16 文件） | 同上 | 中偏大 |
| P5 | — | 清理/文档/打包 | 小 |

总计移植源码约 **12.5k 行** + 测试移植/重写约 **3~4k 行**。BestLib 代码是已验证实现（含详尽 XML 注释与对应测试），以“改名照搬 + 最小适配”为原则，风险主要在 P1 的 Sb.Extensions 接口对齐与管道平台验证。
