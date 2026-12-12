using System.Collections.ObjectModel;
using System.ComponentModel;

using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using SbModbus.Tool.Bridges;
using SbModbus.Tool.Configuration;
using SbModbus.Tool.Frames;
using SbModbus.Tool.Localization;

namespace SbModbus.Tool.ViewModels.Pages;

/// <summary>桥接页：独立端点之间的传输层双向转发与报文监视。</summary>
public sealed partial class BridgePageViewModel : PageViewModelBase, IDisposable
{
  private readonly BridgeManager _bridges;

  private readonly SettingsService _settings;

  private readonly FrameView _view;

  private BridgeEndpointProfile? _selectedEndpoint;

  private BridgeItem? _selectedBridge;

  private bool _isBusy;

  private string _status = string.Empty;

  /// <summary>创建页面。</summary>
  /// <param name="bridges">桥接管理。</param>
  /// <param name="settings">配置服务。</param>
  /// <param name="frames">报文总线。</param>
  /// <param name="channelNames">通道名映射。</param>
  public BridgePageViewModel(BridgeManager bridges, SettingsService settings, FrameBus frames,
    FrameChannelNames channelNames)
  {
    _bridges = bridges;
    _settings = settings;
    _bridges.Changed += OnBridgeChanged;

    _view = new FrameView(frames, settings.Settings.Frames, channelNames.Resolve);
    _view.StatsChanged += OnStatsChanged;

    RefreshEndpoints();
    RefreshBridges();
    RefreshSerialPorts();
    BridgeLang.Instance.PropertyChanged += OnLanguageChanged;
  }

  /// <inheritdoc />
  public override string Title => BridgeLang.Instance.Page_Title;

  /// <inheritdoc />
  public override string Subtitle => BridgeLang.Instance.Page_Subtitle;

  /// <summary>端点列表。</summary>
  public ObservableCollection<BridgeEndpointProfile> Endpoints { get; } = [];

  /// <summary>桥接列表。</summary>
  public ObservableCollection<BridgeItem> Bridges { get; } = [];

  /// <summary>可选串口。</summary>
  public ObservableCollection<string> SerialPorts { get; } = [];

  /// <summary>串口列表的静态视图：模板内的下拉没有 VM 上下文，直接用静态源。</summary>
  public static ObservableCollection<string> KnownSerialPorts { get; } = [];

  /// <summary>监视帧槽位。</summary>
  public IReadOnlyList<FrameSlot> Slots => _view.Slots;

  /// <summary>选中的端点。</summary>
  public BridgeEndpointProfile? SelectedEndpoint
  {
    get => _selectedEndpoint;
    set
    {
      if (ReferenceEquals(_selectedEndpoint, value))
      {
        return;
      }

      _selectedEndpoint = value;
      OnPropertyChanged();
      OnPropertyChanged(nameof(HasEndpoint));
      RaiseEndpointVisibility();
    }
  }

  /// <summary>是否有选中端点。</summary>
  public bool HasEndpoint => _selectedEndpoint is not null;

  /// <summary>选中的桥接。</summary>
  public BridgeItem? SelectedBridge
  {
    get => _selectedBridge;
    set
    {
      if (ReferenceEquals(_selectedBridge, value))
      {
        return;
      }

      _selectedBridge = value;
      OnPropertyChanged();
      OnPropertyChanged(nameof(HasBridge));
      OnPropertyChanged(nameof(CanStartStop));
    }
  }

  /// <summary>是否有选中桥接。</summary>
  public bool HasBridge => _selectedBridge is not null;

  /// <summary>是否可以启动或停止桥接。</summary>
  public bool CanStartStop => HasBridge;

  /// <summary>是否正在执行启动/停止。</summary>
  public bool IsBusy
  {
    get => _isBusy;
    private set
    {
      _isBusy = value;
      OnPropertyChanged();
    }
  }

  /// <summary>状态提示。</summary>
  public string Status
  {
    get => _status;
    private set
    {
      _status = value;
      OnPropertyChanged();
    }
  }

  /// <summary>端点类型名列表。</summary>
  public string[] EndpointKindNames =>
  [
    BridgeLang.Instance.Endpoint_KindSerial,
    BridgeLang.Instance.Endpoint_KindTcpClient,
    BridgeLang.Instance.Endpoint_KindUdpClient,
    BridgeLang.Instance.Endpoint_KindTcpServer,
    BridgeLang.Instance.Endpoint_KindUdpServer,
    BridgeLang.Instance.Endpoint_KindPipeClient,
    BridgeLang.Instance.Endpoint_KindPipeServer
  ];

  /// <summary>端点类型下拉下标。</summary>
  public int EndpointKindIndex
  {
    get => _selectedEndpoint is null ? 0 : (int)_selectedEndpoint.Kind;
    set
    {
      if (_selectedEndpoint is null || value < 0)
      {
        return;
      }

      _selectedEndpoint.Kind = (BridgeEndpointKind)value;
      _bridges.MarkDirty();
      OnPropertyChanged();
      OnPropertyChanged(nameof(SelectedEndpoint));
      RaiseEndpointVisibility();
      RefreshEndpoints();
    }
  }

  /// <summary>端点是否串口。</summary>
  public bool IsSerialEndpoint => _selectedEndpoint?.Kind == BridgeEndpointKind.Serial;

  /// <summary>端点是否网络客户端。</summary>
  public bool IsClientEndpoint =>
    _selectedEndpoint?.Kind is BridgeEndpointKind.TcpClient or BridgeEndpointKind.UdpClient;

  /// <summary>端点是否网络服务端。</summary>
  public bool IsServerEndpoint =>
    _selectedEndpoint?.Kind is BridgeEndpointKind.TcpServer or BridgeEndpointKind.UdpServer;

  /// <summary>端点是否管道。</summary>
  public bool IsPipeEndpoint =>
    _selectedEndpoint?.Kind is BridgeEndpointKind.PipeClient or BridgeEndpointKind.PipeServer;

  /// <summary>是否有桥接监视帧。</summary>
  public bool HasFrames => _view.Slots.Count > 0;

  /// <summary>桥接使用说明是否展开。</summary>
  public bool IsGuideExpanded { get; set; }

  /// <summary>新增端点。</summary>
  [RelayCommand]
  private void AddEndpoint()
  {
    SelectedEndpoint = _bridges.AddEndpoint(BridgeEndpointKind.Serial);
    RefreshEndpoints();
  }

  /// <summary>删除选中端点。</summary>
  [RelayCommand]
  private void RemoveEndpoint()
  {
    if (_selectedEndpoint is null)
    {
      return;
    }

    if (!_bridges.RemoveEndpoint(_selectedEndpoint.Id))
    {
      Status = BridgeLang.Instance.Error_EndpointReferenced;
      return;
    }

    SelectedEndpoint = null;
    RefreshEndpoints();
  }

  /// <summary>新增桥接。</summary>
  [RelayCommand]
  private void AddBridge()
  {
    var bridge = _bridges.AddBridge();
    RefreshBridges();
    SelectedBridge = Bridges.FirstOrDefault(item => item.Profile.Id == bridge.Id);
  }

  /// <summary>删除选中桥接。</summary>
  /// <returns>删除任务。</returns>
  [RelayCommand]
  private async Task RemoveBridgeAsync()
  {
    if (_selectedBridge is not { } item)
    {
      return;
    }

    await _bridges.RemoveBridgeAsync(item.Profile.Id).ConfigureAwait(true);
    SelectedBridge = null;
    RefreshBridges();
  }

  /// <summary>启动选中桥接。</summary>
  /// <returns>启动任务。</returns>
  [RelayCommand]
  private async Task StartBridgeAsync()
  {
    if (_selectedBridge is not { } item || IsBusy)
    {
      return;
    }

    IsBusy = true;
    try
    {
      var started = await _bridges.StartAsync(item.Profile.Id).ConfigureAwait(true);
      Status = started
        ? BridgeLang.Instance.Bridge_StateRunning
        : _bridges.GetMessage(item.Profile.Id) ?? BridgeLang.Instance.FormatError_StartFailed(string.Empty);
      RefreshBridges();
    }
    finally
    {
      IsBusy = false;
    }
  }

  /// <summary>停止选中桥接。</summary>
  /// <returns>停止任务。</returns>
  [RelayCommand]
  private async Task StopBridgeAsync()
  {
    if (_selectedBridge is not { } item || IsBusy)
    {
      return;
    }

    IsBusy = true;
    try
    {
      await _bridges.StopAsync(item.Profile.Id).ConfigureAwait(true);
      Status = BridgeLang.Instance.Bridge_StateStopped;
      RefreshBridges();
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
    SerialPorts.Clear();
    KnownSerialPorts.Clear();
    try
    {
      foreach (var name in System.IO.Ports.SerialPort.GetPortNames()
                 .OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
      {
        SerialPorts.Add(name);
        KnownSerialPorts.Add(name);
      }
    }
    catch (Exception ex) when (ex is PlatformNotSupportedException or IOException)
    {
      // 平台不支持串口枚举时保持空列表。
    }
  }

  /// <summary>保存端点或桥接定义。</summary>
  [RelayCommand]
  private void SaveDefinitions()
  {
    _bridges.MarkDirty();
    RefreshEndpoints();
    RefreshBridges();
    Status = Lang.Instance.Common_Ready;
  }

  /// <summary>清空桥接监视。</summary>
  [RelayCommand]
  private void ClearFrames()
  {
    _view.Clear();
    OnPropertyChanged(nameof(HasFrames));
  }

  /// <summary>语言切换后刷新文案。</summary>
  public override void NotifyLocalization()
  {
    OnPropertyChanged(nameof(Title));
    OnPropertyChanged(nameof(Subtitle));
    OnPropertyChanged(nameof(EndpointKindNames));
    RefreshBridges();
  }

  /// <inheritdoc />
  public void Dispose()
  {
    _bridges.Changed -= OnBridgeChanged;
    BridgeLang.Instance.PropertyChanged -= OnLanguageChanged;
    _view.StatsChanged -= OnStatsChanged;
    _view.Dispose();
  }

  /// <summary>重建端点列表。</summary>
  private void RefreshEndpoints()
  {
    var selectedId = _selectedEndpoint?.Id;

    Endpoints.Clear();
    foreach (var endpoint in _bridges.Endpoints)
    {
      Endpoints.Add(endpoint);
    }

    _selectedEndpoint = Endpoints.FirstOrDefault(endpoint => endpoint.Id == selectedId) ?? Endpoints.FirstOrDefault();
    OnPropertyChanged(nameof(SelectedEndpoint));
    OnPropertyChanged(nameof(HasEndpoint));
    RaiseEndpointVisibility();
  }

  /// <summary>重建桥接列表。</summary>
  private void RefreshBridges()
  {
    var selectedId = _selectedBridge?.Profile.Id;

    Bridges.Clear();
    foreach (var profile in _bridges.Bridges)
    {
      Bridges.Add(new BridgeItem(
        profile,
        _bridges.GetState(profile.Id),
        _bridges.GetMessage(profile.Id),
        _bridges.FindEndpoint(profile.EndpointAId),
        _bridges.FindEndpoint(profile.EndpointBId),
        Endpoints));
    }

    _selectedBridge = Bridges.FirstOrDefault(item => item.Profile.Id == selectedId) ?? Bridges.FirstOrDefault();
    OnPropertyChanged(nameof(SelectedBridge));
    OnPropertyChanged(nameof(HasBridge));
    OnPropertyChanged(nameof(CanStartStop));
  }

  private void RaiseEndpointVisibility()
  {
    OnPropertyChanged(nameof(IsSerialEndpoint));
    OnPropertyChanged(nameof(IsClientEndpoint));
    OnPropertyChanged(nameof(IsServerEndpoint));
    OnPropertyChanged(nameof(IsPipeEndpoint));
  }

  private void OnBridgeChanged(object? sender, BridgeChangedEventArgs e)
  {
    Dispatcher.UIThread.Post(RefreshBridges);
  }

  private void OnStatsChanged(object? sender, EventArgs e)
  {
    if (Dispatcher.UIThread.CheckAccess())
    {
      OnPropertyChanged(nameof(HasFrames));
    }
    else
    {
      Dispatcher.UIThread.Post(() => OnPropertyChanged(nameof(HasFrames)));
    }
  }

  private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (string.Equals(e.PropertyName, nameof(BridgeLang.Page_Title), StringComparison.Ordinal))
    {
      NotifyLocalization();
    }
  }
}

/// <summary>桥接列表项：定义与运行状态。</summary>
public sealed class BridgeItem(
  BridgeProfile profile,
  BridgeState state,
  string? message,
  BridgeEndpointProfile? endpointA,
  BridgeEndpointProfile? endpointB,
  IReadOnlyList<BridgeEndpointProfile> availableEndpoints) : ObservableObject
{
  private BridgeEndpointProfile? _endpointA = endpointA;

  private BridgeEndpointProfile? _endpointB = endpointB;

  /// <summary>桥接定义。</summary>
  public BridgeProfile Profile { get; } = profile;

  /// <summary>可选端点：模板内的下拉没有 VM 上下文，直接由列表项携带。</summary>
  public IReadOnlyList<BridgeEndpointProfile> AvailableEndpoints { get; } = availableEndpoints;

  /// <summary>端点 A；选择后同步写回定义。</summary>
  public BridgeEndpointProfile? EndpointA
  {
    get => _endpointA;
    set
    {
      if (SetProperty(ref _endpointA, value))
      {
        Profile.EndpointAId = value?.Id ?? Guid.Empty;
        OnPropertyChanged(nameof(Summary));
      }
    }
  }

  /// <summary>端点 B；选择后同步写回定义。</summary>
  public BridgeEndpointProfile? EndpointB
  {
    get => _endpointB;
    set
    {
      if (SetProperty(ref _endpointB, value))
      {
        Profile.EndpointBId = value?.Id ?? Guid.Empty;
        OnPropertyChanged(nameof(Summary));
      }
    }
  }

  /// <summary>状态。</summary>
  public BridgeState State { get; } = state;

  /// <summary>状态说明。</summary>
  public string? Message { get; } = message;

  /// <summary>显示名。</summary>
  public string Name => Profile.Name;

  /// <summary>状态文本。</summary>
  public string StateText => State switch
  {
    BridgeState.Running => "●",
    BridgeState.Starting => "◐",
    BridgeState.Faulted => "▲",
    _ => "○"
  };

  /// <summary>端点摘要。</summary>
  public string Summary => $"{EndpointA?.Name ?? "—"} ⇄ {EndpointB?.Name ?? "—"}";
}
