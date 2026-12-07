# SbModbus 文档

## 上手

- [快速上手](getting-started.md)：装包、连接、第一个请求
- [排障](operations.md)：连不上、超时、丢帧、混版本
- [性能](performance.md)：帧处理实测与瓶颈判断

## 使用

- [客户端](client.md)：三种组合、配置、并发、请求复用
- [服务端](server.md)：站号、广播、数据区、写处理器
- [监听](monitor.md)：485 总线旁听
- [传输](transports.md)：TCP / UDP / UDS / 串口 / 管道

## 参考

- [协议](protocol.md)：帧结构、CRC、功能码、数量上限
- [调试助手](tool.md)：`SbModbus.Tool` 的五个页面

## 包

| 包 | 内容 |
|---|---|
| `SbModbus` | 协议与传输抽象 |
| `SbModbus.TcpStream` | TCP / UDP / UDS |
| `SbModbus.SerialPortStream` | 串口 |
| `SbModbus.PipeStream` | 命名管道 / 匿名管道 |
