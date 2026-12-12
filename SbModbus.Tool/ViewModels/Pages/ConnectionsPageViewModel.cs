using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO.Ports;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using SbModbus.Tool.Connections;
using SbModbus.Tool.Localization;

namespace SbModbus.Tool.ViewModels.Pages;

/// <summary>连接管理页：统一管理通道档案，功能页按协议身份打开。</summary>
public sealed partial class ConnectionsPageViewModel : PageViewModelBase, IDisposable
{
  private readonly IChannelManager _channels;

  private readonly Configuration.SettingsService _settings;

  private bool _loadingSelection;

  private ChannelProfile? _selectedChannel;

  private bool _isBusy;

  private string _statusMessage = string.Empty;

  /// <summary>创建页面。</summary>
  /// <param name="channels">通道管理。</param>
  /// <param name="settings">配置服务。</param>
  public ConnectionsPageViewModel(IChannelManager channels, Configuration.SettingsService settings)
  {
    _channels = channels;
    _settings = settings;
    _channels.StateChanged += OnChannelStateChanged;

    RefreshChannels();
    RefreshSerialPorts();
    SelectedChannel = Channels.FirstOrDefault();
    Resources.PropertyChanged += OnLanguageChanged;
  }

  /// <inheritdoc />
  public override string Title => Lang.Instance.Nav_Connections;

  /// <inheritdoc />
  public override string Subtitle => Lang.Instance.Page_ConnectionsSubtitle;

  /// <summary>语言类（用于订阅语言切换）。</summary>
  private static Lang Resources => Lang.Instance;

  /// <summary>通道列表。</summary>
  public ObservableCollection<ChannelItem> Channels { get; } = [];

  /// <summary>可选串口。</summary>
  public ObservableCollection<string> SerialPorts { get; } = [];

  /// <summary>选中通道的包装项。</summary>
  public ChannelItem? SelectedChannel
  {
    get => Channels.FirstOrDefault(item => item.Profile.Id == _selectedChannel?.Id);
    set
    {
      if (value is null)
      {
        return;
      }

      _selectedChannel = value.Profile;
      LoadFromProfile(value.Profile);
      OnPropertyChanged();
      OnPropertyChanged(nameof(HasSelection));
      OnPropertyChanged(nameof(HasNoSelection));
      OnPropertyChanged(nameof(SelectedState));
    }
  }

  /// <summary>是否有选中通道。</summary>
  public bool HasSelection => _selectedChannel is not null;

  /// <summary>是否没有选中通道。</summary>
  public bool HasNoSelection => !HasSelection;

  /// <summary>是否正在执行打开/关闭等操作。</summary>
  public bool IsBusy
  {
    get => _isBusy;
    private set
    {
      _isBusy = value;
      OnPropertyChanged();
    }
  }

  /// <summary>操作结果提示。</summary>
  public string StatusMessage
  {
    get => _statusMessage;
    private set
    {
      _statusMessage = value;
      OnPropertyChanged();
      OnPropertyChanged(nameof(HasStatusMessage));
    }
  }

  /// <summary>是否有操作结果提示。</summary>
  public bool HasStatusMessage => !string.IsNullOrEmpty(_statusMessage);

  /// <summary>选中通道的当前状态文本。</summary>
  public string SelectedState
  {
    get
    {
      if (_selectedChannel is null)
      {
        return string.Empty;
      }

      return _channels.GetState(_selectedChannel.Id) switch
      {
        ChannelState.Open => Lang.Instance.Connections_StateOpen,
        ChannelState.Opening => Lang.Instance.Connections_StateOpening,
        ChannelState.Faulted => Lang.Instance.Connections_StateFaulted,
        _ => Lang.Instance.Connections_StateClosed
      };
    }
  }

  /// <summary>协议名列表。</summary>
  public string[] ProtocolNames =>
  [
    Lang.Instance.Connections_ProtocolRaw,
    Lang.Instance.Connections_ProtocolRawServer,
    Lang.Instance.Connections_ProtocolModbusRtuMaster,
    Lang.Instance.Connections_ProtocolModbusTcpMaster
  ];

  /// <summary>客户端端点类型名列表。</summary>
  public string[] EndpointKindNames =>
  [
    Lang.Instance.Connections_TransportSerial,
    Lang.Instance.Connections_TransportTcp,
    Lang.Instance.Connections_TransportUdp,
    Lang.Instance.Connections_TransportNamedPipe,
    Lang.Instance.Connections_TransportUds
  ];

  /// <summary>校验位名列表。</summary>
  public string[] ParityNames =>
  [
    Lang.Instance.Connections_ParityNone,
    Lang.Instance.Connections_ParityOdd,
    Lang.Instance.Connections_ParityEven,
    Lang.Instance.Connections_ParityMark,
    Lang.Instance.Connections_ParitySpace
  ];

  /// <summary>停止位名列表。</summary>
  public string[] StopBitNames =>
    [Lang.Instance.Connections_StopOne, Lang.Instance.Connections_StopOnePointFive, Lang.Instance.Connections_StopTwo];

  /// <summary>流控名列表。</summary>
  public string[] HandshakeNames =>
  [
    Lang.Instance.Connections_HandshakeNone,
    Lang.Instance.Connections_HandshakeXOnXOff,
    Lang.Instance.Connections_HandshakeRts,
    Lang.Instance.Connections_HandshakeRtsXOnXOff
  ];

  /// <summary>数据位候选。</summary>
  public int[] DataBitOptions { get; } = [5, 6, 7, 8];

  /// <summary>通道名称。</summary>
  [ObservableProperty]
  public partial string EditName { get; set; } = string.Empty;

  /// <summary>协议下标。</summary>
  [ObservableProperty]
  public partial int ProtocolIndex { get; set; }

  /// <summary>端点类型下标（客户端）。</summary>
  [ObservableProperty]
  public partial int EndpointKindIndex { get; set; }

  /// <summary>串口名。</summary>
  [ObservableProperty]
  public partial string PortName { get; set; } = string.Empty;

  /// <summary>波特率。</summary>
  [ObservableProperty]
  public partial int BaudRate { get; set; } = 115200;

  /// <summary>校验位下标。</summary>
  [ObservableProperty]
  public partial int ParityIndex { get; set; }

  /// <summary>数据位。</summary>
  [ObservableProperty]
  public partial int DataBits { get; set; } = 8;

  /// <summary>停止位下标。</summary>
  [ObservableProperty]
  public partial int StopBitIndex { get; set; }

  /// <summary>流控下标。</summary>
  [ObservableProperty]
  public partial int HandshakeIndex { get; set; }

  /// <summary>主机地址。</summary>
  [ObservableProperty]
  public partial string Host { get; set; } = "127.0.0.1";

  /// <summary>端口。</summary>
  [ObservableProperty]
  public partial int Port { get; set; } = 502;

  /// <summary>管道名。</summary>
  [ObservableProperty]
  public partial string PipeName { get; set; } = "SbModbus";

  /// <summary>管道服务端机器名。</summary>
  [ObservableProperty]
  public partial string ServerName { get; set; } = ".";

  /// <summary>套接字路径。</summary>
  [ObservableProperty]
  public partial string SocketPath { get; set; } = string.Empty;

  /// <summary>读超时（毫秒）。</summary>
  [ObservableProperty]
  public partial int ReadTimeout { get; set; } = 2000;

  /// <summary>写超时（毫秒）。</summary>
  [ObservableProperty]
  public partial int WriteTimeout { get; set; } = 2000;

  /// <summary>启动时自动打开。</summary>
  [ObservableProperty]
  public partial bool AutoOpen { get; set; }

  /// <summary>断开后自动重连。</summary>
  [ObservableProperty]
  public partial bool AutoReconnect { get; set; } = true;

  /// <summary>服务端类型下标（RawServer 时有效）。</summary>
  [ObservableProperty]
  public partial int ServerKindIndex { get; set; }

  /// <summary>服务端绑定地址。</summary>
  [ObservableProperty]
  public partial string BindAddress { get; set; } = "0.0.0.0";

  /// <summary>服务端串口名。</summary>
  [ObservableProperty]
  public partial string ServerPortName { get; set; } = string.Empty;

  /// <summary>服务端串口波特率。</summary>
  [ObservableProperty]
  public partial int ServerBaudRate { get; set; } = 115200;

  /// <summary>是否为服务端端点。</summary>
  public bool IsServerEndpoint => ProtocolIndex == (int)ChannelProtocol.RawServer;

  /// <summary>是否为串口端点。</summary>
  public bool IsSerialEndpoint => !IsServerEndpoint && EndpointKindIndex == 0;

  /// <summary>是否为 TCP 端点。</summary>
  public bool IsTcpEndpoint => !IsServerEndpoint && EndpointKindIndex == 1;

  /// <summary>是否为 UDP 端点。</summary>
  public bool IsUdpEndpoint => !IsServerEndpoint && EndpointKindIndex == 2;

  /// <summary>是否为命名管道端点。</summary>
  public bool IsPipeEndpoint => !IsServerEndpoint && EndpointKindIndex == 3;

  /// <summary>是否为 Unix 域套接字端点。</summary>
  public bool IsUdsEndpoint => !IsServerEndpoint && EndpointKindIndex == 4;

  /// <summary>服务端类型名列表。</summary>
  public string[] ServerKindNames =>
    [Lang.Instance.Connections_ServerTcp, Lang.Instance.Connections_ServerUdp];

  /// <summary>服务端是否为串口（当前仅支持 TCP/UDP）。</summary>
  public bool IsServerSerial => false;

  /// <summary>刷新通道列表。</summary>
  [RelayCommand]
  private void RefreshChannels()
  {
    var selectedId = _selectedChannel?.Id;

    Channels.Clear();
    foreach (var profile in _channels.Profiles)
    {
      Channels.Add(new ChannelItem(profile, _channels.GetState(profile.Id)));
    }

    var restored = Channels.FirstOrDefault(item => item.Profile.Id == selectedId) ?? Channels.FirstOrDefault();
    if (restored is not null)
    {
      _selectedChannel = restored.Profile;
      LoadFromProfile(restored.Profile);
    }
    else
    {
      _selectedChannel = null;
    }

    OnPropertyChanged(nameof(SelectedChannel));
    OnPropertyChanged(nameof(HasSelection));
    OnPropertyChanged(nameof(HasNoSelection));
    OnPropertyChanged(nameof(SelectedState));
  }

  /// <summary>新建通道。</summary>
  [RelayCommand]
  private void AddChannel()
  {
    var profile = _channels.Add(ChannelProtocol.Raw);
    RefreshChannels();
    SelectedChannel = Channels.FirstOrDefault(item => item.Profile.Id == profile.Id);
  }

  /// <summary>复制选中通道。</summary>
  [RelayCommand]
  private void CopyChannel()
  {
    if (_selectedChannel is not { } source)
    {
      return;
    }

    var copy = _channels.Add(source.Protocol);
    copy.Name = source.Name + " " + Lang.Instance.Connections_CopySuffix;
    copy.Transport = source.Transport;
    copy.ServerTransport = source.ServerTransport;
    copy.AutoOpen = source.AutoOpen;
    copy.AutoReconnect = source.AutoReconnect;
    _settings.MarkDirty("channels");

    RefreshChannels();
    SelectedChannel = Channels.FirstOrDefault(item => item.Profile.Id == copy.Id);
  }

  /// <summary>删除选中通道。</summary>
  /// <returns>删除任务。</returns>
  [RelayCommand]
  private async Task RemoveChannelAsync()
  {
    if (_selectedChannel is not { } profile)
    {
      return;
    }

    await _channels.RemoveAsync(profile.Id).ConfigureAwait(true);
    _selectedChannel = null;
    RefreshChannels();
  }

  /// <summary>打开选中通道。</summary>
  /// <returns>打开任务。</returns>
  [RelayCommand]
  private async Task OpenChannelAsync()
  {
    if (_selectedChannel is not { } profile || IsBusy)
    {
      return;
    }

    IsBusy = true;
    try
    {
      ApplyToProfile();
      await _channels.OpenAsync(profile.Id, profile.Protocol).ConfigureAwait(true);
      StatusMessage = _channels.GetState(profile.Id) == ChannelState.Open ? SelectedState : _channels.GetState(profile.Id).ToString();
      RefreshChannels();
    }
    finally
    {
      IsBusy = false;
    }
  }

  /// <summary>关闭选中通道。</summary>
  /// <returns>关闭任务。</returns>
  [RelayCommand]
  private async Task CloseChannelAsync()
  {
    if (_selectedChannel is not { } profile || IsBusy)
    {
      return;
    }

    IsBusy = true;
    try
    {
      await _channels.CloseAsync(profile.Id).ConfigureAwait(true);
      StatusMessage = SelectedState;
      RefreshChannels();
    }
    finally
    {
      IsBusy = false;
    }
  }

  /// <summary>全部关闭。</summary>
  /// <returns>关闭任务。</returns>
  [RelayCommand]
  private async Task CloseAllAsync()
  {
    IsBusy = true;
    try
    {
      await _channels.CloseAllAsync().ConfigureAwait(true);
      RefreshChannels();
    }
    finally
    {
      IsBusy = false;
    }
  }

  /// <summary>刷新串口列表。</summary>
  [RelayCommand]
  private void RefreshSerialPorts()
  {
    var current = PortName;

    SerialPorts.Clear();
    try
    {
      foreach (var name in SerialPort.GetPortNames().OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
      {
        SerialPorts.Add(name);
      }
    }
    catch (Exception ex) when (ex is PlatformNotSupportedException or IOException)
    {
      // 平台不支持串口枚举时保持空列表。
    }

    if (!string.IsNullOrEmpty(current) && !SerialPorts.Contains(current))
    {
      SerialPorts.Add(current);
    }
  }

  /// <summary>保存当前编辑到通道档案。</summary>
  [RelayCommand]
  private void SaveChannel()
  {
    ApplyToProfile();
    _settings.MarkDirty("channels");
    RefreshChannels();
    StatusMessage = Lang.Instance.Common_Ready;
  }

  /// <summary>语言切换后刷新文案。</summary>
  public override void NotifyLocalization()
  {
    OnPropertyChanged(nameof(Title));
    OnPropertyChanged(nameof(Subtitle));
    OnPropertyChanged(nameof(ProtocolNames));
    OnPropertyChanged(nameof(EndpointKindNames));
    OnPropertyChanged(nameof(ServerKindNames));
    OnPropertyChanged(nameof(ParityNames));
    OnPropertyChanged(nameof(StopBitNames));
    OnPropertyChanged(nameof(HandshakeNames));
    OnPropertyChanged(nameof(SelectedState));
  }

  /// <inheritdoc />
  public void Dispose()
  {
    _channels.StateChanged -= OnChannelStateChanged;
    Resources.PropertyChanged -= OnLanguageChanged;
  }

  /// <summary>把通道档案载入编辑字段。</summary>
  private void LoadFromProfile(ChannelProfile profile)
  {
    _loadingSelection = true;
    try
    {
      EditName = profile.Name;
      ProtocolIndex = (int)profile.Protocol;
      AutoOpen = profile.AutoOpen;
      AutoReconnect = profile.AutoReconnect;

      switch (profile.Transport)
      {
        case SerialPortConfig serial:
          EndpointKindIndex = 0;
          PortName = serial.PortName;
          BaudRate = serial.BaudRate;
          ParityIndex = (int)serial.Parity;
          DataBits = serial.DataBits;
          StopBitIndex = serial.StopBits switch
          {
            StopBits.OnePointFive => 1,
            StopBits.Two => 2,
            _ => 0
          };
          HandshakeIndex = (int)serial.Handshake;
          ReadTimeout = serial.ReadTimeout;
          WriteTimeout = serial.WriteTimeout;
          break;
        case TcpConfig tcp:
          EndpointKindIndex = 1;
          Host = tcp.Host;
          Port = tcp.Port;
          ReadTimeout = tcp.ReadTimeout;
          WriteTimeout = tcp.WriteTimeout;
          break;
        case UdpConfig udp:
          EndpointKindIndex = 2;
          Host = udp.Host;
          Port = udp.Port;
          ReadTimeout = udp.ReadTimeout;
          WriteTimeout = udp.WriteTimeout;
          break;
        case NamedPipeConfig pipe:
          EndpointKindIndex = 3;
          PipeName = pipe.PipeName;
          ServerName = pipe.ServerName;
          ReadTimeout = pipe.ReadTimeout;
          WriteTimeout = pipe.WriteTimeout;
          break;
        case UdsConfig uds:
          EndpointKindIndex = 4;
          SocketPath = uds.SocketPath;
          ReadTimeout = uds.ReadTimeout;
          WriteTimeout = uds.WriteTimeout;
          break;
      }

      if (profile.ServerTransport is { } server)
      {
        ServerKindIndex = server.Kind == ServerTransportKind.Udp ? 1 : 0;
        BindAddress = server.BindAddress;
        Port = server.Port;
        ServerPortName = server.PortName;
        ServerBaudRate = server.BaudRate;
      }
    }
    finally
    {
      _loadingSelection = false;
    }

    RaiseEndpointVisibility();
  }

  /// <summary>把编辑字段写回通道档案。</summary>
  private void ApplyToProfile()
  {
    if (_selectedChannel is not { } profile || _loadingSelection)
    {
      return;
    }

    profile.Name = string.IsNullOrWhiteSpace(EditName) ? profile.Name : EditName.Trim();
    profile.Protocol = (ChannelProtocol)Math.Clamp(ProtocolIndex, 0, 3);
    profile.AutoOpen = AutoOpen;
    profile.AutoReconnect = AutoReconnect;

    if (profile.Protocol == ChannelProtocol.RawServer)
    {
      profile.Transport = null;
      profile.ServerTransport = new ServerTransportConfig
      {
        Kind = ServerKindIndex == 1 ? ServerTransportKind.Udp : ServerTransportKind.Tcp,
        BindAddress = BindAddress,
        Port = Port,
        PortName = ServerPortName,
        BaudRate = ServerBaudRate
      };
      return;
    }

    profile.ServerTransport = null;
    profile.Transport = EndpointKindIndex switch
    {
      1 => new TcpConfig { Host = Host, Port = checked((ushort)Math.Clamp(Port, 1, 65535)), ReadTimeout = ReadTimeout, WriteTimeout = WriteTimeout },
      2 => new UdpConfig { Host = Host, Port = checked((ushort)Math.Clamp(Port, 1, 65535)), ReadTimeout = ReadTimeout, WriteTimeout = WriteTimeout },
      3 => new NamedPipeConfig { PipeName = PipeName, ServerName = ServerName, ReadTimeout = ReadTimeout, WriteTimeout = WriteTimeout },
      4 => new UdsConfig { SocketPath = SocketPath, ReadTimeout = ReadTimeout, WriteTimeout = WriteTimeout },
      _ => new SerialPortConfig
      {
        PortName = PortName,
        BaudRate = BaudRate,
        Parity = (Parity)Math.Clamp(ParityIndex, 0, 4),
        DataBits = DataBits,
        StopBits = StopBitIndex switch
        {
          1 => StopBits.OnePointFive,
          2 => StopBits.Two,
          _ => StopBits.One
        },
        Handshake = (Handshake)Math.Clamp(HandshakeIndex, 0, 3),
        ReadTimeout = ReadTimeout,
        WriteTimeout = WriteTimeout
      }
    };
  }

  private void RaiseEndpointVisibility()
  {
    OnPropertyChanged(nameof(IsServerEndpoint));
    OnPropertyChanged(nameof(IsSerialEndpoint));
    OnPropertyChanged(nameof(IsTcpEndpoint));
    OnPropertyChanged(nameof(IsUdpEndpoint));
    OnPropertyChanged(nameof(IsPipeEndpoint));
    OnPropertyChanged(nameof(IsUdsEndpoint));
    OnPropertyChanged(nameof(IsServerSerial));
  }

  partial void OnProtocolIndexChanged(int value)
  {
    RaiseEndpointVisibility();
    ApplyToProfile();
  }

  partial void OnEndpointKindIndexChanged(int value)
  {
    RaiseEndpointVisibility();
    ApplyToProfile();
  }

  partial void OnEditNameChanged(string value) => ApplyToProfile();

  partial void OnPortNameChanged(string value) => ApplyToProfile();

  partial void OnBaudRateChanged(int value) => ApplyToProfile();

  partial void OnParityIndexChanged(int value) => ApplyToProfile();

  partial void OnDataBitsChanged(int value) => ApplyToProfile();

  partial void OnStopBitIndexChanged(int value) => ApplyToProfile();

  partial void OnHandshakeIndexChanged(int value) => ApplyToProfile();

  partial void OnHostChanged(string value) => ApplyToProfile();

  partial void OnPortChanged(int value) => ApplyToProfile();

  partial void OnPipeNameChanged(string value) => ApplyToProfile();

  partial void OnServerNameChanged(string value) => ApplyToProfile();

  partial void OnSocketPathChanged(string value) => ApplyToProfile();

  partial void OnReadTimeoutChanged(int value) => ApplyToProfile();

  partial void OnWriteTimeoutChanged(int value) => ApplyToProfile();

  partial void OnAutoOpenChanged(bool value) => ApplyToProfile();

  partial void OnAutoReconnectChanged(bool value) => ApplyToProfile();

  partial void OnServerKindIndexChanged(int value) => ApplyToProfile();

  partial void OnBindAddressChanged(string value) => ApplyToProfile();

  partial void OnServerPortNameChanged(string value) => ApplyToProfile();

  partial void OnServerBaudRateChanged(int value) => ApplyToProfile();

  private void OnChannelStateChanged(object? sender, ChannelStateChangedEventArgs e)
  {
    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
      var item = Channels.FirstOrDefault(channel => channel.Profile.Id == e.ChannelId);
      item?.RefreshState(e.State, e.Message);
      OnPropertyChanged(nameof(SelectedState));
    });
  }

  private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (string.Equals(e.PropertyName, nameof(Lang.Nav_Connections), StringComparison.Ordinal))
    {
      NotifyLocalization();
    }
  }
}

/// <summary>通道列表项：包装档案与运行状态。</summary>
public sealed class ChannelItem(ChannelProfile profile, ChannelState state) : ObservableObject
{
  /// <summary>通道档案。</summary>
  public ChannelProfile Profile { get; } = profile;

  /// <summary>显示名。</summary>
  public string Name => Profile.Name;

  /// <summary>端点摘要。</summary>
  public string Summary => Profile.Protocol switch
  {
    ChannelProtocol.RawServer => Profile.ServerTransport is { } server
      ? $"{server.Kind} {server.BindAddress}:{server.Port}"
      : Profile.Protocol.ToString(),
    _ => Profile.Transport switch
    {
      SerialPortConfig serial => $"{Lang.Instance.Connections_TransportSerial} {serial.PortName} @{serial.BaudRate}",
      TcpConfig tcp => $"TCP {tcp.Host}:{tcp.Port}",
      UdpConfig udp => $"UDP {udp.Host}:{udp.Port}",
      NamedPipeConfig pipe => $"{Lang.Instance.Connections_TransportNamedPipe} {pipe.PipeName}",
      UdsConfig uds => $"UDS {uds.SocketPath}",
      _ => Profile.Protocol.ToString()
    }
  };

  /// <summary>运行状态。</summary>
  public ChannelState State { get; private set; } = state;

  /// <summary>状态字形。</summary>
  public string StateText => State switch
  {
    ChannelState.Open => "●",
    ChannelState.Opening => "◐",
    ChannelState.Faulted => "▲",
    _ => "○"
  };

  /// <summary>状态说明。</summary>
  public string? Message { get; private set; }

  /// <summary>刷新状态显示。</summary>
  /// <param name="state">新状态。</param>
  /// <param name="message">说明。</param>
  public void RefreshState(ChannelState state, string? message)
  {
    State = state;
    Message = message;
    OnPropertyChanged(nameof(State));
    OnPropertyChanged(nameof(StateText));
    OnPropertyChanged(nameof(Message));
    OnPropertyChanged(nameof(Summary));
    OnPropertyChanged(nameof(Name));
  }
}
