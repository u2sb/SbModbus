# 快速上手

## 装包

```bash
dotnet add package SbModbus
dotnet add package SbModbus.TcpStream
```

走串口就把第二个换成 `SbModbus.SerialPortStream`。四个包的版本必须一致。

## 连接

```csharp
using System.Net;
using SbModbus.TcpStream;

var transport = new TcpClientTransport
{
    RemoteAddress = IPAddress.Parse("192.168.1.101"),
    RemotePort = 502
};

transport.Init();
if (!await transport.ConnectAsync())
{
    // 端口不通、地址错、超时都走这里，原因看日志
    throw new InvalidOperationException("连接失败");
}
```

`Init()` 必须在 `ConnectAsync()` 之前。`ConnectAsync` 返回 `ValueTask<bool>`，失败返回 `false`，不抛异常。这一点和多数网络库不一样，返回值不要丢。

串口：

```csharp
using System.IO.Ports;
using SbModbus.SerialPortStream;

var transport = new SerialPortTransport
{
    PortName = "COM3",          // Linux: /dev/ttyUSB0
    BaudRate = 9600,
    Parity = Parity.None,
    DataBits = 8,
    StopBits = StopBits.One
};

transport.Init();
if (!await transport.ConnectAsync())
{
    throw new InvalidOperationException($"打开 {transport.PortName} 失败");
}
```

波特率、校验位、停止位要和设备一致。串口被别的程序占用时同样返回 `false`。

## 第一个请求

```csharp
using SbModbus.Protocol.Modbus.ModbusClient;

using var client = new ModbusTcpClient(transport) { RetryCount = 3 };

var registers = await client.ReadHoldingRegistersAsync(unitIdentifier: 1, startingAddress: 0, count: 10);
var coils = await client.ReadCoilsAsync(1, 0, 16);
```

- `ReadHoldingRegistersAsync` 返回 `ReadOnlyMemory<byte>`，按大端原始字节排列，一个寄存器 2 字节。
- `ReadCoilsAsync` 返回 `BitMemory`，LSB0，`coils[0]` 就是第一个线圈。

写：

```csharp
await client.WriteSingleRegisterAsync(1, 0, (ushort)0x1234);
await client.WriteSingleCoilAsync(1, 4, true);
```

## 收尾

```csharp
client.Dispose();               // 只退订协议层事件
await transport.DisconnectAsync();
transport.Dispose();
```

客户端不拥有连接，`Dispose` 不会断开传输。一个传输可以给多个客户端共用，谁创建谁释放。

## 失败分支

```csharp
try
{
    var data = await client.ReadHoldingRegistersAsync(1, 0, 10);
}
catch (ModbusException ex)
{
    if (ex.ExceptionCode == (ModbusExceptionCode)255)
    {
        // 不是从站异常：超时、CRC 错、未连接
    }
    else
    {
        // 从站回了异常响应，ex.ExceptionCode 是功能码异常码
    }
}
```

`ExceptionCode = 255` 是本地错误，其余是从站返回的异常码。超时消息里带毫秒数，方便对照配置。

## 下一步

- [客户端](client.md)：三种组合、请求复用、并发
- [服务端](server.md)：站号、广播、写处理器
- [协议](protocol.md)：帧结构、CRC、功能码
- [传输](transports.md)：TCP / UDP / 串口 / 管道
- [排障](operations.md)：连不上、超时、丢帧

