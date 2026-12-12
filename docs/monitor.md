# 监听模式

`ModbusRtuClient` 可以旁听整条 485 总线：它自己不发请求，只解析其他主站和设备之间的帧。做协议分析、抓第三方设备的通信时用。

```csharp
using var client = new ModbusRtuClient(transport);

client.OnFrameObserved += (sender, frame) =>
{
    Console.WriteLine($"{frame.SlaveId} FC{frame.FunctionCode:X2} {(frame.Status == ModbusResponse.ResponseStatus.Requesting ? "请求" : "响应")}");
};

client.StartMonitor();
```

`StartMonitor()` 没有参数。传输入口已经在构造函数里给过了。

## 两种消费方式

回调：

```csharp
client.OnRequestObserved += (s, r) => { /* 主站发出的帧 */ };
client.OnResponseObserved += (s, r) => { /* 设备回的帧 */ };
client.OnFrameObserved += (s, r) => { /* 全部 */ };
```

Channel：

```csharp
client.StartMonitor();

await foreach (var frame in client.ObservedFrames!.ReadAllAsync(ct))
{
    Console.WriteLine(Convert.ToHexString(frame.Data));
}
```

两个回调都在接收线程上同步执行，别在里面等 IO。要异步处理就写进 Channel，自己起消费者。

Channel 是无界的。长期不消费会一直涨，`StartMonitor` 之后记得配一个消费者。

## 过滤

```csharp
client.StationFilter = r => r.SlaveId is 1 or 2;
```

过滤在解析之后、入队之前执行。被过滤的帧不会进回调，也不会进 Channel。

## 方向怎么判断

总线上的字节没有方向标记，只能靠帧形态推：

- 功能码最高位：置位是异常响应
- 读功能码 + 字节数字段：像响应
- 与最近发出的请求做配对，`PendingRequestTtlMs` 内有效

`UseLengthHint`（默认 `true`）会用读功能码的长度字段辅助判断。设备行为不标准时，方向可能判错，这两个开关可以调：

| 属性 | 默认 | 作用 |
|---|---|---|
| `PendingRequestTtlMs` | 500 | 请求配对的有效期 |
| `UseLengthHint` | `true` | 用字节数字段辅助识别响应 |

## 限制

- 只有 `ModbusRtuClient` 有监听。TCP 是点对点，没有旁听的必要。
- 监听建立在“总线上有正常的请求-响应流”上。全是从站自发帧、或者帧格式不规范时，配对会失效。
- 监听不参与协议层的锁。它只读接收环，不影响正常客户端发请求。

## 停止与释放

```csharp
client.StopMonitor();
client.Dispose();
await transport.DisconnectAsync();
```

顺序很重要：`Dispose` 不会调用 `StopMonitor`。先 Dispose 再停监听，订阅会留在传输上，后台解析循环继续跑。

`StopMonitor` 会完成 `ObservedFrames`，正在 `await foreach` 的消费者正常结束。之后 `ObservedFrames` 变成 `null`，再启动一次监听会重新创建。
