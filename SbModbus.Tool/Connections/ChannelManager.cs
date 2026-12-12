using System.Collections.Concurrent;
using System.Text;

using Microsoft.Extensions.Logging;

using SbModbus.Protocol.Modbus.ModbusClient;
using SbModbus.Tool.Configuration;
using SbModbus.Tool.Frames;
using SbModbus.Transports;

namespace SbModbus.Tool.Connections;

/// <summary>通道管理：持有通道定义与端点，串行化打开、关闭与重连。</summary>
/// <remarks>
///   同一通道的收发权只在一个会话手里，因此所有开关操作走同一把管理锁。
///   打开失败不抛给调用方，而是转成 <see cref="ChannelState.Faulted" /> 并经 <see cref="StateChanged" /> 给出原因；
///   收发字节统一由 <see cref="FrameBus" /> 发布，通道键在首次打开时分配且删除后不复用。
/// </remarks>
public sealed class ChannelManager : IChannelManager
{
  private const int ReconnectAttempts = 3;

  private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(2);

  private readonly SettingsService _settings;

  private readonly FrameBus _frames;

  private readonly FrameChannelNames _channelNames;

  private readonly FrameKeyAllocator _keys;

  private readonly ILogger<ChannelManager> _logger;

  private readonly SemaphoreSlim _gate = new(1, 1);

  private readonly ConcurrentDictionary<Guid, ChannelRuntime> _runtimes = new();

  private readonly Lock _profileLock = new();

  private int _disposed;

  /// <summary>创建通道管理器。</summary>
  /// <param name="settings">配置服务。</param>
  /// <param name="frames">报文总线。</param>
  /// <param name="channelNames">通道键到显示名的映射。</param>
  /// <param name="keys">帧通道键分配器。</param>
  /// <param name="logger">日志。</param>
  public ChannelManager(
    SettingsService settings,
    FrameBus frames,
    FrameChannelNames channelNames,
    FrameKeyAllocator keys,
    ILogger<ChannelManager> logger)
  {
    _settings = settings;
    _frames = frames;
    _channelNames = channelNames;
    _keys = keys;
    _logger = logger;
  }

  /// <inheritdoc />
  public IReadOnlyList<ChannelProfile> Profiles => _settings.Settings.Channels;

  /// <inheritdoc />
  public event EventHandler<ChannelStateChangedEventArgs>? StateChanged;

  /// <summary>协议身份是否使用客户端端点。</summary>
  /// <param name="protocol">协议身份。</param>
  /// <returns>客户端返回 <see langword="true" />。</returns>
  public static bool IsClientProtocol(ChannelProtocol protocol) => protocol is not ChannelProtocol.RawServer;

  /// <summary>该协议身份当前是否有可用会话。</summary>
  /// <param name="protocol">协议身份。</param>
  /// <returns>已实现返回 <see langword="true" />。</returns>
  public static bool IsSessionSupported(ChannelProtocol protocol) => protocol
    is ChannelProtocol.Raw
      or ChannelProtocol.RawServer
      or ChannelProtocol.ModbusRtuMaster
      or ChannelProtocol.ModbusTcpMaster;

  /// <summary>按协议生成客户端端点默认值。</summary>
  /// <param name="protocol">协议身份。</param>
  /// <returns>新的传输配置。</returns>
  public static TransportConfig CreateDefaultTransport(ChannelProtocol protocol) => protocol switch
  {
    ChannelProtocol.ModbusTcpMaster => new TcpConfig { Host = "127.0.0.1", Port = 502 },
    ChannelProtocol.ModbusRtuMaster => new SerialPortConfig { PortName = "COM1", BaudRate = 9600 },
    _ => new SerialPortConfig { PortName = "COM1", BaudRate = 115200 }
  };

  /// <summary>按协议生成服务端端点默认值。</summary>
  /// <param name="protocol">协议身份。</param>
  /// <returns>新的服务端配置。</returns>
  public static ServerTransportConfig CreateDefaultServerTransport(ChannelProtocol protocol) => new()
  {
    Kind = ServerTransportKind.Tcp,
    Port = 9000
  };

  /// <inheritdoc />
  public ChannelProfile Add(ChannelProtocol protocol)
  {
    var defaults = _settings.Settings.ConnectionDefaults;
    var profile = new ChannelProfile
    {
      Name = NextName(protocol),
      Protocol = protocol,
      AutoReconnect = defaults.AutoReconnect,
      Transport = CreateDefaultTransport(protocol),
      ServerTransport = IsClientProtocol(protocol) ? null : CreateDefaultServerTransport(protocol)
    };

    if (!IsClientProtocol(protocol))
    {
      profile.Transport = null;
    }
    else
    {
      profile.Transport!.ReadTimeout = Math.Max(1, defaults.ReadTimeoutMs);
      profile.Transport.WriteTimeout = Math.Max(1, defaults.WriteTimeoutMs);
    }

    lock (_profileLock)
    {
      _settings.Settings.Channels.Add(profile);
    }

    _settings.MarkDirty("channels");
    return profile;
  }

  /// <inheritdoc />
  public async Task RemoveAsync(Guid channelId)
  {
    var profile = Find(channelId);
    if (profile is null)
    {
      return;
    }

    // 先摘除定义再关闭：关闭耗时较长，避免期间被其它调用重新打开。
    lock (_profileLock)
    {
      _settings.Settings.Channels.Remove(profile);
    }

    _settings.MarkDirty("channels");
    await CloseAsync(channelId).ConfigureAwait(false);
    if (_runtimes.TryRemove(channelId, out var runtime))
    {
      _channelNames.Unregister(runtime.Key);
    }
  }

  /// <inheritdoc />
  public ChannelProfile? Find(Guid channelId)
  {
    lock (_profileLock)
    {
      foreach (var profile in _settings.Settings.Channels)
      {
        if (profile.Id == channelId)
        {
          return profile;
        }
      }
    }

    return null;
  }

  /// <inheritdoc />
  public ChannelState GetState(Guid channelId) =>
    _runtimes.TryGetValue(channelId, out var runtime) ? runtime.State : ChannelState.Closed;

  /// <inheritdoc />
  public ChannelProtocol? GetProtocol(Guid channelId) =>
    _runtimes.TryGetValue(channelId, out var runtime) && runtime.State != ChannelState.Closed
      ? runtime.Protocol
      : null;

  /// <summary>取通道最近一次状态说明。</summary>
  /// <param name="channelId">通道标识。</param>
  /// <returns>说明；没有运行时记录时为 <see langword="null" />。</returns>
  public string? GetMessage(Guid channelId) =>
    _runtimes.TryGetValue(channelId, out var runtime) ? runtime.Message : null;

  /// <inheritdoc />
  public IRawSession? GetRaw(Guid channelId)
  {
    if (!_runtimes.TryGetValue(channelId, out var runtime))
    {
      return null;
    }

    var session = Volatile.Read(ref runtime.Session);
    return session is { IsOpen: true } ? session : null;
  }

  /// <summary>取 Modbus 主站会话。</summary>
  /// <param name="channelId">通道标识。</param>
  /// <returns>会话；协议不符或未打开时为 <see langword="null" />。</returns>
  public IModbusMasterSession? GetModbusMaster(Guid channelId) =>
    _runtimes.TryGetValue(channelId, out var runtime) ? runtime.ModbusMaster : null;

  /// <inheritdoc />
  public async Task OpenAsync(Guid channelId, CancellationToken ct = default)
  {
    var profile = Find(channelId) ?? throw new InvalidOperationException("通道不存在。");
    await OpenAsync(channelId, profile.Protocol, ct).ConfigureAwait(false);
  }

  /// <summary>按工具需要的协议身份打开通道。</summary>
  /// <param name="channelId">通道标识。</param>
  /// <param name="protocol">本次打开使用的协议身份。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>打开任务。</returns>
  public async Task OpenAsync(Guid channelId, ChannelProtocol protocol, CancellationToken ct = default)
  {
    ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

    await _gate.WaitAsync(ct).ConfigureAwait(false);
    try
    {
      var profile = Find(channelId) ?? throw new InvalidOperationException("通道不存在。");
      if (!_runtimes.TryGetValue(channelId, out var runtime))
      {
        runtime = new ChannelRuntime(channelId, _keys.Allocate());
        _runtimes[channelId] = runtime;
      }

      await OpenCoreAsync(profile, runtime, protocol, ct).ConfigureAwait(false);
    }
    finally
    {
      _gate.Release();
    }
  }

  /// <inheritdoc />
  public async Task CloseAsync(Guid channelId, CancellationToken ct = default)
  {
    await _gate.WaitAsync(ct).ConfigureAwait(false);
    try
    {
      if (_runtimes.TryGetValue(channelId, out var runtime))
      {
        await CloseCoreAsync(runtime).ConfigureAwait(false);
      }
    }
    finally
    {
      _gate.Release();
    }
  }

  /// <inheritdoc />
  public async Task CloseAllAsync(CancellationToken ct = default)
  {
    await _gate.WaitAsync(ct).ConfigureAwait(false);
    try
    {
      foreach (var runtime in _runtimes.Values)
      {
        if (runtime.State is ChannelState.Closed)
        {
          continue;
        }

        await CloseCoreAsync(runtime).ConfigureAwait(false);
      }
    }
    finally
    {
      _gate.Release();
    }
  }

  /// <summary>按配置打开标记了自动打开的通道；单个通道失败不影响其余通道。</summary>
  /// <param name="ct">取消令牌。</param>
  /// <returns>打开任务。</returns>
  public async Task OpenAutoChannelsAsync(CancellationToken ct = default)
  {
    foreach (var profile in Profiles.ToArray())
    {
      if (!profile.AutoOpen)
      {
        continue;
      }

      await OpenAsync(profile.Id, ct).ConfigureAwait(false);
    }
  }

  /// <inheritdoc />
  public async ValueTask DisposeAsync()
  {
    if (Interlocked.Exchange(ref _disposed, 1) != 0)
    {
      return;
    }

    await CloseAllAsync().ConfigureAwait(false);
    _gate.Dispose();
  }

  /// <summary>打开通道；调用方必须已持有管理锁。</summary>
  /// <param name="profile">通道定义。</param>
  /// <param name="runtime">通道运行时。</param>
  /// <param name="protocol">本次打开使用的协议身份。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>是否已打开。</returns>
  private async Task<bool> OpenCoreAsync(ChannelProfile profile, ChannelRuntime runtime, ChannelProtocol protocol, CancellationToken ct)
  {
    if (runtime.State is ChannelState.Opening)
    {
      return true;
    }

    if (runtime.State is ChannelState.Open)
    {
      if (runtime.Protocol == protocol)
      {
        return true;
      }

      // 同一个通道已被其它工具页用另一种协议打开：先关闭旧会话，再按本次协议重开。
      // 否则通道状态是 Open，但当前页面取不到自己的会话，会一直提示“未连接”。
      await CloseCoreAsync(runtime).ConfigureAwait(false);
    }

    runtime.Protocol = protocol;
    runtime.Closing = false;
    // 带上档案标识：帧日志按连接分文件，文件名使用稳定的档案 Id 而非每次打开都会变化的运行时通道键。
    _channelNames.Register(runtime.Key, profile.Name, profile.Id);
    SetState(runtime, ChannelState.Opening, null);

    if (!SupportsSession(protocol, out var reason))
    {
      SetState(runtime, ChannelState.Faulted, reason);
      PublishInfo(runtime.Key, reason);
      return false;
    }

    try
    {
      if (protocol == ChannelProtocol.RawServer)
      {
        var serverConfig = profile.ServerTransport ?? throw new InvalidOperationException("缺少服务端端点配置。");

        IRawSession rawServer = serverConfig.Kind switch
        {
          ServerTransportKind.Tcp => new RawServerSession(profile.Id, runtime.Key, serverConfig, _frames, _logger),
          ServerTransportKind.Udp => new UdpRawServerSession(profile.Id, runtime.Key, serverConfig, _frames, _logger),
          _ => throw new NotSupportedException("原始字节服务端当前仅支持 TCP 与 UDP。")
        };

        switch (rawServer)
        {
          case RawServerSession tcp:
            await tcp.StartAsync(ct).ConfigureAwait(false);
            break;
          case UdpRawServerSession udp:
            await udp.StartAsync(ct).ConfigureAwait(false);
            break;
        }

        runtime.Session = rawServer;

        SetState(runtime, ChannelState.Open, null);
        _logger.LogInformation("服务端通道已监听：{Channel}（{Kind}）", profile.Name, serverConfig.Kind);
        return true;
      }

      var transport = CreateTransport(profile);
      runtime.Transport = transport;

      var sentHandler = new DataSentHandler((_, data) =>
        _frames.Publish(data.Span, FrameDirection.Tx, runtime.Key));
      runtime.SentHandler = sentHandler;
      transport.OnDataSent += sentHandler;

      var stateHandler = new DataTransportStateHandler<TransportState>((_, state) =>
        OnTransportStateChanged(runtime, state));
      runtime.StateHandler = stateHandler;
      transport.OnStateChanged += stateHandler;

      // 接收帧统一由事件监听器发布：旁路订阅不消费接收环，可与协议客户端的主消费并存。
      var frameListener = new TransportFrameListener(_frames, runtime.Key);
      frameListener.Attach(transport);
      runtime.FrameListener = frameListener;

      var connected = await transport.ConnectAsync(ct).ConfigureAwait(false);
      if (!connected && !transport.IsConnected)
      {
        throw new IOException(ConnectFailureMessage(profile));
      }

      if (protocol is ChannelProtocol.ModbusRtuMaster or ChannelProtocol.ModbusTcpMaster)
      {
        // Modbus 客户端自己消费传输数据，本层只做旁路监听。
        runtime.ModbusMaster = new ModbusMasterSession(
          profile.Id,
          transport,
          protocol == ChannelProtocol.ModbusTcpMaster
            ? new ModbusTcpClient(transport)
            : new ModbusRtuClient(transport));
      }
      else
      {
        runtime.Session = new RawSession(profile.Id, transport);
      }

      SetState(runtime, ChannelState.Open, null);
      _logger.LogInformation("通道已打开：{Channel}（{Protocol}）", profile.Name, protocol);
      return true;
    }
    catch (Exception ex)
    {
      await StopCoreAsync(runtime).ConfigureAwait(false);
      var message = FailureMessage(ex);
      SetState(runtime, ChannelState.Faulted, message);
      PublishInfo(runtime.Key, message);
      _logger.LogWarning(ex, "打开通道失败：{Channel}", profile.Name);
      return false;
    }
  }

  /// <summary>关闭通道并回到未打开状态；调用方必须已持有管理锁。</summary>
  /// <param name="runtime">通道运行时。</param>
  /// <returns>关闭任务。</returns>
  private async Task CloseCoreAsync(ChannelRuntime runtime)
  {
    if (runtime.Transport is null && runtime.Session is null)
    {
      SetState(runtime, ChannelState.Closed, null);
      return;
    }

    await StopCoreAsync(runtime).ConfigureAwait(false);
    SetState(runtime, ChannelState.Closed, null);
  }

  /// <summary>释放传输、监听与回调；调用方必须已持有管理锁。</summary>
  /// <param name="runtime">通道运行时。</param>
  /// <returns>释放任务。</returns>
  private async Task StopCoreAsync(ChannelRuntime runtime)
  {
    runtime.Closing = true;

    // 先摘接收监听：释放传输前退订，避免回调访问已失效的运行时。
    var frameListener = runtime.FrameListener;
    runtime.FrameListener = null;
    frameListener?.Dispose();

    var transport = runtime.Transport;
    runtime.Transport = null;

    if (runtime.Session is { } serverSession and not RawSession)
    {
      runtime.Session = null;

      if (serverSession is IAsyncDisposable asyncDisposable)
      {
        await asyncDisposable.DisposeAsync().AsTask().WaitAsync(StopTimeout).ConfigureAwait(false);
      }
    }
    else
    {
      Volatile.Write(ref runtime.Session, null);
    }

    if (runtime.ModbusMaster is { } modbusMaster)
    {
      runtime.ModbusMaster = null;
      (modbusMaster as IDisposable)?.Dispose();
    }

    if (transport is not null)
    {
      if (runtime.SentHandler is { } sentHandler)
      {
        transport.OnDataSent -= sentHandler;
        runtime.SentHandler = null;
      }

      if (runtime.StateHandler is { } stateHandler)
      {
        transport.OnStateChanged -= stateHandler;
        runtime.StateHandler = null;
      }

      try
      {
        await transport.DisconnectAsync().AsTask().WaitAsync(StopTimeout).ConfigureAwait(false);
      }
      catch (Exception ex)
      {
        // 断开失败不影响后续释放；只留痕。
        _logger.LogDebug(ex, "断开通道时出现异常。");
      }

      transport.Dispose();
    }
  }

  /// <summary>传输层断开时触发；非主动关闭才进入故障与重连流程。</summary>
  /// <param name="runtime">通道运行时。</param>
  /// <param name="state">新的传输状态。</param>
  private void OnTransportStateChanged(ChannelRuntime runtime, TransportState state)
  {
    if (state is not TransportState.Disconnected || runtime.Closing || runtime.State is not ChannelState.Open)
    {
      return;
    }

    // 回调可能发生在传输锁内，释放与重连交给线程池执行，避免重入死锁。
    _ = Task.Run(() => FaultAsync(runtime, "连接已断开。"));
  }

  /// <summary>处理运行期故障：释放旧端点，必要时自动重连。</summary>
  /// <param name="runtime">通道运行时。</param>
  /// <param name="message">故障说明。</param>
  /// <returns>处理任务。</returns>
  private async Task FaultAsync(ChannelRuntime runtime, string message)
  {
    try
    {
      await _gate.WaitAsync().ConfigureAwait(false);
      try
      {
        if (runtime.Closing || runtime.State is not ChannelState.Open)
        {
          return;
        }

        await StopCoreAsync(runtime).ConfigureAwait(false);
        SetState(runtime, ChannelState.Faulted, message);
        PublishInfo(runtime.Key, message);
        _logger.LogWarning("通道已断开：{ChannelId} {Message}", runtime.ProfileId, message);
      }
      finally
      {
        _gate.Release();
      }
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "处理通道故障时出错：{ChannelId}", runtime.ProfileId);
      return;
    }

    var profile = Find(runtime.ProfileId);
    if (profile?.AutoReconnect != true)
    {
      return;
    }

    await ReconnectAsync(runtime).ConfigureAwait(false);
  }

  /// <summary>按固定退避重试打开通道。</summary>
  /// <param name="runtime">通道运行时。</param>
  /// <returns>重连任务。</returns>
  private async Task ReconnectAsync(ChannelRuntime runtime)
  {
    for (var attempt = 1; attempt <= ReconnectAttempts; attempt++)
    {
      try
      {
        await Task.Delay(TimeSpan.FromSeconds(attempt)).ConfigureAwait(false);
      }
      catch (Exception)
      {
        return;
      }

      await _gate.WaitAsync().ConfigureAwait(false);
      try
      {
        // 只有故障态才重连：手动关闭后状态是 Closed，不能被重连重新打开。
        if (runtime.State is not ChannelState.Faulted)
        {
          return;
        }

        var profile = Find(runtime.ProfileId);
        if (profile is null)
        {
          return;
        }

        PublishInfo(runtime.Key, $"正在重连（{attempt}/{ReconnectAttempts}）。");
        if (await OpenCoreAsync(profile, runtime, runtime.Protocol, CancellationToken.None).ConfigureAwait(false))
        {
          return;
        }
      }
      catch (Exception ex)
      {
        _logger.LogWarning(ex, "重连通道失败：{ChannelId}", runtime.ProfileId);
      }
      finally
      {
        _gate.Release();
      }
    }
  }

  /// <summary>按协议身份创建并初始化客户端传输。</summary>
  /// <param name="profile">通道定义。</param>
  /// <returns>已初始化的传输。</returns>
  private ITransport CreateTransport(ChannelProfile profile)
  {
    var config = profile.Transport ?? throw new InvalidOperationException("通道没有客户端端点配置。");
    var defaults = _settings.Settings.ConnectionDefaults;
    var readTimeout = config.ReadTimeout > 0 ? config.ReadTimeout : defaults.ReadTimeoutMs;
    var writeTimeout = config.WriteTimeout > 0 ? config.WriteTimeout : defaults.WriteTimeoutMs;

    // 超时回填默认值后交给工厂创建；工厂负责设属性并调用 Init。
    return TransportFactory.Create(config with
    {
      ReadTimeout = readTimeout,
      WriteTimeout = writeTimeout
    });
  }

  /// <summary>生成不重复的默认名称。</summary>
  /// <param name="protocol">协议身份。</param>
  /// <returns>显示名。</returns>
  private string NextName(ChannelProtocol protocol)
  {
    var index = 1;
    string name;
    lock (_profileLock)
    {
      do
      {
        name = $"{protocol} {index++}";
      } while (_settings.Settings.Channels.Exists(channel => channel.Name == name));
    }

    return name;
  }

  /// <summary>设置状态并通知观察者；状态未变化时只更新说明。</summary>
  /// <param name="runtime">通道运行时。</param>
  /// <param name="state">新状态。</param>
  /// <param name="message">状态说明。</param>
  private void SetState(ChannelRuntime runtime, ChannelState state, string? message)
  {
    var previous = runtime.State;
    runtime.State = state;
    runtime.Message = message;

    if (previous == state)
    {
      return;
    }

    var handler = StateChanged;
    if (handler is null)
    {
      return;
    }

    try
    {
      handler(this, new ChannelStateChangedEventArgs(runtime.ProfileId, state, message));
    }
    catch (Exception ex)
    {
      // 订阅者异常不能打断传输线程。
      _logger.LogWarning(ex, "处理通道状态变化时出错：{ChannelId}", runtime.ProfileId);
    }
  }

  /// <summary>把状态说明写成一帧应用事件，便于在报文页与帧日志里看到连接问题。</summary>
  /// <param name="key">帧通道键。</param>
  /// <param name="message">说明文本。</param>
  private void PublishInfo(ushort key, string message)
  {
    if (string.IsNullOrEmpty(message))
    {
      return;
    }

    _frames.Publish(Encoding.UTF8.GetBytes(message), FrameDirection.Info, key);
  }

  /// <summary>协议身份是否已有会话实现。</summary>
  /// <param name="protocol">协议身份。</param>
  /// <param name="reason">不支持时的原因。</param>
  /// <returns>支持返回 <see langword="true" />。</returns>
  private static bool SupportsSession(ChannelProtocol protocol, out string reason)
  {
    if (IsSessionSupported(protocol))
    {
      reason = string.Empty;
      return true;
    }

    reason = "不支持的协议身份。";
    return false;
  }

  /// <summary>连接失败提示（按端点类型区分）。</summary>
  /// <param name="profile">通道定义。</param>
  /// <returns>提示文本。</returns>
  private static string ConnectFailureMessage(ChannelProfile profile) => profile.Transport switch
  {
    SerialPortConfig => "串口打开失败：端口不存在或被占用。",
    TcpConfig tcp => $"TCP 连接失败：{tcp.Host}:{tcp.Port}。",
    UdpConfig udp => $"UDP 绑定失败：{udp.Host}:{udp.Port}。",
    _ => "连接失败。"
  };

  /// <summary>异常转状态说明。</summary>
  /// <param name="ex">打开过程的异常。</param>
  /// <returns>说明文本。</returns>
  private static string FailureMessage(Exception ex) => ex switch
  {
    OperationCanceledException => "打开已取消。",
    ArgumentException => $"端点配置无效：{ex.Message}",
    NotSupportedException => ex.Message,
    IOException => ex.Message,
    ObjectDisposedException => "通道资源已释放。",
    _ => $"打开失败：{ex.Message}"
  };
}
