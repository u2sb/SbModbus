using Microsoft.Extensions.Logging;

using SbModbus.Tool.Configuration;
using SbModbus.Tool.Frames;
using SbModbus.Tool.Localization;

namespace SbModbus.Tool.Bridges;

/// <summary>桥接管理：独立端点的增删、桥接启停与状态。</summary>
/// <remarks>
///   桥接端点不进入普通通道池，普通页面无法选中；桥接本身只做传输层转发。
///   端点与桥接定义直接保存在配置里，页面保存后调用 <see cref="MarkDirty" />。
/// </remarks>
public sealed class BridgeManager : IAsyncDisposable
{
  private readonly SettingsService _settings;

  private readonly FrameBus _frames;

  private readonly FrameChannelNames _channelNames;

  private readonly FrameKeyAllocator _keys;

  private readonly ILogger<BridgeManager> _logger;

  private readonly Dictionary<Guid, BridgeRuntime> _runtimes = [];

  private readonly Dictionary<Guid, (BridgeState State, string? Message)> _status = [];

  private readonly Dictionary<Guid, ushort> _frameKeys = [];

  private readonly Lock _sync = new();

  private int _disposed;

  /// <summary>创建桥接管理。</summary>
  /// <param name="settings">配置服务。</param>
  /// <param name="frames">报文总线。</param>
  /// <param name="channelNames">帧通道名映射。</param>
  /// <param name="keys">帧通道键分配器。</param>
  /// <param name="logger">日志。</param>
  public BridgeManager(
    SettingsService settings,
    FrameBus frames,
    FrameChannelNames channelNames,
    FrameKeyAllocator keys,
    ILogger<BridgeManager> logger)
  {
    _settings = settings;
    _frames = frames;
    _channelNames = channelNames;
    _keys = keys;
    _logger = logger;
  }

  /// <summary>全部桥接端点。</summary>
  public IReadOnlyList<BridgeEndpointProfile> Endpoints => _settings.Settings.BridgeEndpoints;

  /// <summary>全部桥接定义。</summary>
  public IReadOnlyList<BridgeProfile> Bridges => _settings.Settings.Bridges;

  /// <summary>桥接状态变化。</summary>
  public event EventHandler<BridgeChangedEventArgs>? Changed;

  /// <summary>查找桥接端点。</summary>
  /// <param name="id">端点标识。</param>
  /// <returns>端点或 <see langword="null" />。</returns>
  public BridgeEndpointProfile? FindEndpoint(Guid id) =>
    _settings.Settings.BridgeEndpoints.FirstOrDefault(endpoint => endpoint.Id == id);

  /// <summary>查找桥接定义。</summary>
  /// <param name="id">桥接标识。</param>
  /// <returns>桥接定义或 <see langword="null" />。</returns>
  public BridgeProfile? FindBridge(Guid id) =>
    _settings.Settings.Bridges.FirstOrDefault(bridge => bridge.Id == id);

  /// <summary>新建端点定义。</summary>
  /// <param name="kind">端点类型。</param>
  /// <returns>新端点。</returns>
  public BridgeEndpointProfile AddEndpoint(BridgeEndpointKind kind = BridgeEndpointKind.Serial)
  {
    var profile = new BridgeEndpointProfile
    {
      Name = NextName(_settings.Settings.BridgeEndpoints.Select(endpoint => endpoint.Name), "端点"),
      Kind = kind
    };

    lock (_sync)
    {
      _settings.Settings.BridgeEndpoints.Add(profile);
    }

    _settings.MarkDirty("bridges");
    return profile;
  }

  /// <summary>删除端点；被桥接引用时拒绝。</summary>
  /// <param name="id">端点标识。</param>
  /// <returns>删除成功返回 <see langword="true" />。</returns>
  public bool RemoveEndpoint(Guid id)
  {
    lock (_sync)
    {
      if (_settings.Settings.Bridges.Any(bridge => bridge.EndpointAId == id || bridge.EndpointBId == id))
      {
        return false;
      }

      var endpoint = _settings.Settings.BridgeEndpoints.FirstOrDefault(item => item.Id == id);
      if (endpoint is null)
      {
        return false;
      }

      _settings.Settings.BridgeEndpoints.Remove(endpoint);
    }

    _settings.MarkDirty("bridges");
    return true;
  }

  /// <summary>新建桥接定义。</summary>
  /// <returns>新桥接。</returns>
  public BridgeProfile AddBridge()
  {
    var endpoints = _settings.Settings.BridgeEndpoints;
    var profile = new BridgeProfile
    {
      Name = NextName(_settings.Settings.Bridges.Select(bridge => bridge.Name), "桥接"),
      EndpointAId = endpoints.Count > 0 ? endpoints[0].Id : Guid.Empty,
      EndpointBId = endpoints.Count > 1 ? endpoints[1].Id : Guid.Empty
    };

    lock (_sync)
    {
      _settings.Settings.Bridges.Add(profile);
    }

    _settings.MarkDirty("bridges");
    return profile;
  }

  /// <summary>删除桥接定义及其运行期。</summary>
  /// <param name="id">桥接标识。</param>
  /// <returns>删除任务。</returns>
  public async Task RemoveBridgeAsync(Guid id)
  {
    await StopAsync(id).ConfigureAwait(false);

    lock (_sync)
    {
      var profile = _settings.Settings.Bridges.FirstOrDefault(bridge => bridge.Id == id);
      if (profile is not null)
      {
        _settings.Settings.Bridges.Remove(profile);
      }

      _status.Remove(id);
    }

    _settings.MarkDirty("bridges");
  }

  /// <summary>查询桥接状态。</summary>
  /// <param name="id">桥接标识。</param>
  /// <returns>状态。</returns>
  public BridgeState GetState(Guid id)
  {
    lock (_sync)
    {
      if (_runtimes.TryGetValue(id, out var runtime))
      {
        return runtime.State;
      }

      return _status.TryGetValue(id, out var status) ? status.State : BridgeState.Stopped;
    }
  }

  /// <summary>查询状态说明。</summary>
  /// <param name="id">桥接标识。</param>
  /// <returns>说明或 <see langword="null" />。</returns>
  public string? GetMessage(Guid id)
  {
    lock (_sync)
    {
      if (_runtimes.TryGetValue(id, out var runtime))
      {
        return runtime.Message;
      }

      return _status.TryGetValue(id, out var status) ? status.Message : null;
    }
  }

  /// <summary>查询运行期；未启动时为 <see langword="null" />。</summary>
  /// <param name="id">桥接标识。</param>
  /// <returns>运行期。</returns>
  public BridgeRuntime? GetRuntime(Guid id)
  {
    lock (_sync)
    {
      return _runtimes.TryGetValue(id, out var runtime) ? runtime : null;
    }
  }

  /// <summary>取桥接帧通道键；首次使用时分配并登记通道名。</summary>
  /// <param name="bridgeId">桥接标识。</param>
  /// <returns>帧通道键。</returns>
  public ushort GetFrameKey(Guid bridgeId)
  {
    lock (_sync)
    {
      var profile = _settings.Settings.Bridges.FirstOrDefault(bridge => bridge.Id == bridgeId)
                    ?? throw new InvalidOperationException("桥接不存在。");

      return GetFrameKeyCore(profile);
    }
  }

  /// <summary>桥接改名后刷新帧日志通道名。</summary>
  /// <param name="bridgeId">桥接标识。</param>
  public void RefreshFrameName(Guid bridgeId)
  {
    lock (_sync)
    {
      var profile = _settings.Settings.Bridges.FirstOrDefault(bridge => bridge.Id == bridgeId);
      if (profile is not null && _frameKeys.TryGetValue(bridgeId, out var key))
      {
        _channelNames.Register(key, $"{profile.Name}", profile.Id);
      }
    }
  }

  /// <summary>启动桥接。</summary>
  /// <param name="id">桥接标识。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>成功返回 <see langword="true" />。</returns>
  public async Task<bool> StartAsync(Guid id, CancellationToken ct = default)
  {
    BridgeRuntime? runtime = null;
    string? invalid = null;

    lock (_sync)
    {
      if (_runtimes.ContainsKey(id))
      {
        return false;
      }

      var profile = _settings.Settings.Bridges.FirstOrDefault(bridge => bridge.Id == id);
      if (profile is null)
      {
        return false;
      }

      var endpointA = FindEndpoint(profile.EndpointAId);
      var endpointB = FindEndpoint(profile.EndpointBId);
      if (endpointA is null || endpointB is null || endpointA.Id == endpointB.Id)
      {
        invalid = BridgeLang.Instance.Error_SelectEndpoints;
      }
      else if (EndpointInUse(endpointA.Id, id) || EndpointInUse(endpointB.Id, id))
      {
        invalid = BridgeLang.Instance.Error_EndpointInUse;
      }
      else
      {
        var frameKey = GetFrameKeyCore(profile);
        runtime = new BridgeRuntime(
          profile,
          BridgeEndpointFactory.Create(endpointA, _logger),
          BridgeEndpointFactory.Create(endpointB, _logger),
          _frames,
          frameKey,
          _logger);
        runtime.Changed += OnRuntimeChanged;
        _runtimes[id] = runtime;
        _status[id] = (BridgeState.Starting, null);
      }

      if (invalid is not null)
      {
        _status[id] = (BridgeState.Faulted, invalid);
      }
    }

    if (invalid is not null)
    {
      RaiseChanged(id, BridgeState.Faulted, invalid);
      return false;
    }

    if (runtime is null)
    {
      return false;
    }

    RaiseChanged(id, BridgeState.Starting, null);
    var started = await runtime.StartAsync(ct).ConfigureAwait(false);
    if (!started)
    {
      await DetachRuntimeAsync(runtime).ConfigureAwait(false);
    }

    return started;
  }

  /// <summary>停止桥接。</summary>
  /// <param name="id">桥接标识。</param>
  /// <returns>停止任务。</returns>
  public async Task StopAsync(Guid id)
  {
    BridgeRuntime? runtime;
    lock (_sync)
    {
      _runtimes.TryGetValue(id, out runtime);
    }

    if (runtime is not null)
    {
      await DetachRuntimeAsync(runtime).ConfigureAwait(false);
    }

    lock (_sync)
    {
      _status[id] = (BridgeState.Stopped, null);
    }

    RaiseChanged(id, BridgeState.Stopped, null);
  }

  /// <summary>启动全部标记为自动启动的桥接。</summary>
  /// <param name="ct">取消令牌。</param>
  /// <returns>启动任务。</returns>
  public async Task StartAutoAsync(CancellationToken ct = default)
  {
    foreach (var profile in _settings.Settings.Bridges.Where(bridge => bridge.AutoStart).ToArray())
    {
      try
      {
        await StartAsync(profile.Id, ct).ConfigureAwait(false);
      }
      catch (Exception ex)
      {
        _logger.LogWarning(ex, "自动启动桥接失败：{Bridge}", profile.Name);
      }
    }
  }

  /// <summary>停止全部桥接。</summary>
  /// <param name="ct">取消令牌。</param>
  /// <returns>停止任务。</returns>
  public async Task StopAllAsync(CancellationToken ct = default)
  {
    foreach (var id in SnapshotRuntimeIds())
    {
      await StopAsync(id).ConfigureAwait(false);
    }
  }

  /// <summary>保存端点或桥接定义后标记配置变更。</summary>
  public void MarkDirty() => _settings.MarkDirty("bridges");

  /// <inheritdoc />
  public async ValueTask DisposeAsync()
  {
    if (Interlocked.Exchange(ref _disposed, 1) != 0)
    {
      return;
    }

    await StopAllAsync().ConfigureAwait(false);
  }

  private void OnRuntimeChanged(object? sender, EventArgs e)
  {
    if (sender is not BridgeRuntime runtime)
    {
      return;
    }

    var state = runtime.State;
    var message = runtime.Message;

    lock (_sync)
    {
      if (_runtimes.TryGetValue(runtime.ProfileId, out var current) && ReferenceEquals(current, runtime))
      {
        _status[runtime.ProfileId] = (state, message);
      }
    }

    RaiseChanged(runtime.ProfileId, state, message);

    if (state == BridgeState.Faulted)
    {
      _ = Task.Run(async () =>
      {
        await DetachRuntimeAsync(runtime).ConfigureAwait(false);
      });
    }
  }

  private async Task DetachRuntimeAsync(BridgeRuntime runtime)
  {
    lock (_sync)
    {
      runtime.Changed -= OnRuntimeChanged;
      if (_runtimes.TryGetValue(runtime.ProfileId, out var current) && ReferenceEquals(current, runtime))
      {
        _runtimes.Remove(runtime.ProfileId);
      }
    }

    await runtime.DisposeAsync().ConfigureAwait(false);
  }

  private ushort GetFrameKeyCore(BridgeProfile profile)
  {
    if (_frameKeys.TryGetValue(profile.Id, out var key))
    {
      return key;
    }

    key = _keys.Allocate();
    _frameKeys[profile.Id] = key;
    _channelNames.Register(key, $"{profile.Name}", profile.Id);
    return key;
  }

  private bool EndpointInUse(Guid endpointId, Guid exceptBridgeId)
  {
    foreach (var (id, runtime) in _runtimes)
    {
      if (id != exceptBridgeId && (runtime.EndpointAId == endpointId || runtime.EndpointBId == endpointId))
      {
        return true;
      }
    }

    return false;
  }

  private void RaiseChanged(Guid bridgeId, BridgeState state, string? message) =>
    Changed?.Invoke(this, new BridgeChangedEventArgs(bridgeId, state, message));

  private IReadOnlyList<Guid> SnapshotRuntimeIds()
  {
    lock (_sync)
    {
      return _runtimes.Keys.ToArray();
    }
  }

  private static string NextName(IEnumerable<string> names, string prefix)
  {
    var existing = names.ToHashSet(StringComparer.Ordinal);
    for (var index = 1; ; index++)
    {
      var candidate = $"{prefix} {index}";
      if (!existing.Contains(candidate))
      {
        return candidate;
      }
    }
  }
}
