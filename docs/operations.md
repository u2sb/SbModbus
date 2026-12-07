# 配置、日志与排障

## 版本一致性

`SbModbus` 和三个传输包必须同版本。

原因不是 NuGet 依赖，而是 `InternalsVisibleTo`：主库把一批内部类型暴露给传输包，二者是二进制耦合。传输包对主库的依赖写成 `>=`，NuGet 不会拦版本混用。

混版本的典型表现：编译通过，运行时 `TypeLoadException` / `MissingMethodException`，堆栈落在传输包的初始化里。

统一版本：

```xml
<PackageReference Include="SbModbus" Version="0.9.9" />
<PackageReference Include="SbModbus.TcpStream" Version="0.9.9" />
```

或者用 `Directory.Packages.props` 集中管理。

## 配置总表

客户端：

| 属性 | 默认 | 说明 |
|---|---|---|
| `RetryCount` | 3 | 总尝试次数，含首次 |
| `RetryOnCrcError` | `false` | CRC 错是否重发，仅 RTU 有效 |
| `ReadTimeout` | 2000 ms | 等响应 + 等锁，构造时从传输复制 |
| `WriteTimeout` | 2000 ms | 单次发送，构造时从传输复制 |
| `DiffSidIntervalTime` | 0 | 同一客户端多站号轮询的最小间隔 |

传输（TCP 客户端）：

| 属性 | 默认 |
|---|---|
| `ConnectTimeoutMs` | 3000 |
| `WriteTimeoutMs` | 30000 |
| `IdleTimeoutMs` | 0 |
| `NoDelay` / `KeepAlive` | `true` / `true` |
| `ReceiveCapacity` | 64 KB |
| `BufferSize` | 8192 |

服务端：

| 属性 | 默认 | 说明 |
|---|---|---|
| `ResponseTimeoutMs` | 5000 | 单帧处理 + 写响应的上限，0 不限 |
| 帧队列容量 | 64 | 固定值，满了丢最旧 |
| `UnitIdentifier` | `{ 1 }` | 启动时快照 |

监听：

| 属性 | 默认 |
|---|---|
| `PendingRequestTtlMs` | 500 |
| `UseLengthHint` | `true` |

## 日志

默认空操作。要日志就初始化一次：

```csharp
using Microsoft.Extensions.Logging;

using var factory = LoggerFactory.Create(b => b.AddConsole());
SbLogger.Instance.Initialize(factory.CreateLogger("SbModbus"));
```

`SbLogger` 是源生成单例，三个传输包共用同一个实例。初始化晚了会丢前几条。

排障时把日志级别开到 `Debug`，能看到：

- 帧收发（十六进制）
- 重试与超时
- 队列丢弃
- 会话连接 / 断开

## 排障

### 连不上

`ConnectAsync` 返回 `false`，不抛。先看返回值，再查：

| 介质 | 检查 |
|---|---|
| TCP | 地址、端口、防火墙；`RemoteAddress` 是否赋值 |
| 串口 | 端口被占用、线接反、波特率 |
| 管道 | `PipeName`、服务端是否在监听 |
| UDS | 路径长度、权限；旧 TFM 会抛 `PlatformNotSupportedException` |

`ArgumentNullException` 通常意味着 `RemoteAddress` / `SocketPath` / `PipeName` 没赋值。这几个属性的 `Init()` 不校验，`ConnectAsync` 才炸。

### Not Connected

传输没连上就发请求。检查 `transport.IsConnected`，或者干脆每一步都判断 `ConnectAsync` 的返回值。

### 超时

超时消息会带毫秒数：

```
Timeout occurred after 2000 milliseconds
```

两种来源：

1. 真等响应超时：设备没回、站号不对、功能码不支持
2. 等传输锁超时：同一传输上的请求排队，等锁时间也算在 `ReadTimeout` 里

多客户端共用一个传输时，第 2 种很常见。要么加 `ReadTimeout`，要么减少并发客户端。

### 从站在线但不回包

查站号注册：

```csharp
server.UnitIdentifier.Add(2);
await server.StartAsync(transportServer);
```

`StartAsync` 之后再加站号无效。未注册的站号既不解析也不回异常，日志里只有 Debug 级别的丢弃记录。

### 广播写了没反应

广播（站号 0）只对写功能码生效，而且按协议不回响应。写成功但 `ReadAsync` 等不到东西是正常的。要确认结果，写完之后单独读一次。

### 偶发 CRC 错

先查物理层：终端电阻、屏蔽接地、波特率、线长、共地。软件层只能补偿：

```csharp
var client = new ModbusRtuClient(transport)
{
    RetryOnCrcError = true,
    RetryCount = 3
};
```

协议异常（`IllegalDataAddress` 等）不会因为开了这个开关而重试。

### 突发流量下客户端超时

服务端帧队列只有 64，满了丢最旧。日志里搜：

```
Modbus server frame queue full (64), dropped oldest unprocessed frame
```

有这条就说明处理不过来。查写处理器里有没有阻塞操作，或者降低轮询频率。

### 帧解析不出来

- 未知功能码默认按固定 6 字节成帧，由服务端回 `IllegalFunction`
- 设备帧不标准时，可以设 `FrameParser.ResyncUnknownFunctionCodes = true`，未知功能码逐字节滑窗
- 这是进程级静态开关，影响所有客户端

### 混版本

见上面的版本一致性。

## 最小可用配置

```csharp
var transport = new TcpClientTransport
{
    RemoteAddress = IPAddress.Parse("192.168.1.101"),
    RemotePort = 502,
    ReadTimeout = 1000,
    WriteTimeout = 1000
};

transport.Init();
if (!await transport.ConnectAsync(ct))
{
    log.LogError("连接失败");
    return;
}

using var client = new ModbusTcpClient(transport)
{
    RetryCount = 2,
    ReadTimeout = 1000
};
```
