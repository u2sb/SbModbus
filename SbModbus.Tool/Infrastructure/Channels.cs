using System.Collections.ObjectModel;
using System.IO.Ports;
using System.Net;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using SbModbus.Protocol.Modbus;
using SbModbus.Protocol.Modbus.ModbusClient;
using SbModbus.Transports;
using SbModbus.Transports.NetTransports;
using SbModbus.Transports.PipeTransports;
using SbModbus.Transports.SerialPortTransports;

namespace SbModbus.Tool.Infrastructure;

/// <summary>端点类型。</summary>
public enum EndpointKind
{
  Serial,
  TcpClient,
  UdpClient,
  TcpServer,
  UdpServer,
  NamedPipeClient,
  NamedPipeServer,
  UdsClient
}

/// <summary>通道协议身份。</summary>
public enum ChannelProtocol
{
  Raw,
  RawServer,
  ModbusRtuMaster,
  ModbusTcpMaster
}

/// <summary>通道配置：一条可持久化的连接定义。</summary>
public partial class ChannelProfile : ObservableObject
{
  public Guid Id { get; set; } = Guid.NewGuid();

  [ObservableProperty]
  public partial string Name { get; set; } = "新通道";

  [ObservableProperty]
  public partial ChannelProtocol Protocol { get; set; } = ChannelProtocol.Raw;

  [ObservableProperty]
  public partial EndpointKind Endpoint { get; set; } = EndpointKind.Serial;

  [ObservableProperty]
  public partial bool AutoOpen { get; set; }

  [ObservableProperty]
  public partial int ReadTimeout { get; set; } = 2000;

  [ObservableProperty]
  public partial int WriteTimeout { get; set; } = 2000;

  // 串口
  [ObservableProperty]
  public partial string PortName { get; set; } = "COM1";

  [ObservableProperty]
  public partial int BaudRate { get; set; } = 9600;

  [ObservableProperty]
  public partial int DataBits { get; set; } = 8;

  [ObservableProperty]
  public partial string ParityName { get; set; } = "None";

  [ObservableProperty]
  public partial string StopBitsName { get; set; } = "1";

  [ObservableProperty]
  public partial bool DtrEnable { get; set; }

  [ObservableProperty]
  public partial bool RtsEnable { get; set; }

  // 网络 / 管道 / UDS
  [ObservableProperty]
  public partial string Host { get; set; } = "127.0.0.1";

  [ObservableProperty]
  public partial int RemotePort { get; set; } = 502;

  [ObservableProperty]
  public partial string LocalHost { get; set; } = "127.0.0.1";

  [ObservableProperty]
  public partial int LocalPort { get; set; } = 502;

  [ObservableProperty]
  public partial string PipeName { get; set; } = "sbmodbus-pipe";

  [ObservableProperty]
  public partial string SocketPath { get; set; } = "/tmp/sbmodbus.sock";

  /// <summary>端点是否为服务端（监听/等待连接）。</summary>
  [JsonIgnore]
  public bool IsServerEndpoint =>
    Endpoint is EndpointKind.TcpServer or EndpointKind.UdpServer or EndpointKind.NamedPipeServer;

  /// <summary>是否串口端点。</summary>
  [JsonIgnore]
  public bool IsSerialEndpoint => Endpoint == EndpointKind.Serial;

  /// <summary>是否网络（TCP/UDP）端点。</summary>
  [JsonIgnore]
  public bool IsNetworkEndpoint =>
    Endpoint is EndpointKind.TcpClient or EndpointKind.UdpClient or EndpointKind.TcpServer or EndpointKind.UdpServer;

  /// <summary>是否管道端点。</summary>
  [JsonIgnore]
  public bool IsPipeEndpoint =>
    Endpoint is EndpointKind.NamedPipeClient or EndpointKind.NamedPipeServer;

  /// <summary>是否 UDS 端点。</summary>
  [JsonIgnore]
  public bool IsUdsEndpoint => Endpoint == EndpointKind.UdsClient;

  /// <summary>是否客户端网络端点。</summary>
  [JsonIgnore]
  public bool IsNetworkClientEndpoint =>
    Endpoint is EndpointKind.TcpClient or EndpointKind.UdpClient;

  /// <summary>是否网络服务端端点。</summary>
  [JsonIgnore]
  public bool IsNetworkServerEndpoint =>
    Endpoint is EndpointKind.TcpServer or EndpointKind.UdpServer;

  /// <summary>是否为 Modbus 主站协议。</summary>
  [JsonIgnore]
  public bool IsModbusMaster => Protocol is ChannelProtocol.ModbusRtuMaster or ChannelProtocol.ModbusTcpMaster;

  partial void OnEndpointChanged(EndpointKind value)
  {
    OnPropertyChanged(nameof(IsServerEndpoint));
    OnPropertyChanged(nameof(IsSerialEndpoint));
    OnPropertyChanged(nameof(IsNetworkEndpoint));
    OnPropertyChanged(nameof(IsPipeEndpoint));
    OnPropertyChanged(nameof(IsUdsEndpoint));
    OnPropertyChanged(nameof(IsNetworkClientEndpoint));
    OnPropertyChanged(nameof(IsNetworkServerEndpoint));
    if (IsServerEndpoint)
    {
      Protocol = ChannelProtocol.RawServer;
    }
    else if (Protocol == ChannelProtocol.RawServer)
    {
      Protocol = ChannelProtocol.Raw;
    }
  }

  /// <summary>创建运行时。</summary>
  public ChannelRuntime CreateRuntime() => new(this);

  /// <summary>复制配置（新 Id/名称）。</summary>
  public ChannelProfile Clone()
  {
    var copy = (ChannelProfile)MemberwiseClone();
    copy.Id = Guid.NewGuid();
    copy.Name = Name + " 副本";
    return copy;
  }

  public override string ToString() => Name;
}

/// <summary>通道运行时：打开/关闭端点，转发收发帧到总线。</summary>
public sealed class ChannelRuntime : IDisposable
{
  private readonly ChannelProfile _profile;

  private ITransport? _transport;
  private IModbusTransportServer? _server;
  private IModbusClient? _modbusClient;
  private readonly List<ITransport> _sessions = [];

  public ChannelRuntime(ChannelProfile profile)
  {
    _profile = profile;
  }

  public ChannelProfile Profile => _profile;

  public bool IsOpen { get; private set; }

  /// <summary>最近一次错误。</summary>
  public string? LastError { get; private set; }

  /// <summary>Modbus 客户端（Modbus 主站协议打开后可用）。</summary>
  public IModbusClient? ModbusClient => _modbusClient;

  /// <summary>服务端会话。</summary>
  public IReadOnlyList<ITransport> Sessions => _sessions;

  /// <summary>状态变化事件。</summary>
  public event Action? StateChanged;

  /// <summary>打开通道。</summary>
  public async Task<bool> OpenAsync()
  {
    if (IsOpen)
    {
      return true;
    }

    LastError = null;

    try
    {
      await OpenCoreAsync();
      IsOpen = true;
      return true;
    }
    catch (Exception ex)
    {
      LastError = ex.Message;
      Close();
      return false;
    }
    finally
    {
      StateChanged?.Invoke();
    }
  }

  private async Task OpenCoreAsync()
  {
    switch (_profile.Endpoint)
    {
      case EndpointKind.Serial:
        OpenSerial();
        break;
      case EndpointKind.TcpClient:
        _transport = new TcpClientTransport
        {
          RemoteAddress = ParseAddress(_profile.Host),
          RemotePort = (ushort)_profile.RemotePort
        };
        await OpenClientTransportAsync();
        break;
      case EndpointKind.UdpClient:
        _transport = new UdpClientTransport
        {
          RemoteAddress = ParseAddress(_profile.Host),
          RemotePort = (ushort)_profile.RemotePort
        };
        await OpenClientTransportAsync();
        break;
      case EndpointKind.NamedPipeClient:
        _transport = new NamedPipeClientTransport { PipeName = _profile.PipeName };
        await OpenClientTransportAsync();
        break;
      case EndpointKind.UdsClient:
        _transport = new UdsClientTransport { SocketPath = _profile.SocketPath };
        await OpenClientTransportAsync();
        break;
      case EndpointKind.TcpServer:
      {
        var server = new TcpSessionServer(ParseAddress(_profile.LocalHost), (ushort)_profile.LocalPort);
        server.OnSessionConnected += OnServerSessionConnected;
        server.OnSessionDisconnected += OnServerSessionDisconnected;
        await server.StartAsync();
        _server = new TcpSessionServerAdapter(server);
        break;
      }
      case EndpointKind.UdpServer:
      {
        var server = new UdpSessionServer(ParseAddress(_profile.LocalHost), (ushort)_profile.LocalPort);
        server.OnSessionConnected += OnServerSessionConnected;
        server.OnSessionDisconnected += OnServerSessionDisconnected;
        await server.StartAsync();
        _server = new UdpSessionServerAdapter(server);
        break;
      }
      case EndpointKind.NamedPipeServer:
      {
        var transport = new NamedPipeServerTransport { PipeName = _profile.PipeName };
        transport.Init();
        transport.OnDataReceived += OnRawReceived;
        transport.OnDataSent += OnRawSent;
        transport.OnStateChanged += OnTransportStateChanged;
        _transport = transport;
        if (!await transport.ConnectAsync())
        {
          throw new InvalidOperationException("命名管道服务端启动失败。");
        }

        break;
      }
    }

    // Modbus 主站：在已打开的传输上创建客户端
    if (_profile.IsModbusMaster)
    {
      if (_transport is null)
      {
        throw new InvalidOperationException("Modbus 主站需要客户端端点。");
      }

      _modbusClient = _profile.Protocol == ChannelProtocol.ModbusTcpMaster
        ? new ModbusTcpClient(_transport)
        : new ModbusRtuClient(_transport);

      _modbusClient.OnFrameSent += OnModbusFrameSent;
      _modbusClient.OnFrameReceived += OnModbusFrameReceived;
    }
  }

  private void OpenSerial()
  {
    var transport = new SerialPortTransport
    {
      PortName = _profile.PortName,
      BaudRate = _profile.BaudRate,
      DataBits = _profile.DataBits,
      Parity = ParseParity(_profile.ParityName),
      StopBits = ParseStopBits(_profile.StopBitsName),
      DtrEnable = _profile.DtrEnable,
      RtsEnable = _profile.RtsEnable,
      ReadTimeout = _profile.ReadTimeout,
      WriteTimeout = _profile.WriteTimeout
    };

    transport.Init();
    transport.OnDataReceived += OnRawReceived;
    transport.OnDataSent += OnRawSent;
    transport.OnStateChanged += OnTransportStateChanged;
    _transport = transport;

    if (!transport.ConnectAsync().GetAwaiter().GetResult())
    {
      throw new InvalidOperationException("串口打开失败。");
    }
  }

  private async Task OpenClientTransportAsync()
  {
    var transport = _transport!;
    transport.Init();
    transport.OnDataReceived += OnRawReceived;
    transport.OnDataSent += OnRawSent;
    transport.OnStateChanged += OnTransportStateChanged;

    if (!await transport.ConnectAsync())
    {
      throw new InvalidOperationException($"连接失败：{transport.GetTransportInfo()}");
    }
  }

  /// <summary>原始发送（Raw / RawServer 通道）。</summary>
  public async Task<bool> SendRawAsync(byte[] data, ITransport? session = null)
  {
    if (data.Length == 0)
    {
      return false;
    }

    if (session is not null)
    {
      using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
      using var lt = await session.LockAsync(cts.Token);
      await lt.WriteAsync(data, cts.Token);
      return true;
    }

    if (_transport is not null && _transport.IsConnected)
    {
      using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
      using var lt = await _transport.LockAsync(cts.Token);
      await lt.WriteAsync(data, cts.Token);
      return true;
    }

    return false;
  }

  /// <summary>关闭通道。</summary>
  public void Close()
  {
    if (_modbusClient is not null)
    {
      _modbusClient.OnFrameSent -= OnModbusFrameSent;
      _modbusClient.OnFrameReceived -= OnModbusFrameReceived;
      _modbusClient.Dispose();
      _modbusClient = null;
    }

    foreach (var session in _sessions)
    {
      DetachSession(session);
      session.Dispose();
    }

    _sessions.Clear();

    if (_transport is not null)
    {
      _transport.OnDataReceived -= OnRawReceived;
      _transport.OnDataSent -= OnRawSent;
      _transport.OnStateChanged -= OnTransportStateChanged;

      if (_transport.IsConnected)
      {
        _ = _transport.DisconnectAsync();
      }

      _transport.Dispose();
      _transport = null;
    }

    if (_server is not null)
    {
      _ = _server.StopAsync();
      _server.Dispose();
      _server = null;
    }

    IsOpen = false;
    StateChanged?.Invoke();
  }

  public void Dispose() => Close();

  #region 事件转发

  private void OnRawReceived(ITransport sender, DataReceivedEventArgs e)
  {
    var data = Flatten(e.Data);
    if (data.Length > 0)
    {
      FrameBus.Instance.Publish(_profile.Name, false, data);
    }
  }

  private void OnRawSent(ITransport sender, ReadOnlyMemory<byte> data)
  {
    if (!data.IsEmpty)
    {
      FrameBus.Instance.Publish(_profile.Name, true, data.ToArray());
    }
  }

  private void OnModbusFrameSent(IModbusClient sender, ReadOnlyMemory<byte> data)
  {
    if (!data.IsEmpty)
    {
      FrameBus.Instance.Publish(_profile.Name, true, data.ToArray());
    }
  }

  private void OnModbusFrameReceived(IModbusClient sender, ReadOnlyMemory<byte> data)
  {
    if (!data.IsEmpty)
    {
      FrameBus.Instance.Publish(_profile.Name, false, data.ToArray());
    }
  }

  private void OnTransportStateChanged(ITransport sender, TransportState state)
  {
    if (state == TransportState.Disconnected)
    {
      IsOpen = false;
      StateChanged?.Invoke();
    }
  }

  private void OnServerSessionConnected(ITransport session)
  {
    AttachSession(session);
    _sessions.Add(session);
    StateChanged?.Invoke();
  }

  private void OnServerSessionDisconnected(ITransport session)
  {
    DetachSession(session);
    _sessions.Remove(session);
    StateChanged?.Invoke();
  }

  private void AttachSession(ITransport session)
  {
    session.OnDataReceived += OnSessionReceived;
    session.OnDataSent += OnSessionSent;
  }

  private void DetachSession(ITransport session)
  {
    session.OnDataReceived -= OnSessionReceived;
    session.OnDataSent -= OnSessionSent;
  }

  private void OnSessionReceived(ITransport sender, DataReceivedEventArgs e)
  {
    var data = Flatten(e.Data);
    if (data.Length > 0)
    {
      FrameBus.Instance.Publish(_profile.Name, false, data);
    }
  }

  private void OnSessionSent(ITransport sender, ReadOnlyMemory<byte> data)
  {
    if (!data.IsEmpty)
    {
      FrameBus.Instance.Publish(_profile.Name, true, data.ToArray());
    }
  }

  private static byte[] Flatten(in Sb.Extensions.System.Buffers.RingBufferMemory<byte> window)
  {
    if (window.Second.IsEmpty)
    {
      return window.First.Span.ToArray();
    }

    var result = new byte[window.Length];
    window.First.Span.CopyTo(result);
    window.Second.Span.CopyTo(result.AsSpan(window.First.Length));
    return result;
  }

  #endregion

  #region 解析

  private static IPAddress ParseAddress(string text) =>
    IPAddress.TryParse(text, out var address)
      ? address
      : throw new InvalidOperationException($"地址无效：{text}");

  private static Parity ParseParity(string name) => name switch
  {
    "Odd" => Parity.Odd,
    "Even" => Parity.Even,
    "Mark" => Parity.Mark,
    "Space" => Parity.Space,
    _ => Parity.None
  };

  private static StopBits ParseStopBits(string name) => name switch
  {
    "None" => StopBits.None,
    "2" => StopBits.Two,
    "1.5" => StopBits.OnePointFive,
    _ => StopBits.One
  };

  #endregion

  /// <summary>TcpSessionServer 的 IModbusTransportServer 适配（仅启停）。</summary>
  private sealed class TcpSessionServerAdapter(TcpSessionServer server) : IModbusTransportServer
  {
    public bool IsListening => server.IsListening;

    public int SessionCount => server.SessionCount;

    public TryParseFrameDelegate FrameParser
    {
      set { }
    }

    public void RegisterStation(byte stationId, System.Threading.Channels.ChannelWriter<ModbusFrameMessage> writer) { }

    public void UnregisterStation(byte stationId) { }

    public ValueTask StartAsync(CancellationToken ct = default) => server.StartAsync(ct);

    public ValueTask StopAsync(CancellationToken ct = default) => server.StopAsync(ct);

    public event Action<ITransport>? OnSessionConnected
    {
      add => server.OnSessionConnected += value;
      remove => server.OnSessionConnected -= value;
    }

    public event Action<ITransport>? OnSessionDisconnected
    {
      add => server.OnSessionDisconnected += value;
      remove => server.OnSessionDisconnected -= value;
    }

    public void Dispose() => server.Dispose();
  }

  /// <summary>UdpSessionServer 的 IModbusTransportServer 适配（仅启停）。</summary>
  private sealed class UdpSessionServerAdapter(UdpSessionServer server) : IModbusTransportServer
  {
    public bool IsListening => server.IsListening;

    public int SessionCount => server.SessionCount;

    public TryParseFrameDelegate FrameParser
    {
      set { }
    }

    public void RegisterStation(byte stationId, System.Threading.Channels.ChannelWriter<ModbusFrameMessage> writer) { }

    public void UnregisterStation(byte stationId) { }

    public ValueTask StartAsync(CancellationToken ct = default) => server.StartAsync(ct);

    public ValueTask StopAsync(CancellationToken ct = default) => server.StopAsync(ct);

    public event Action<ITransport>? OnSessionConnected
    {
      add => server.OnSessionConnected += value;
      remove => server.OnSessionConnected -= value;
    }

    public event Action<ITransport>? OnSessionDisconnected
    {
      add => server.OnSessionDisconnected += value;
      remove => server.OnSessionDisconnected -= value;
    }

    public void Dispose() => server.Dispose();
  }
}

/// <summary>通道管理器：配置增删改、运行时启停、状态查询；配置随应用设置持久化。</summary>
public sealed class ChannelManager
{
  private readonly Dictionary<Guid, ChannelRuntime> _runtimes = [];
  private readonly AppSettings _settings;

  public ChannelManager(AppSettings settings)
  {
    _settings = settings;
    if (settings.Channels.Count == 0)
    {
      settings.Channels.Add(new ChannelProfile { Name = "串口通道", Endpoint = EndpointKind.Serial });
      settings.Channels.Add(new ChannelProfile
      {
        Name = "Modbus RTU",
        Endpoint = EndpointKind.Serial,
        Protocol = ChannelProtocol.ModbusRtuMaster
      });
      settings.Channels.Add(new ChannelProfile
      {
        Name = "Modbus TCP",
        Endpoint = EndpointKind.TcpClient,
        Protocol = ChannelProtocol.ModbusTcpMaster
      });
    }

    foreach (var profile in settings.Channels)
    {
      Profiles.Add(profile);
    }
  }

  /// <summary>全部通道配置。</summary>
  public ObservableCollection<ChannelProfile> Profiles { get; } = [];

  /// <summary>配置或运行时状态变化。</summary>
  public event Action? Changed;

  private void NotifyChanged()
  {
    _settings.Channels = [.. Profiles];
    Changed?.Invoke();
  }

  /// <summary>添加通道。</summary>
  public ChannelProfile Add()
  {
    var profile = new ChannelProfile { Name = $"通道 {Profiles.Count + 1}" };
    Profiles.Add(profile);
    NotifyChanged();
    return profile;
  }

  /// <summary>删除通道（先关闭）。</summary>
  public void Remove(ChannelProfile profile)
  {
    CloseAsync(profile).GetAwaiter().GetResult();
    _runtimes.Remove(profile.Id);
    Profiles.Remove(profile);
    NotifyChanged();
  }

  /// <summary>复制通道。</summary>
  public ChannelProfile Copy(ChannelProfile profile)
  {
    var copy = profile.Clone();
    Profiles.Insert(Profiles.IndexOf(profile) + 1, copy);
    NotifyChanged();
    return copy;
  }

  /// <summary>获取运行时（按需创建）。</summary>
  public ChannelRuntime GetRuntime(ChannelProfile profile)
  {
    if (!_runtimes.TryGetValue(profile.Id, out var runtime))
    {
      runtime = profile.CreateRuntime();
      _runtimes[profile.Id] = runtime;
    }

    return runtime;
  }

  /// <summary>打开通道。</summary>
  public async Task<bool> OpenAsync(ChannelProfile profile)
  {
    var runtime = GetRuntime(profile);
    var ok = await runtime.OpenAsync();
    NotifyChanged();
    return ok;
  }

  /// <summary>关闭通道。</summary>
  public Task CloseAsync(ChannelProfile profile)
  {
    if (_runtimes.TryGetValue(profile.Id, out var runtime))
    {
      runtime.Close();
    }

    NotifyChanged();
    return Task.CompletedTask;
  }

  /// <summary>通道是否已打开。</summary>
  public bool IsOpen(ChannelProfile profile) =>
    _runtimes.TryGetValue(profile.Id, out var runtime) && runtime.IsOpen;

  /// <summary>关闭全部通道。</summary>
  public void CloseAll()
  {
    foreach (var runtime in _runtimes.Values)
    {
      runtime.Close();
    }
  }
}
