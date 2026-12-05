# SbModbus — Modbus 使用指南

> 更新日期：2026-12-05
> 本文档改写自 BestLib 的 modbus-guide.md（Best.Hardware 的 Modbus 部分即源于本库，现已按其设计移植回写）。
> 传输层、初始化、同步模式、数据区、帧解析、配置等通用概念见 [使用指南](guide.md)。

## 目录

- [1. ModbusClient 使用](#1-modbusclient-使用)
- [2. Modbus 服务端](#2-modbus-服务端)
- [3. 监听模式（多主站旁听，ModbusRtuClient）](#3-监听模式多主站旁听modbusrtuclient)

> 通用概念（传输层、初始化、同步模式、数据区、帧解析、配置）见 [使用指南](guide.md)。

---

## 1. ModbusClient 使用

### 1.1 三种组合总览

Modbus 客户端是协议租户：构造时传入一个传输实例，帧格式由传输 + 客户端类型共同决定。

| 组合 | 传输 | 客户端 | 帧格式 | 校验 | 适用场景 |
|----------------------|-----------------------|-------------------|---------------------------------|------------------------|--------------------------------|
| ModbusRTU | `SerialPortTransport` | `ModbusRtuClient` | RTU（地址+FC+数据+CRC16）| CRC16 | RS-232/485 串口直连从站 |
| ModbusRtuOverTCP | `TcpClientTransport` | `ModbusRtuClient` | RTU 帧经 TCP 承载（仍带 CRC16）| CRC16 | 设备仅支持 RTU，但经以太网接入 |
| ModbusTCP | `TcpClientTransport` | `ModbusTcpClient` | MBAP 头 + PDU | 无 CRC（TCP 可靠传输）| 标准以太网 Modbus 网关 / 从站 |

> 选择规则：串口 → ModbusRTU；以太网且设备按 ModbusTCP 协议 → ModbusTCP；以太网但设备报文仍是 RTU 格式 →
ModbusRtuOverTCP。

### 1.2 组合一：ModbusRTU（串口）

使用 `SerialPortTransport` 连接串口从站：

```csharp
// 1. 创建串口传输并配置
var transport = new SerialPortTransport
{
    PortName = "COM3",          // 串口号（Windows）或 /dev/ttyUSB0（Linux）
    BaudRate = 9600,
    Parity = Parity.None,
    DataBits = 8,
    StopBits = StopBits.One,
    ReadTimeout = 2000,
    WriteTimeout = 2000
};
transport.Init();
await transport.ConnectAsync();

// 2. 创建 RTU 客户端（帧自动追加/校验 CRC16）
using var client = new ModbusRtuClient(transport) { RetryCount = 3 };

// 3. 读写（FC01–FC16 全部支持）
var coils = await client.ReadCoilsAsync(1, 0, 8);                     // 读线圈 → BitMemory（Length=8，LSB0）
var firstCoil = coils.Get(0);                                        // 第 1 个线圈（首字节最低位）
var registers = await client.ReadHoldingRegistersAsync(1, 0, 10);     // 读保持寄存器
await client.WriteSingleRegisterAsync(1, 0, 0x1234);                  // 写单寄存器
await client.WriteMultipleRegistersAsync(1, 0, new byte[] { 0x12, 0x34, 0x56, 0x78 });

// 4. 释放客户端（不释放传输），断开由创建方负责
client.Dispose();
await transport.DisconnectAsync();
```

### 1.3 组合二：ModbusRtuOverTCP

RTU 帧格式经 TCP 传输——适用于设备仅支持 RTU 但从以太网接入的场景：

```csharp
// 1. 创建 TCP 传输（注意：客户端仍是 ModbusRtuClient）
var transport = new TcpClientTransport
{
    RemoteAddress = IPAddress.Parse("192.168.1.100"),
    RemotePort = 502,
    ReadTimeout = 2000,
    WriteTimeout = 2000
};
transport.Init();
await transport.ConnectAsync();

// 2. 创建 RTU 客户端（帧仍为 RTU 格式 + CRC16，只是通过 TCP 承载）
using var client = new ModbusRtuClient(transport) { RetryCount = 3 };

// 3. 读写操作与 ModbusRTU 完全一致
var data = await client.ReadHoldingRegistersAsync(1, 0, 4);
```

> 服务端对应使用 `ModbusRtuServer` + `TcpTransportServer`，见 [第 2 节](#2-modbus-服务端)。

### 1.4 组合三：ModbusTCP

标准 ModbusTCP（MBAP 帧头，无 CRC）：

```csharp
// 1. 创建 TCP 传输
var transport = new TcpClientTransport
{
    RemoteAddress = IPAddress.Parse("192.168.1.101"),
    RemotePort = 502,
    ReadTimeout = 2000,
    WriteTimeout = 2000
};
transport.Init();
await transport.ConnectAsync();

// 2. 创建 TCP 客户端
using var client = new ModbusTcpClient(transport) { RetryCount = 3 };

// 3. 读写操作（同一 IModbusClient 接口，与 RTU 用法一致）
var registers = await client.ReadHoldingRegistersAsync(1, 0, 10);
await client.WriteSingleCoilAsync(1, 5, true);
```

### 1.5 两种使用方式

无论哪种组合，ModbusClient 都支持两种使用方式：

> 选择建议：默认用方式一直接调用客户端。`ModbusRequest` 用于这些场景——同一请求对象反复复用、批量作业需要统一的结果对象而不是异常、数据要脱离返回值生命周期（缓存 / 跨线程 / UI / 日志）、需要在锁内"改站号 + 发送"成对执行。命中不了就用方式一。

1. 方式一（直接调用）：调用 `IModbusClient` 上的 `ReadXxxAsync` / `WriteXxxAsync` 方法，成功返回数据、失败抛
   `ModbusException`。
2. 方式二（ModbusRequest）：用静态工厂构造 `ModbusRequest`，经 `LockAsync()` 后 `SendAsync`，失败不抛异常，而是填充
   `ModbusResponse.Status` / `Message`，适合批量/轮询场景统一判错。

#### 方式一：直接调用客户端方法（不使用 ModbusRequest）

适合单一读写、希望用 try/catch 处理错误的场景：

```csharp
using var client = new ModbusTcpClient(transport);

try
{
    // 读 10 个保持寄存器：成功返回原始字节（大端，每寄存器 2 字节）
    var data = await client.ReadHoldingRegistersAsync(1, 0, 10);
    Console.WriteLine($"读到 {data.Length / 2} 个寄存器");

    // 写单个寄存器（ushort 重载自动按大端编码）
    await client.WriteSingleRegisterAsync(1, 0, 0x1234);

    // 写多个寄存器（原始字节流，长度必须为偶数）
    await client.WriteMultipleRegistersAsync(1, 10, new byte[] { 0xAA, 0xBB, 0xCC, 0xDD });
}
catch (ModbusException ex)
{
    // 协议错误：超时、CRC 校验失败、从站异常响应（含 ExceptionCode）
    Console.WriteLine($"Modbus 错误: {ex.Message}, 异常码={ex.ExceptionCode}");
}
```

要点：

- 方法签名：寄存器读返回 `ValueTask<ReadOnlyMemory<byte>>`；线圈 / 离散输入读返回 `ValueTask<BitMemory>`
  （`Length` = 点数、LSB0 位图，原始字节见 `.Memory` / `.Span`）。两者都可直接 `await`（无需 `.AsTask()`）；
- 返回的字节是原始数据（寄存器为大端字节流），端序转换是应用层职责；
- 写单寄存器 / 写单线圈提供了 `ushort` / `short` / `bool` 便捷重载，自动编码。

#### 方式二：使用 ModbusRequest

适合轮询、多站号批量操作、需要统一响应状态对象的场景：

```csharp
// 1. 用静态工厂构造请求（构造时即校验参数）
var readReq = ModbusRequest.CreateReadHoldingRegisters(0, 10, slaveId: 1);   // FC03
var writeReq = ModbusRequest.CreateWriteSingleRegister(0, 0x1234, slaveId: 1); // FC06
var coilsReq = ModbusRequest.CreateReadCoils(0, 8, slaveId: 2);                // FC01

// 2. 加锁后发送
await using (var locked = await readReq.LockAsync())
{
    var response = await locked.SendAsync(client);   // 返回 ModbusResponse

    if (response.IsSucceed)
    {
        var data = response.Data;              // 原始字节（同方式一）
    }
    else
    {
        Console.WriteLine($"状态={response.Status}, 消息={response.Message}");
    }
}

// 3. 写请求同样先加锁
await using (var locked = await writeReq.LockAsync())
{
    var response = await locked.SendAsync(client);

    // 统一按状态判断：Success / Timeout / Exception
    if (response.Status == ModbusResponse.ResponseStatus.Success)
    {
        Console.WriteLine("写入成功");
    }
    else
    {
        Console.WriteLine($"失败: {response.Message}");
    }
}
```

要点：

- 静态工厂：`CreateReadHoldingRegisters` / `CreateReadInputRegisters` / `CreateReadCoils` / `CreateReadDiscreteInputs` /
  `CreateWriteSingleRegister` / `CreateWriteSingleCoil` / `CreateWriteMultipleRegisters` / `CreateWriteMultipleCoils`；
- 构造时执行 `Validate()`（数量上限、地址溢出、数据长度校验），非法参数立即抛出；
- `LockAsync()` 返回 RAII 锁，`using` 块内保证同一请求对象线程安全（可复用同一请求对象多次发送，`Send` 前自动
  `Reset` 响应）；
- `SendAsync` 内部捕获所有异常并填充 `ModbusResponse`：
  - `Status` = `Success` / `Timeout` / `Exception`（`Ready` / `Requesting` 为内部状态）；
  - `Message` = 错误描述；`ExceptionCode` = 从站异常码；`Error` = 原始异常；
  - 不抛异常——适合在轮询循环里统一判 `IsSucceed`，避免 try/catch 泛滥。

#### 请求复用（高效轮询）

`ModbusRequest` 是可复用的：`SendAsync` 发送前会自动 `Reset()` 响应对象，同一请求实例可反复发送。轮询场景下
不要每次 new 请求，直接复用更高效（省去重复构造与参数校验）。

场景一：轮询固定寄存器（地址/数量不变）——复用同一个请求对象：

```csharp
// 构造一次：读站号 1、起始地址 0、10 个保持寄存器
var request = ModbusRequest.CreateReadHoldingRegisters(0, 10, slaveId: 1);

while (true)
{
    await using (var locked = await request.LockAsync())
    {
        var response = await locked.SendAsync(client);

        if (response.IsSucceed)
        {
            Process(response.Data);          // 同一请求对象反复发送
        }
        else
        {
            Console.WriteLine($"轮询失败: {response.Message}");
        }
    }

    await Task.Delay(pollInterval);          // 轮询间隔
}
```

场景二：轮询不同地址的固定寄存器（数量/功能码不变，只改地址）——复用请求对象，仅改 `StartingAddress`：

```csharp
// 构造一次：读保持寄存器，数量固定为 1
var request = ModbusRequest.CreateReadHoldingRegisters(0, 1, slaveId: 1);

ushort[] addresses = [0, 10, 20, 30];        // 要轮询的寄存器地址列表

foreach (var address in addresses)
{
    request.StartingAddress = address;       // 只改地址，其余字段复用

    await using (var locked = await request.LockAsync())
    {
        var response = await locked.SendAsync(client);
        Console.WriteLine($"地址 {address}: 状态={response.Status}");
    }
}
```

场景三：轮询相同地址、不同站号（同一总线上多个从站，读同一寄存器）——复用请求对象，仅改 `SlaveId`：

```csharp
// 构造一次：读保持寄存器，地址固定为 0，数量固定为 1
var request = ModbusRequest.CreateReadHoldingRegisters(0, 1, slaveId: 1);

byte[] slaveIds = [1, 2, 3, 4];              // 同一总线上的从站地址

foreach (var slaveId in slaveIds)
{
    request.SlaveId = slaveId;               // 只改站号，地址/数量复用

    await using (var locked = await request.LockAsync())
    {
        var response = await locked.SendAsync(client);
        Console.WriteLine($"从站 {slaveId}: 状态={response.Status}");
    }
}
```

场景四：多个 ModbusClient 轮询（共享连接，各客户端轮询自己的从站）——共用一个 Request

同一 `ITransport` 可被多个客户端共享（协议租户模型），各客户端轮询自己的从站。此时可以共用一个 `ModbusRequest`：
`LockAsync()` 保护"修改 `SlaveId` + 发送"的临界区，各客户端持锁期间设置自己的站号再发送，互不覆盖：

```csharp
// 一个 TCP 连接，三个客户端分别轮询站号 1/2/3
var transport = new TcpClientTransport
{
    RemoteAddress = IPAddress.Parse("192.168.1.101"),
    RemotePort = 502
};
transport.Init();
await transport.ConnectAsync();

using var client1 = new ModbusTcpClient(transport) { DiffSidIntervalTime = 50 };
using var client2 = new ModbusTcpClient(transport) { DiffSidIntervalTime = 50 };
using var client3 = new ModbusTcpClient(transport) { DiffSidIntervalTime = 50 };

// 三个客户端共用一个请求：地址/数量固定，发送前在锁内改 SlaveId
var request = ModbusRequest.CreateReadHoldingRegisters(0, 1, slaveId: 1);

async Task PollAsync(IModbusClient client, byte slaveId, string name)
{
    while (true)
    {
        await using (var locked = await request.LockAsync())
        {
            request.SlaveId = slaveId;              // 锁内修改站号（关键：与发送同临界区）

            var response = await locked.SendAsync(client);
            if (response.IsSucceed)
            {
                Console.WriteLine($"[{name}] {Convert.ToHexString(response.Data)}");
            }
        }

        await Task.Delay(100);
    }
}

// 三个轮询循环并发运行（示例：并发启动）
var task1 = PollAsync(client1, 1, "从站1");
var task2 = PollAsync(client2, 2, "从站2");
var task3 = PollAsync(client3, 3, "从站3");
await Task.WhenAll(task1, task2, task3);
```

> 提示：`IModbusClient` 方法返回 `ValueTask`，`SendAsync` 返回 `Task<ModbusResponse>`，两者都可直接 `await`。
> `DiffSidIntervalTime` 仅对共享同一传输的多个客户端有意义：切换到不同站号时自动插入间隔，
> 避免总线冲突（RTU 半双工尤其需要）。
> 共用 Request 的前提是在锁内改 `SlaveId`——`LockAsync()` 的临界区同时保护了属性修改与发送，
> 并发轮询不同从站时才不会互相覆盖。

要点：

- 复用前提是字段可写：`SlaveId` / `StartingAddress` / `Quantity` / `Data` / `FunctionCode` 都是可读写属性，按需修改；
- 每次发送前 `SendAsync` 自动 `Reset()` 响应，无需手动清空 `Response`；
- 跨线程并发使用同一请求对象时必须经 `LockAsync()` 保护（内部 `AsyncLock`，见上文示例）；
- 构造时的参数校验只执行一次，复用阶段直接发送，无额外校验开销。

#### 两种方式对比

| 维度 | 方式一：直接调用 | 方式二：ModbusRequest |
|----------|-----------------------------------|-------------------------------------------------------|
| 错误处理 | 抛 `ModbusException`（try/catch）| 填充 `ModbusResponse`（判 `Status` / `IsSucceed`）|
| 典型场景 | 单次读写、命令式操作 | 轮询、批量、多站号统一处理 |
| 响应信息 | 仅数据字节 | `Status` / `Message` / `ExceptionCode` / `Error` 全量 |
| 请求复用 | 每次重写参数 | 工厂构造一次，`Lock` 复用多次发送 |
| 推荐 | 简单交互 | 采集/轮询框架 |

> 两者底层走同一套 `IModbusClient` 方法，帧构造与校验完全一致；差异仅在错误表达方式与 调用封装。

### 1.6 线圈 / 离散输入（`BitMemory`）

`ReadCoilsAsync` / `ReadDiscreteInputsAsync` 返回 `BitMemory` 零拷贝位视图（`Sb.Extensions.System.BitMemory`）：
`Length` = 点数、位索引恒为 LSB0（第 0 点 = 首字节最低位）；原始响应位图字节用 `.Span` / `.Memory` 访问。

```csharp
// FC01：读 16 个线圈；假设从站响应位图为 { 0xCD, 0x01 }
BitMemory coils = await client.ReadCoilsAsync(1, 0, 16);
// coils.Length == 16
bool c0 = coils.Get(0);   // true   （0xCD 的 bit0 = 1）
bool c1 = coils.Get(1);   // false
bool c8 = coils.Get(8);   // true   （0x01 的 bit0 = 1）
byte raw = coils.Span[0]; // 0xCD：原始位图首字节

bool[] all = coils.ToBoolArray();   // 16 个 bool；另有 ToBitArray()
BitMemory inputs = await client.ReadDiscreteInputsAsync(1, 0, 16);   // FC02 同样返回 BitMemory

// 写多个线圈（客户端接收打包位图）；ModbusRequest.CreateWriteMultipleCoils 另支持 ReadOnlyBitSpan/BitArray
await client.WriteMultipleCoilsAsync(1, 0, 10, new byte[] { 0xCD, 0x02 });
```

> 只有 Modbus 与 Bestbus 提供线圈 / 离散输入 API；AIBUS、MB660 与天平协议没有此语义（详见 `docs/api.md` 的协议支持矩阵）。

### 1.7 ModbusRequest 与底层 API 的选择

> 默认走底层 `IModbusClient` 方法。只有命中 1.5 列出的复用 / 批量 / 延时使用 / 锁内改站号场景，才换成 `ModbusRequest`。

两条路都能完成同样的读写，差别在数据所有权：`ModbusRequest` 是便捷 / 高语义 API，请求返回时把响应数据复制成
独立缓冲区，调用方可以任意时间、任意线程使用；`IModbusClient` 的读方法直接返回零拷贝视图，性能最好，视图的生命周期
随返回值本身。

| 场景 | 推荐 API | 数据所有权 / 拷贝 |
|---|---|---|
| 便捷、可延迟/缓存、统一请求响应 | `ModbusRequest` + `ModbusResponse.Data` | `byte[]`，1 次拷贝，生命周期独立 |
| 高性能、批量、零拷贝（线圈/离散输入）| `IModbusClient.ReadCoilsAsync` / `ReadDiscreteInputsAsync` | `BitMemory` 视图，0 拷贝，随返回值有效 |
| 寄存器读 | `ModbusRequest`（`byte[]`）或底层 `ReadHoldingRegistersAsync` / `ReadInputRegistersAsync` | `byte[]` 拷贝 vs `ReadOnlyMemory<byte>` 视图 |

> “生命周期随返回值有效”指视图包装的是本次响应新分配的字节数组（不指向传输环形缓冲），只要还持有返回值就可安全读取；
> 它不会随设备数据变化自动更新，需要最新值请重新读一次。

ModbusRequest 的额外拷贝用于支持数据的延时使用：放进日志 / UI / 缓存、跨线程传递、在
`using` 锁块结束之后继续读。复制成 `byte[]` 后数据与传输缓冲区完全解耦，语义最简单。这是有意的设计取舍，不是性能缺陷。

场景 A：便捷优先——可缓存、可延时使用、统一判错（ModbusRequest）

```csharp
// 构造一次即可复用；这里以读 16 个线圈为例
var request = ModbusRequest.CreateReadCoils(0, 16, slaveId: 1);

byte[]? snapshot = null;
await using (var locked = await request.LockAsync())
{
    var response = await locked.SendAsync(client);

    if (response.IsSucceed)
    {
        snapshot = response.Data;          // byte[]：已复制，离开 using 后仍然有效
    }
    else
    {
        Console.WriteLine($"失败: {response.Status}, {response.Message}");   // 不抛异常，统一判状态
    }
}

// 之后任意时间（其它线程 / 日志 / UI / 缓存）都可安全读取
if (snapshot is not null)
{
    bool coil5 = (snapshot[0] & (1 << 5)) != 0;   // 原始位图，LSB0
}
```

场景 B：性能优先——零拷贝位视图（直接调用客户端）

```csharp
// FC01：返回 BitMemory 视图（Length = 点数，LSB0），未复制响应位图
BitMemory coils = await client.ReadCoilsAsync(1, 0, 16);

bool first = coils.Get(0);        // 第 1 个线圈
bool eighth = coils[7];           // 索引器等价 Get
byte raw = coils.Span[0];         // 原始位图首字节（视图，不拷贝）
bool[] all = coils.ToBoolArray(); // 需要成组使用时才显式分配

// FC02 离散输入同理
BitMemory inputs = await client.ReadDiscreteInputsAsync(1, 0, 16);
```

场景 C：寄存器批量采集

```csharp
// 底层：返回 ReadOnlyMemory<byte> 视图，0 拷贝（大端字节流，端序由应用层处理）
ReadOnlyMemory<byte> registers = await client.ReadHoldingRegistersAsync(1, 0, 10);

// ModbusRequest：response.Data 为复制后的 byte[]，可缓存 / 延时使用
var req = ModbusRequest.CreateReadHoldingRegisters(0, 10, slaveId: 1);
await using (var locked = await req.LockAsync())
{
    var response = await locked.SendAsync(client);
    if (response.IsSucceed)
    {
        byte[] bytes = response.Data;
    }
}
```

> 错误处理差异：底层 API 抛 `ModbusException`（超时 / CRC / 从站异常响应），适合 try/catch；`ModbusRequest`
> 不抛异常，把状态填进 `ModbusResponse`（`IsSucceed` / `Status` / `Message` / `ExceptionCode`），适合轮询循环统一判错。
> 见上文「两种方式对比」。

### 1.8 响应长度：请求给期望值，接收按帧内声明

发送时按请求数量算一个期望长度，接收时以响应帧自报的长度为准：

| 传输 | 长度来源 | 判定时机 |
|---|---|---|
| ModbusTCP | MBAP 长度字段（帧总长 = 6 + 字段值） | 读到 6 字节即可算出整帧 |
| ModbusRTU | 异常帧固定 5 字节；读功能 `3 + byteCount + 2`；写功能 echo 固定 8 字节 | 读到 2~3 字节即可判定 |

设备多返回数据时（现场串口服务器对任意数量都固定回 4 个寄存器）不会再被算进 CRC 或丢掉，而是按真实长度返回：

```csharp
var req = ModbusRequest.CreateReadHoldingRegisters(0, 1, slaveId: 1);   // 请求 1 个
await using (var locked = await req.LockAsync())
{
    var response = await locked.SendAsync(client);   // 设备回了 4 个
    // response.Quantity          = 1（请求）
    // response.ReceivedQuantity  = 4（真实）
    // response.ReceivedByteCount = 8
    // response.Data.Length       = 8
}
```

少于请求数量时抛 `ModbusException`，不会按请求长度干等到超时。

---

## 2. Modbus 服务端

### 2.1 TCP 服务端（ModbusTCP）

```csharp
// 1. 启动 TCP 传输服务器
var port = (ushort)502;
var transportServer = new TcpTransportServer(IPAddress.Any, port);
await transportServer.StartAsync();          // 纯异步，状态检测（已启动则跳过）

// 2. 创建 ModbusTCP 服务端（从站地址集合）
var server = new ModbusTcpServer { UnitIdentifier = { 1 } };
await server.StartAsync(transportServer);    // fire-and-forget，立即返回

// 3. 预置寄存器数据
using (var locked = server.HoldingRegisters.Lock())
{
    locked[0] = 0x1234;
    locked[1] = 0x5678;
}

// 4. 停止
await server.StopAsync();
await transportServer.StopAsync();
```

### 2.2 RTU 服务端（串口）

```csharp
// 串口传输服务器：预设 RTU 帧解析
var serialServer = new SerialPortTransportServer
{
    PortName = "COM3",
    BaudRate = 9600,
    Parity = Parity.None,
    DataBits = 8,
    StopBits = StopBits.One
};
await serialServer.StartAsync();

var server = new ModbusRtuServer { UnitIdentifier = { 1 } };
await server.StartAsync(serialServer);
```

### 2.3 RTU over TCP 服务端

RTU 帧格式经 TCP 传输 — 设备仅支持 RTU 但从以太网接入：

```csharp
var transportServer = new TcpTransportServer(IPAddress.Any, (ushort)502);
await transportServer.StartAsync();

var server = new ModbusRtuServer { UnitIdentifier = { 1 } };   // 服务端也是 RTU 帧
await server.StartAsync(transportServer);
```

### 2.4 线圈存储与写处理器（`BitMemory`）

```csharp
var server = new ModbusTcpServer { UnitIdentifier = { 1 } };
using (var locked = server.Coils.Lock())
{
    locked[3] = true;                       // 索引器 = BitMemory.Set
    locked.Data.Set(4, true);               // 等价写法
    BitMemory all = locked.Data;            // Length = ModbusCoils.MaxCount（65536），LSB0
}

// 线圈写事件：args.Data（锁定句柄）/ args.OldData（写入前位快照）均为 BitMemory
server.AddHandler(new ModbusCoilsWriteHandler(0, 16, args =>
{
    bool before = args.OldData.Get(3);      // Length = 16（本次写入数量）
    bool now = args.Data.Data.Get(3);
}));
```

> `LockedModbusCoils.Data` 是 `ModbusCoils` 全量 65536 位视图；离散输入存储同理：`server.DiscreteInputs.Lock()`。

---

## 3. 监听模式（多主站旁听，ModbusRtuClient）

总线上存在多个主站（上位机 / PLC）轮询从站时，本节点可只旁听、不参与（订阅主链路接收事件，协议只解析、绝不发送）。监听是
协议客户端专属能力：仅 `ModbusRtuClient` 提供（RTU 串口共享总线或 RtuOverTCP 场景）；`ModbusTcpClient` 编译期无监听
API（Modbus TCP 点对点无共享总线语义）。

### 3.1 支持矩阵

| 客户端 | 监听能力 | 消费类型 |
|-------------------|------------------------------------------------------|-----------------------------------------------------------------|
| `ModbusRtuClient` | `StartMonitor` / `StopMonitor` / `ObservedFrames` | `ModbusResponse`（请求 Status=Requesting、响应 Status=Success）|
| `ModbusTcpClient` | 编译期无监听成员 | — |

### 3.2 使用示例

```csharp
var transport = new SerialPortTransport { PortName = "COM3", BaudRate = 9600, ... };
transport.Init();
await transport.ConnectAsync();

using var client = new ModbusRtuClient(transport);

// 先注册消费方式，再 StartMonitor（避免 StartMonitor 启动后台分发线程后注册前丢帧）
// 方式一：回调（同步，逐帧，异常隔离）
client.OnRequestObserved += (_, req) => Console.WriteLine($"主站请求: 站{req.SlaveId} FC=0x{(byte)req.FunctionCode:X2}");
client.OnResponseObserved += (_, resp) => Console.WriteLine($"从站响应: 站{resp.SlaveId} 数据={Convert.ToHexString(resp.Data)}");

// 方式二：Channel（异步流式，await foreach）
_ = Task.Run(async () =>
{
    await foreach (var r in client.ObservedFrames!.ReadAllAsync())
    {
        LogFrame(r);
    }
});

// 站号过滤（对两种消费方式统一生效）
client.StationFilter = r => r.SlaveId is 1 or 2;

client.StartMonitor();                       // 启动条件检查 → 订阅主链路接收事件 → 开始监听
// ... 监听期间处理 ...
client.StopMonitor();                        // 退订接收事件、释放监听资源
```

### 3.3 设计要点与限制

- 循环解析：一次接收事件可能含多帧/半帧——在回调内把新增字节追加到本地 carry 缓冲并循环解析，残帧跨事件拼接、
  坏帧（CRC 失败）跳过不卡帧；残帧超最大帧长（256）时跳过 1 字节重新对齐（本地缓冲防爆）。
- 方向区分：RTU 帧无法单帧判定方向（请求/响应同地址同功能码），用未决请求配对表（`(站号, 功能码)` → 时间戳）+
  长度特征辅助 + TTL（默认 `PendingRequestTtlMs`=500ms）；写 echo（FC05/06/15/16）歧义场景由配对表判定。
- 配置：`StationFilter`（两种消费方式统一生效）、`PendingRequestTtlMs`、`UseLengthHint`（读请求固定 8 字节 vs 读响应可变，默认
  true）。
- 双消费方式：回调（`OnFrameObserved` / `OnRequestObserved` / `OnResponseObserved`，同步逐帧、异常隔离）与 Channel（
  `ObservedFrames`，`await foreach` 异步流式）二选一或并用；`ObservedFrames` 在 `StartMonitor` 一次性创建。
- 约束：监听订阅主链路接收事件，把新增字节复制到本地 carry 缓冲增量解析，不消费主缓冲，可与主消费者同时工作；
  不对传输做类型判断，串口转 TCP 网关同样可监听。
- 观察帧解析为协议 Response：请求方向复用字段承载（SlaveId / FC / StartingAddress / Quantity /
  Data，Status=Requesting）；响应方向 Status=Success；异常响应带 `ExceptionCode`。

