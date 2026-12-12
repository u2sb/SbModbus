# 传输层

协议层只认 `ITransport`。具体介质在三个包里，接口一致。

## 接口

| 接口 | 职责 | 关键成员 |
|---|---|---|
| `ITransportConnection` | 连接生命周期 | `Init()`、`ConnectAsync()`、`DisconnectAsync()`、`ReconnectAsync()`、`IsConnected`、`Name` |
| `ITransportIO` | 收发 | `OnDataReceived` / `OnDataSent`、`ReadAsync` / `WriteAsync` |
| `ITransport` | 组合 + 锁 | 前两者全部，加 `LockAsync()`、`OpenReader()`、`State`、`BufferedBytes`、`OnStateChanged` |

`ConnectAsync()` 返回 `ValueTask<bool>`：

```csharp
transport.Init();
if (!await transport.ConnectAsync(ct))
{
    // 失败，不抛
}
```

`Init()` 负责校验参数、创建内部资源。必须先调，再连。

## 接收模型

传输层收到字节后写进一个环形缓冲，协议层主动去取。没有“数据到了回调里直接处理”的路径。

两种取法：

```csharp
// 1. 锁内直接读（锁句柄只实现 IDisposable，用 using）
using (var lt = await transport.LockAsync(ct))
{
    var read = await lt.ReadAsync(buffer, ct);
}

// 2. 主动读取器
using var reader = transport.OpenReader();
var window = await reader.PeekAsync(4096, ct);
var consumed = Parse(window);
reader.Advance(consumed);
```

规则：

- 同一传输同一时刻只允许一个读取者。`OpenReader` 和 `ReadAsync` 不能混用，混了抛异常。
- `PeekAsync` 返回的视图只保证到下一次写入提交之前。跨 `await` 用之前先复制。
- `PeekAsync` 在环里有半帧时会立即返回同一段窗口。解析出 0 字节后要 `WaitForDataAsync`，否则空转。
- 写满时覆盖最旧的数据。容量默认 64 KB，连接建立后不能改，改会抛异常。

协议层的交换引擎就是这么写的：锁内 `OpenReader` + `PeekAsync` + `Advance`，半帧时等新数据。

## 状态

`TransportState`：`Disconnected` → `Connecting` → `Connected` → `Disconnecting`。

`OnStateChanged` 在状态变化时触发。多客户端共享连接时，所有客户端同时收到。

## 重连

`ReconnectAsync()` 有单飞仲裁：并发调用只有一个真正执行，其余等结果。

`ConnectAsync()` / `DisconnectAsync()` 没有。它们会先作废正在进行的重连，然后直接执行。业务里要“断了自动重连”，统一走 `ReconnectAsync`，不要自己并发调 `ConnectAsync`。

## 介质

### TCP

```csharp
var transport = new TcpClientTransport
{
    RemoteAddress = IPAddress.Parse("192.168.1.101"),
    RemotePort = 502
};
transport.Init();
```

`Options`（`TcpClientTransportOptions`）可以在 `Init()` 前调整：

| 属性 | 默认 |
|---|---|
| `ConnectTimeoutMs` | 3000 |
| `WriteTimeoutMs` | 30000 |
| `IdleTimeoutMs` | 0（不检测） |
| `NoDelay` | `true` |
| `KeepAlive` | `true` |
| `KeepAliveTime` / `Interval` / `Probes` | 30 s / 10 s / 3 |
| `ReceiveCapacity` | 64 KB |
| `BufferSize` | 8192 |

### UDP

`UdpClientTransport`，属性与 TCP 类似，没有连接概念，`ConnectAsync` 只设置远端。适合广播式采集，不适合要求严格顺序的寄存器读写。

### UDS

`UdsClientTransport`，`SocketPath` 指向 socket 文件。`net462` 和 `netstandard2.0` 上是存根，构造能过，用到时抛 `PlatformNotSupportedException`。

### 串口

```csharp
var transport = new SerialPortTransport
{
    PortName = "COM3",
    BaudRate = 9600,
    Parity = Parity.None,
    DataBits = 8,
    StopBits = StopBits.One
};
```

另有 `Handshake`、`DtrEnable`、`RtsEnable`、`BreakState`。`ReadTimeout` / `WriteTimeout` 小于等于 0 表示不限。

写失败会让传输进入故障态，故障态下继续写抛 `InvalidOperationException`。

### 管道

| 类型 | 用途 |
|---|---|
| `NamedPipeClientTransport` | 连命名管道，`PipeName` 必填，`ServerName` 默认 `.` |
| `NamedPipeServerTransport` | 建命名管道服务端，`MaxServerInstances` 默认 1 |
| `AnonymousPipeTransport` | 匿名管道，`CreateServerPipe` / `CreateClientPipe` / `FromConsole` |

匿名管道流关闭后不能重连。`FromConsole()` 在标准流没重定向时抛 `InvalidOperationException`。

## 服务端

| 类型 | 说明 |
|---|---|
| `TcpTransportServer` | TCP 监听 + Modbus 帧路由 |
| `UdpTransportServer` | UDP 同上 |
| `UdsTransportServer` | UDS 同上，旧 TFM 启动即抛 |
| `SerialPortTransportServer` | 串口 + RTU 帧解析 |
| `TcpClientTransportServer` / `UdpClientTransportServer` | 作为从站主动连出去，接网关时用 |

只想管原始连接、不要 Modbus 解析时，用 `TcpSessionServer` / `UdpSessionServer`，会话以 `TcpSessionTransport` 暴露。

TCP 服务端绑定失败抛异常；串口和管道启动失败只让 `IsListening` 保持 `false`。判断方式见[服务端](server.md)。

## 参数缺失

TCP / UDP / UDS 的 `Init()` 在必填地址为空时**静默返回**，不报错。随后 `ConnectAsync()` 抛 `ArgumentNullException`。

命名管道相反，`Init()` 直接抛。

看到 `ArgumentNullException` 先检查 `RemoteAddress` / `SocketPath` / `PipeName` 有没有赋值。
