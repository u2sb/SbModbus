# 服务端

服务端由两个对象拼起来：协议服务器负责解析请求、读写数据区；传输服务器负责监听或打开介质、收帧、按站号路由。

Tcp:

```csharp
using System.Net;
using SbModbus.Protocol.Modbus.ModbusServer;
using SbModbus.TcpStream;

var transportServer = new TcpTransportServer(502);   // 监听所有地址
await transportServer.StartAsync();                   // 绑定失败会抛异常

var server = new ModbusTcpServer();
server.UnitIdentifier.Add(2);                         // 默认只有站号 1

using (var regs = server.HoldingRegisters.Lock())
{
    regs[0] = 100;
    regs[1] = 200;
}

using (var coils = server.Coils.Lock())
{
    coils[0] = true;
}

await server.StartAsync(transportServer);
```

串口把传输服务器换掉：

```csharp
var serial = new SerialPortTransport { PortName = "COM3", BaudRate = 9600 };
var transportServer = new SerialPortTransportServer(serial);
await transportServer.StartAsync();

var server = new ModbusRtuServer();
await server.StartAsync(transportServer);
```

## 站号必须在启动前配好

`UnitIdentifier` 是一个 `SortedSet<byte>`，`StartAsync` 时一次性注册给传输服务器。启动后再加站号不会生效，设备发来的该站号帧会被静默丢弃，也不回异常码。

```csharp
server.UnitIdentifier.Add(1);
server.UnitIdentifier.Add(2);

await server.StartAsync(transportServer);   // 之后不要再改
```

广播地址 0 由内部自动注册，不用手工加。

## 广播

站号 0 是广播：

- 写功能码：执行写入，不回响应帧
- 读功能码：静默忽略

这是协议规定，不是 bug。看到“写成功但没有响应”时先确认站号是不是 0。

## 数据区

| 属性 | 类型 | 地址范围 |
|---|---|---|
| `Coils` | `ModbusCoils` | 0..65535 位 |
| `DiscreteInputs` | `ModbusCoils` | 0..65535 位 |
| `HoldingRegisters` | `ModbusRegisters` | 0..65535 字 |
| `InputRegisters` | `ModbusRegisters` | 0..65535 字 |

四个数据区都是 `Lock()` + 索引器访问，和请求处理共用一把锁。业务线程改数据时要拿锁，否则可能读到半边写入的值。

## 写处理器

需要在写入时做副作用（联动设备、记历史），挂写处理器：

```csharp
server.AddHandler(new ModbusRegistersWriteHandler(0, 10, args =>
{
    // args.Data 是锁内的数据区视图，args.OldData 是写入前的字节
    Console.WriteLine($"新值 {args.Data[0]}，旧值 {args.OldData[0]:X2}");
}));
```

处理器在请求处理线程上同步执行，不要在里做长耗时操作。参数 `Start` / `Count` 表示关心的地址区间。

线圈用 `ModbusCoilsWriteHandler`，参数里的 `OldData` 是 `BitMemory`。

## 帧队列

服务端只有一个处理循环，前面挂一个有界队列，容量 64 帧。队列满时丢最旧的未处理帧，并记一条 Warning。

突发流量下客户端看到的是超时，不会看到队列错误。看日志里的 `frame queue full` 才能确认是这里丢的。

## 响应超时

`ResponseTimeoutMs` 默认 5000。单帧处理加写响应超过这个时间，就丢弃该响应继续处理下一帧。防的是对端假死（比如 TCP 零窗口）拖住整个服务。

```csharp
var server = new ModbusTcpServer { ResponseTimeoutMs = 2000 };
```

0 表示不超时。队列 + 超时两道保护都不能少：前者防内存涨，后者防一个会话卡死全部。

## 启停

```csharp
await server.StopAsync();
server.Dispose();

await transportServer.StopAsync();
transportServer.Dispose();
```

`StartAsync` 立刻返回，处理循环在后台跑。`IsRunning` 表示协议服务器是否在跑，`IsListening` 看传输服务器。

两种启动失败的语义不一样：

- TCP 绑定失败：`transportServer.StartAsync()` 抛异常
- 串口 / 管道：失败只让 `IsListening` 保持 `false`，不抛

所以串口服务端启动后要自己检查一次 `IsListening`，别只看有没有异常。

## 会话

`Sessions` 是当前活跃会话的快照。TCP / UDP 每个连接一个会话，串口和管道只有一个。

```csharp
transportServer.OnSessionConnected += t => Console.WriteLine($"新会话 {t.Name}");
transportServer.OnSessionDisconnected += t => Console.WriteLine($"断开 {t.Name}");
```

会话断开时，属于它的半帧会被丢弃；已入队的完整帧照常处理。

## 释放顺序

先停协议服务器，再停传输服务器。反过来会让协议层在传输已经关闭后尝试写响应，日志里会出现一堆写失败。

传输服务器的 `Dispose` 会连它持有的传输一起释放。传输如果要复用，只调 `StopAsync`，最后自己释放传输。
