using System.Net.Sockets;

namespace SbModbus.Tests;

// Live（真实设备）门控

/// <summary>
///   Live 测试门控：只有环境变量 <c>BEST_HW_LIVE=1</c> 时才真正执行，否则在发现期 Skip。
/// </summary>
/// <remarks>
/// xunit v2.9.3 不支持运行时动态跳过：<see cref="Xunit.Sdk.SkipException" /> 仅 v3 生效，<c>Assert.Skip</c> 在 2.9.3 中不存在，v2 中抛出会被当成普通失败。因此统一在发现期设置 <see cref="FactAttribute.Skip" />。开启方式：<c>$env:BEST_HW_LIVE=1; ./test-hardware.ps1 -Profile live</c>。
/// </remarks>
internal static class LiveGate
{
  /// <summary>启用 Live 测试的环境变量名。</summary>
  public const string EnvironmentVariable = "BEST_HW_LIVE";

  /// <summary>默认 Skip 原因（会原样写入 TRX 的 notExecuted 原因）。</summary>
  public const string SkipReason =
    "需要 BEST_HW_LIVE=1（真实设备/串口/外部进程测试默认排除；开启：$env:BEST_HW_LIVE=1; ./test-hardware.ps1 -Profile live）";

  /// <summary><c>BEST_HW_LIVE=1</c> 时返回 <see langword="true" />。</summary>
  public static bool IsEnabled =>
    string.Equals(Environment.GetEnvironmentVariable(EnvironmentVariable), "1", StringComparison.Ordinal);

  /// <summary>当前应使用的 Skip 原因；启用时为空串。</summary>
  public static string SkipReasonOrEmpty => IsEnabled ? string.Empty : SkipReason;
}

/// <summary>Live 场景的 <see cref="FactAttribute" />：未设置 <c>BEST_HW_LIVE=1</c> 时发现期 Skip。</summary>
/// <remarks>
/// 用法：类上打 <c>[Trait(TestTraits.Kind, TestTraits.Kinds.Live)]</c> 并加入 <c>LiveSerial</c> 集合；方法上把 <c>[Fact]</c> 换成 <c>[LiveFact]</c>。
/// </remarks>
public sealed class LiveFactAttribute : FactAttribute
{
  /// <summary>未启用 Live 时设置 <see cref="FactAttribute.Skip" />（发现期生效）。</summary>
  public LiveFactAttribute()
  {
    if (!LiveGate.IsEnabled)
    {
      Skip = LiveGate.SkipReason;
    }
  }
}

/// <summary>Live 版的 <see cref="TheoryAttribute" />：语义与 <see cref="LiveFactAttribute" /> 相同。</summary>
public sealed class LiveTheoryAttribute : TheoryAttribute
{
  /// <summary>未启用 Live 时设置 <see cref="FactAttribute.Skip" />（发现期生效）。</summary>
  public LiveTheoryAttribute()
  {
    if (!LiveGate.IsEnabled)
    {
      Skip = LiveGate.SkipReason;
    }
  }
}

// Network（真实 TCP/UDP/UDS 回环）门控

/// <summary>网络层可用性门控：判定标准是端到端接收事件成功，而不是 bind 成功。</summary>
/// <remarks>
/// 判定顺序：<c>BEST_HW_NETWORK=0</c> 显式禁用则不可用；回环 TCP bind 探针快速失败；端到端接收探针（回环夹具监听 0 端口、客户端传输连接、对端发 1 字节、以 <see cref="PushProbeTimeout" /> 有界等待事件），收到即可用。
/// 与 <see cref="LiveGate" /> 同理只能在发现期判断；探针结果进程级缓存，整体有 <see cref="PushProbeOverallTimeout" /> 兜底，异常或超时一律降级为不可用并给出原因。
/// </remarks>
internal static class NetworkGate
{
  /// <summary>禁用网络测试的环境变量名。</summary>
  public const string EnvironmentVariable = "BEST_HW_NETWORK";

  /// <summary>推送派发不可用时的固定原因文案（直接进 TRX）。</summary>
  public const string PushDispatchUnavailableReason = "传输接收事件不可用（回环连接建立并发送 1 字节后，限时内未收到 OnDataReceived）";

  /// <summary>push 探针的有界等待上限（判定阈值，≤1500ms）。</summary>
  public static readonly TimeSpan PushProbeTimeout = TimeSpan.FromMilliseconds(1500);

  /// <summary>push 探针整体兜底上限（含服务端启动/连接/发送/关闭；超时即判定不可用）。</summary>
  private static readonly TimeSpan PushProbeOverallTimeout = PushProbeTimeout + TimeSpan.FromSeconds(1);

  private static readonly Lazy<(bool Available, string Reason)> Probe =
    new(ProbeNetworkPlumbing, LazyThreadSafetyMode.ExecutionAndPublication);

  /// <summary>尝试启用网络测试；返回 <see langword="false" /> 时 <paramref name="reason" /> 给出明确原因（直接作为 <c>[NetworkFact]</c> 的 Skip 文本写进 TRX，或测试内诊断输出）。</summary>
  /// <param name="reason">不可用原因；可用时为空串。</param>
  /// <returns>是否可用。</returns>
  public static bool TryEnableNetwork(out string reason)
  {
    if (string.Equals(Environment.GetEnvironmentVariable(EnvironmentVariable), "0", StringComparison.Ordinal))
    {
      reason = "BEST_HW_NETWORK=0 已显式禁用网络测试（跳过 Kind=Network 用例）";
      return false;
    }

    var probe = Probe.Value;
    reason = probe.Available ? string.Empty : probe.Reason;
    return probe.Available;
  }

  /// <summary>当前网络测试是否可用。</summary>
  public static bool IsAvailable => TryEnableNetwork(out _);

  /// <summary>当前 Skip 原因（可用时为空串）。</summary>
  public static string SkipReason => TryEnableNetwork(out var reason) ? string.Empty : reason;

  /// <summary>网络层判定：先 bind（快速失败），再做端到端 push 探针（判定标准）。</summary>
  private static (bool Available, string Reason) ProbeNetworkPlumbing()
  {
    var bindError = ProbeLoopbackBind();

    if (bindError is not null)
    {
      return (false, $"{bindError}；如属预期可设置 BEST_HW_NETWORK=0 显式禁用");
    }

    var pushError = ProbePushDispatch();

    if (pushError is not null)
    {
      return (false, $"{PushDispatchUnavailableReason}〔探针：{pushError}〕");
    }

    return (true, string.Empty);
  }

  /// <summary>回环 bind 探针：可用返回 <see langword="null" />，否则返回失败原因。</summary>
  /// <returns>失败原因或 <see langword="null" />。</returns>
  private static string? ProbeLoopbackBind()
  {
    TcpListener? listener = null;

    try
    {
      listener = new TcpListener(IPAddress.Loopback, 0);
      listener.Start();
      return null;
    }
    catch (Exception ex)
    {
      return $"本机回环 TCP bind 失败（{ex.GetType().Name}: {ex.Message}）";
    }
    finally
    {
      try
      {
        listener?.Stop();
      }
      catch (Exception)
      {
        // 清理不抛出异常。
      }
    }
  }

  /// <summary>
  ///   端到端 push 探针的同步外壳：不在发现线程上做无界等待，整体套 <see cref="PushProbeOverallTimeout" /> 兜底。
  /// </summary>
  /// <returns>不可用原因或 <see langword="null" />。</returns>
  /// <remarks>任何异常都转成原因字符串。</remarks>
  private static string? ProbePushDispatch()
  {
    try
    {
      return Task.Run(ProbePushDispatchAsync)
        .WaitAsync(PushProbeOverallTimeout)
        .GetAwaiter()
        .GetResult();
    }
    catch (TimeoutException)
    {
      return $"push 探针整体超时（>{PushProbeOverallTimeout.TotalMilliseconds:0}ms，服务端启动/连接/关闭未在时限内完成）";
    }
    catch (Exception ex)
    {
      return $"push 探针异常（{ex.GetType().Name}: {ex.Message}）";
    }
  }

  /// <summary>
  ///   端到端接收探针：回环夹具监听 0 端口、客户端连接、发 1 字节，有界等待 <c>OnDataReceived</c>。
  /// </summary>
  /// <returns>不可用原因或 <see langword="null" />（null 表示可用）。</returns>
  private static async Task<string?> ProbePushDispatchAsync()
  {
    var dispatched = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

    await using var fixture = await LoopbackServerFixture.StartAsync().ConfigureAwait(false);

    using var transport = new TcpClientTransport
    {
      RemoteAddress = IPAddress.Loopback,
      RemotePort = (ushort)fixture.Port
    };
    transport.Init();
    transport.OnDataReceived += (_, e) =>
    {
      if (!e.Data.IsEmpty)
      {
        dispatched.TrySetResult(true);
      }
    };

    if (!await transport.ConnectAsync().ConfigureAwait(false))
    {
      return "TcpClientTransport 无法建立回环连接";
    }

    using (var peer = await fixture.AcceptClientAsync().ConfigureAwait(false))
    {
      await peer.GetStream().WriteAsync(new byte[] { 0x5A }).ConfigureAwait(false);
    }

    try
    {
      await dispatched.Task.WaitAsync(PushProbeTimeout).ConfigureAwait(false);
      return null;
    }
    catch (TimeoutException)
    {
      return $"端口 {fixture.Port}：发送 1 字节后 {PushProbeTimeout.TotalMilliseconds:0}ms 内 OnDataReceived 未触发";
    }
  }
}

/// <summary>Network 场景的 <see cref="FactAttribute" />：网络层端到端接收事件不可用时发现期 Skip 并记录原因。</summary>
/// <remarks>
/// 不可用判定见 <see cref="NetworkGate" />：<c>BEST_HW_NETWORK=0</c>、回环 bind 失败，或客户端连接后收到 1 字节后 1500ms 内 <c>OnDataReceived</c> 未触发；原因原样写进 TRX。
/// 用法：类上打 <c>[Trait(TestTraits.Kind, TestTraits.Kinds.Network)]</c> 与 <c>[Trait(TestTraits.IoKind, TestTraits.Ios.Socket)]</c>，加入 <c>NetworkSerial</c> 集合，用 <see cref="LoopbackServerFixture" /> 绑定端口 0。
/// </remarks>
public sealed class NetworkFactAttribute : FactAttribute
{
  /// <summary>网络不可用时设置 <see cref="FactAttribute.Skip" />（发现期生效）。</summary>
  public NetworkFactAttribute()
  {
    if (!NetworkGate.TryEnableNetwork(out var reason))
    {
      Skip = $"网络测试跳过：{reason}";
    }
  }
}

/// <summary>Network 版的 <see cref="TheoryAttribute" />：语义与 <see cref="NetworkFactAttribute" /> 相同。</summary>
public sealed class NetworkTheoryAttribute : TheoryAttribute
{
  /// <summary>网络不可用时设置 <see cref="FactAttribute.Skip" />（发现期生效）。</summary>
  public NetworkTheoryAttribute()
  {
    if (!NetworkGate.TryEnableNetwork(out var reason))
    {
      Skip = $"网络测试跳过：{reason}";
    }
  }
}
