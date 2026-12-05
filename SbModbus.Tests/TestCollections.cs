namespace SbModbus.Tests;

/// <summary>Trait 约定（全测试工程唯一约定来源）。</summary>
/// <remarks>
///   默认 profile 只跑 <c>Unit|Protocol|Transport</c>，<c>Network</c>/<c>Live</c> 默认排除（映射见 <c>test-hardware.ps1</c>）。
///   每个测试类/方法恰好一个 Kind：Unit 纯解析、Protocol 全内存、Transport 传输、Network 真实回环、Live 真实设备；不能用 Kind 表达稳定性/优先级。
///   trait 值大小写敏感，一律使用 <c>Kinds</c> / <c>Ios</c> 常量。
///   Network 须加入 <c>NetworkSerial</c> 并用 <see cref="LoopbackServerFixture" />；IO 可选：Socket/Pipe/File/Serial/Memory。
/// </remarks>
internal static class TestTraits
{
  /// <summary>Kind trait 名称（值见 <see cref="Kinds" />）。</summary>
  public const string Kind = "Kind";

  /// <summary>IO trait 名称（值见 <see cref="Ios" />）。</summary>
  public const string IoKind = "IO";

  /// <summary>Kind trait 的合法值（分层；决定 profile）。</summary>
  public static class Kinds
  {
    /// <summary>纯解析/编码/CRC/映射/状态机；无 IO、无传输。</summary>
    public const string Unit = "Unit";

    /// <summary>协议端到端但全内存（LinkTransport / ScriptedTransport / Fake*）。</summary>
    public const string Protocol = "Protocol";

    /// <summary>传输生命周期/成帧/接收事件；尽量内存或临时目录。</summary>
    public const string Transport = "Transport";

    /// <summary>真实 TCP/UDP/UDS 回环；必须串行 + LoopbackServerFixture。</summary>
    public const string Network = "Network";

    /// <summary>真实设备/串口/外部进程；默认排除（BEST_HW_LIVE=1 才跑）。</summary>
    public const string Live = "Live";
  }

  /// <summary>IO trait 的合法值（资源类型；可多选）。</summary>
  public static class Ios
  {
    /// <summary>TCP/UDP/UDS socket（真实内核网络栈）。</summary>
    public const string Socket = "Socket";

    /// <summary>命名管道 / 匿名管道。</summary>
    public const string Pipe = "Pipe";

    /// <summary>文件 / 目录 / 内存映射文件 / 临时目录。</summary>
    public const string File = "File";

    /// <summary>串口（真实串口或用 FakeSerialIo 模拟）。</summary>
    public const string Serial = "Serial";

    /// <summary>纯内存（MemoryStream / LinkTransport / 内存环形缓冲）。</summary>
    public const string Memory = "Memory";
  }
}

/// <summary>Modbus 集成测试集合（保留兼容：现有测试类仍引用它）。</summary>
/// <remarks>调用点已使用 <see cref="LoopbackServerFixture" /> 或 in-process 传输，集合仍保持 <c>DisableParallelization = true</c> 作为真实回环/串行测试的保守默认。新写的真实网络测试请用 <see cref="NetworkSerialCollection" />。</remarks>
[CollectionDefinition("ModbusIntegration", DisableParallelization = true)]
public class ModbusIntegrationCollection
{
  /// <summary>集合名常量（供 <c>[Collection(...)]</c> 使用，避免字符串手写错误）。</summary>
  public const string Name = "ModbusIntegration";
}

/// <summary>真实网络集合：<c>DisableParallelization = true</c>。</summary>
/// <remarks>
/// 集合独占执行，用于消除端口争用、读循环与 Dispose 竞态。
/// 测试类须打 Kind=Network 与 IO=Socket，用 <see cref="LoopbackServerFixture" /> 绑定端口 0；同协议同路径保留 1–3 个冒烟，其余覆盖放到 Protocol 层。
/// </remarks>
[CollectionDefinition("NetworkSerial", DisableParallelization = true)]
public class NetworkSerialCollection
{
  /// <summary>集合名常量。</summary>
  public const string Name = "NetworkSerial";
}

/// <summary>传输/IO 串行集合：<c>DisableParallelization = true</c>。</summary>
/// <remarks>用于触碰进程级共享状态的传输测试：串口 Fake、命名/匿名管道、文件/内存映射临时目录、全局静态状态（<c>SbLogger</c>/<c>BestZio</c>/<c>BestThreading</c>），以及“后台读循环 + Dispose”竞态类测试。能确定性并行的内存传输测试不需要本集合。</remarks>
[CollectionDefinition("TransportSerial", DisableParallelization = true)]
public class TransportSerialCollection
{
  /// <summary>集合名常量。</summary>
  public const string Name = "TransportSerial";
}

/// <summary>真实设备（Live）集合：<c>DisableParallelization = true</c>。</summary>
/// <remarks>只在 <c>BEST_HW_LIVE=1</c>（<c>test-hardware.ps1 -Profile live</c>）时真正执行；默认由 <c>[LiveFact]</c>/<c>[LiveTheory]</c> 在发现时 Skip。串行是为了独占真实设备。</remarks>
[CollectionDefinition("LiveSerial", DisableParallelization = true)]
public class LiveSerialCollection
{
  /// <summary>集合名常量。</summary>
  public const string Name = "LiveSerial";
}
