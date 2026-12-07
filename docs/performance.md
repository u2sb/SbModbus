# 性能

Modbus 的耗时大头在链路，不在帧处理。这里量的是纯协议开销，不含 IO。

## 测试环境

| 项 | 值 |
|---|---|
| CPU | 12th Gen Intel Core i5-12400 |
| 系统 | Windows 10.0.26300 x64 |
| 运行时 | .NET 10.0.15，x64 |
| GC | Workstation |
| 配置 | Release，单线程 |

## 方法

1M / 10M 次循环，预热 10%，正式测 5 轮取中位数。耗时用 `Stopwatch`，分配用 `GC.GetAllocatedBytesForCurrentThread()`。每轮前 `GC.Collect()`。

## 结果

| 操作 | 次数 | 平均耗时 | 分配 |
|---|---|---|---|
| `FrameParser.TryParseRtu`，8 字节请求帧 | 100 万 | 85 ns | 0 |
| `ModbusCrc16.CalculateCrc16`，8 字节 | 1000 万 | 3.4 ns | 0 |

被测帧：

```
01 03 00 00 00 01 84 0A
```

站号 1、FC03、起始 0、数量 1、CRC `84 0A`。

解析不分配，因为 `ModbusFrameMessage` 是 `struct`，数据域用 `ReadOnlyMemory<byte>` 引用原缓冲。CRC 是查表 + 切片，8 字节走一次循环。

## 和链路比

9600 波特率、8N1，一个字节 10 位，约 1.04 ms。8 字节帧光传输就 8 ms 以上，85 ns 的解析开销可以忽略。

百兆以太网一次请求-响应的往返通常在 0.1–1 ms，帧处理同样不是瓶颈。

所以优化方向不是解析器，是：

- 减少轮询次数、合并读取（一次读 125 个寄存器，别拆成 10 次）
- 提高波特率
- 缩短 `ReadTimeout`，让失败快速暴露
- 避免同一传输上堆太多客户端

## 复现

```csharp
using System.Diagnostics;
using SbModbus.Protocol.Modbus;

var frame = Convert.FromHexString("010300000001840A");

for (var i = 0; i < 100_000; i++)   // 预热
{
    ReadOnlySpan<byte> warm = frame;
    FrameParser.TryParseRtu(null!, ref warm, out _);
}

var samples = new double[5];
for (var r = 0; r < 5; r++)
{
    GC.Collect();
    var sw = Stopwatch.StartNew();
    for (var i = 0; i < 1_000_000; i++)
    {
        ReadOnlySpan<byte> span = frame;
        FrameParser.TryParseRtu(null!, ref span, out _);
    }

    sw.Stop();
    samples[r] = sw.Elapsed.TotalMilliseconds * 1_000_000 / 1_000_000;
}

Array.Sort(samples);
Console.WriteLine($"{samples[2]:F2} ns/op");
```

`session` 参数传 `null` 只用于解析，不涉及连接。实际交换里传的是会话传输。

## 没测的部分

- 真实串口 / 网络的吞吐
- 多客户端并发的锁竞争
- 服务端处理循环在满队列下的表现

这些依赖硬件和拓扑，数字不能通用。
