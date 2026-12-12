using System.Collections.ObjectModel;
using System.ComponentModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using SbModbus.Tool.HHD;
using SbModbus.Tool.Localization;

namespace SbModbus.Tool.ViewModels.Pages;

/// <summary>虚拟串口页：HHD 端口对的创建、删除与安装引导（不随包分发任何 HHD 组件）。</summary>
public sealed partial class VirtualSerialPageViewModel : PageViewModelBase
{
  private readonly HhdVirtualSerialService _service;

  private bool _isInstalled;

  private bool _isFreeEdition;

  private bool _isAdministrator;

  private bool _isLoading;

  private int _newAppPort = 3;

  private int _newExternalPort = 4;

  private string _newAlias = string.Empty;

  private bool _newEmulateBaudrate;

  private string _status = string.Empty;

  /// <summary>创建页面。</summary>
  /// <param name="service">HHD 服务。</param>
  public VirtualSerialPageViewModel(HhdVirtualSerialService service)
  {
    _service = service;
    RefreshInstallation();
    VirtualSerialLang.Instance.PropertyChanged += OnLanguageChanged;
  }

  /// <inheritdoc />
  public override string Title => VirtualSerialLang.Instance.Page_Title;

  /// <inheritdoc />
  public override string Subtitle => VirtualSerialLang.Instance.Page_Subtitle;

  /// <summary>端口对列表。</summary>
  public ObservableCollection<HhdPortInfo> Pairs { get; } = [];

  /// <summary>官方免费版下载页。</summary>
  public static string DownloadUrl => HhdVirtualSerialService.DownloadUrl;

  /// <summary>是否已安装 HHD。</summary>
  public bool IsInstalled
  {
    get => _isInstalled;
    private set
    {
      _isInstalled = value;
      OnPropertyChanged();
      OnPropertyChanged(nameof(IsNotInstalled));
    }
  }

  /// <summary>是否未安装 HHD。</summary>
  public bool IsNotInstalled => !_isInstalled;

  /// <summary>是否免费版。</summary>
  public bool IsFreeEdition
  {
    get => _isFreeEdition;
    private set
    {
      _isFreeEdition = value;
      OnPropertyChanged();
    }
  }

  /// <summary>当前进程是否是管理员。</summary>
  public bool IsAdministrator
  {
    get => _isAdministrator;
    private set
    {
      _isAdministrator = value;
      OnPropertyChanged();
      OnPropertyChanged(nameof(NeedsAdministrator));
    }
  }

  /// <summary>是否需要管理员权限提示。</summary>
  public bool NeedsAdministrator => !_isAdministrator;

  /// <summary>是否正在加载端口列表。</summary>
  public bool IsLoading
  {
    get => _isLoading;
    private set
    {
      _isLoading = value;
      OnPropertyChanged();
    }
  }

  /// <summary>安装状态文本。</summary>
  public string InstallationText => _isInstalled
    ? (_isFreeEdition ? VirtualSerialLang.Instance.Status_Installed + " · Free" : VirtualSerialLang.Instance.Status_Installed)
    : VirtualSerialLang.Instance.Status_NotInstalled;

  /// <summary>新建端口对的应用侧 COM 号。</summary>
  public int NewAppPort
  {
    get => _newAppPort;
    set
    {
      _newAppPort = value;
      OnPropertyChanged();
    }
  }

  /// <summary>新建端口对的外部侧 COM 号。</summary>
  public int NewExternalPort
  {
    get => _newExternalPort;
    set
    {
      _newExternalPort = value;
      OnPropertyChanged();
    }
  }

  /// <summary>新建端口对的备注名。</summary>
  public string NewAlias
  {
    get => _newAlias;
    set
    {
      _newAlias = value;
      OnPropertyChanged();
    }
  }

  /// <summary>是否模拟波特率。</summary>
  public bool NewEmulateBaudrate
  {
    get => _newEmulateBaudrate;
    set
    {
      _newEmulateBaudrate = value;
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

  /// <summary>重新检测安装并刷新端口对。</summary>
  /// <returns>刷新任务。</returns>
  [RelayCommand]
  private async Task RefreshAsync()
  {
    _service.Refresh();
    RefreshInstallation();
    await LoadPairsAsync().ConfigureAwait(true);
  }

  /// <summary>打开官方下载页。</summary>
  [RelayCommand]
  private void OpenDownloadPage()
  {
    Status = _service.OpenDownloadPage()
      ? DownloadUrl
      : VirtualSerialLang.Instance.Error_OpenGuiFailed;
  }

  /// <summary>打开 HHD 图形配置工具。</summary>
  [RelayCommand]
  private void OpenGui()
  {
    if (!_service.OpenGui())
    {
      Status = VirtualSerialLang.Instance.FormatError_OpenGuiFailed(VirtualSerialLang.Instance.Status_GuiGuide);
    }
  }

  /// <summary>创建端口对。</summary>
  /// <returns>创建任务。</returns>
  [RelayCommand]
  private async Task CreatePairAsync()
  {
    if (!_isInstalled)
    {
      Status = VirtualSerialLang.Instance.Error_NotInstalled;
      return;
    }

    IsLoading = true;
    try
    {
      var result = await _service
        .CreatePairAsync(_newAppPort, _newExternalPort, _newAlias, _newEmulateBaudrate)
        .ConfigureAwait(true);

      Status = result.Success
        ? result.Message
        : VirtualSerialLang.Instance.FormatError_CreateFailed(result.Message);
      await LoadPairsAsync().ConfigureAwait(true);
    }
    finally
    {
      IsLoading = false;
    }
  }

  /// <summary>删除端口对。</summary>
  /// <param name="pair">端口对。</param>
  /// <returns>删除任务。</returns>
  [RelayCommand]
  private async Task DeletePairAsync(HhdPortInfo? pair)
  {
    if (pair is null)
    {
      return;
    }

    IsLoading = true;
    try
    {
      var result = await _service.DeletePairAsync(pair.Port, pair.BridgePort).ConfigureAwait(true);
      Status = result.Success
        ? result.Message
        : VirtualSerialLang.Instance.FormatError_RemoveFailed(result.Message);
      await LoadPairsAsync().ConfigureAwait(true);
    }
    finally
    {
      IsLoading = false;
    }
  }

  /// <summary>语言切换后刷新文案。</summary>
  public override void NotifyLocalization()
  {
    OnPropertyChanged(nameof(Title));
    OnPropertyChanged(nameof(Subtitle));
    OnPropertyChanged(nameof(InstallationText));
  }

  /// <inheritdoc />
  public override void OnNavigatedTo()
  {
    _service.Refresh();
    RefreshInstallation();
    _ = LoadPairsAsync();
  }

  private void RefreshInstallation()
  {
    IsInstalled = _service.IsInstalled;
    IsFreeEdition = _service.IsFreeEdition;
    IsAdministrator = HhdVirtualSerialService.IsAdministrator;
    OnPropertyChanged(nameof(InstallationText));
  }

  private async Task LoadPairsAsync()
  {
    if (!_isInstalled)
    {
      Pairs.Clear();
      return;
    }

    IsLoading = true;
    try
    {
      var ports = await _service.ListAsync().ConfigureAwait(true);
      Pairs.Clear();

      // 每对端口只显示一次：以应用侧（Port < BridgePort）为主显示。
      foreach (var port in ports.Where(port => port.BridgePort > 0 && port.Port < port.BridgePort)
                 .OrderBy(port => port.Port))
      {
        Pairs.Add(port);
      }
    }
    finally
    {
      IsLoading = false;
    }
  }

  private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (string.Equals(e.PropertyName, nameof(VirtualSerialLang.Page_Title), StringComparison.Ordinal))
    {
      NotifyLocalization();
    }
  }
}
