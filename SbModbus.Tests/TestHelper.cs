namespace SbModbus.Tests;

/// <summary>测试工程公共常量与约束。</summary>
/// <remarks>
///   Trait 约定见 <see cref="TestTraits" />（Tests/TestCollections.cs）；并行/集合策略见 <c>xunit.runner.json</c>；profile 与运行命令见仓库根 <c>test-hardware.ps1</c>。
///   <para>硬约束：</para>
///   <list type="bullet">
///   <item>禁止 <c>Thread.Sleep</c>；等待统一走 <see cref="TestWait" />（默认 2s 有界）。</item>
///   <item>新代码禁止使用 <see cref="GetFreeTcpPort" />（TOCTOU：端口可能在释放后被抢占）。需要监听时用 <c>LoopbackServerFixture.StartAsync()</c>（端口 0 + 实际端口）；需要"连接被拒绝"的负向测试时用 <c>LoopbackServerFixture.CreateClosedEndpoint()</c>。</item>
///   <item>需要临时文件的测试用 <c>Path.GetTempPath()</c> 下 Guid 命名的唯一目录，并在 <see cref="IAsyncLifetime.DisposeAsync" /> / <see cref="IDisposable.Dispose" /> 中清理；清理异常记录到 <c>ITestOutputHelper</c> 后吞掉（不要让清理掩盖测试结论）。</item>
///   <item>不修改全局静态状态（<c>SbLogger</c>/<c>BestZio</c>/<c>BestThreading</c>）；必须修改时加入串行集合并用 fixture 还原。</item>
///   </list>
/// </remarks>
internal static class TestHelper
{
  /// <summary>遗留默认超时（5s）；新测试请使用 <see cref="TestWait.DefaultTimeout" />（2s）。</summary>
  public const int DefaultTimeoutMs = 5000;

  /// <summary>
  /// 遗留 API，不要在新测试中使用（TOCTOU：先绑定 0 取端口再释放，端口可能被并行测试或其它进程抢占）。
  /// <para>需要监听时用 <c>LoopbackServerFixture.StartAsync()</c>；需要"连接被拒绝"的负向测试时用 <c>LoopbackServerFixture.CreateClosedEndpoint()</c>。</para>
  /// <para>已标注 <see cref="ObsoleteAttribute" />：新调用会产生 CS0618，在编译零告警的验收中暴露。</para>
  /// </summary>
  /// <returns>当前空闲的回环 TCP 端口（可能被抢占，仅作兼容）。</returns>
  [Obsolete("TOCTOU：请改用 LoopbackServerFixture.StartAsync()（监听）或 LoopbackServerFixture.CreateClosedEndpoint()（连接被拒绝的负向用例）。")]
  public static ushort GetFreeTcpPort()
  {
    var endpoint = LoopbackServerFixture.CreateClosedEndpoint();
    return (ushort)endpoint.Port;
  }
}
