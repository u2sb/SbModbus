using Avalonia;
using Avalonia.Controls;
using Avalonia.Styling;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using SbModbus.Tool.Configuration;
using SbModbus.Tool.Connections;
using SbModbus.Tool.Frames;
using SbModbus.Tool.Localization;
using SbModbus.Tool.ViewModels.Pages;

// 旧页面视图模型（SbModbus.Tool.ViewModels 根命名空间）尚未删除，名称会遮蔽 Pages 下的同名类型。
using Pages = SbModbus.Tool.ViewModels.Pages;

namespace SbModbus.Tool.ViewModels.Shell;

/// <summary>外壳：导航、当前页面与状态栏；页面在启动时全部创建，报文订阅从启动起生效。</summary>
public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
  /// <summary>导航顺序：页面键与图标字形。</summary>
  private static readonly (string Key, string Glyph)[] PageOrder =
  [
    ("connections", "⇆"),
    ("serial", "⌨"),
    ("modbus", "▦"),
    ("server", "⇅"),
    ("bridge", "⇄"),
    ("vserial", "⎔"),
    ("frames", "⌁")
  ];

  private readonly LocalizationService _localization;

  private readonly SettingsService _settings;

  private readonly IChannelManager _channels;

  private readonly FrameBus _frames;

  private readonly Dictionary<string, PageViewModelBase> _pages = new(StringComparer.Ordinal);

  private readonly DispatcherTimer _statusTimer;

  private IReadOnlyList<NavItem> _navItems = [];

  private NavItem? _selectedItem;

  private PageViewModelBase? _currentPage;

  private bool _isNavCollapsed;

  private string _statusText = string.Empty;

  private string _runtimeSummary = string.Empty;

  /// <summary>创建外壳视图模型。</summary>
  /// <param name="services">服务容器，用于解析页面。</param>
  /// <param name="localization">语言服务。</param>
  /// <param name="settings">配置服务。</param>
  /// <param name="channels">通道管理（状态栏统计）。</param>
  /// <param name="frames">报文总线（状态栏统计）。</param>
  public MainWindowViewModel(
    IServiceProvider services,
    LocalizationService localization,
    SettingsService settings,
    IChannelManager channels,
    FrameBus frames)
  {
    _localization = localization;
    _settings = settings;
    _channels = channels;
    _frames = frames;
    _isNavCollapsed = settings.Settings.Appearance.NavCollapsed;

    CreatePages(services);

    NavItems = BuildNavItems();

    // 支持 SBMODBUS_START_PAGE 指定启动页：便于截图与现场直接进入某页排查。
    var startKey = Environment.GetEnvironmentVariable("SBMODBUS_START_PAGE");
    SelectedItem = NavItems.FirstOrDefault(item =>
                       string.Equals(item.Key, startKey, StringComparison.OrdinalIgnoreCase))
                   ?? NavItems[0];

    _localization.LanguageChanged += OnLanguageChanged;

    // 状态栏每秒刷新通道与帧计数，不为此订阅高频事件。
    _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
    _statusTimer.Tick += OnStatusTick;
    _statusTimer.Start();
    RefreshStatus();
  }

  /// <summary>导航项。</summary>
  public IReadOnlyList<NavItem> NavItems
  {
    get => _navItems;
    private set
    {
      _navItems = value;
      OnPropertyChanged();
    }
  }

  /// <summary>当前选中的导航项。</summary>
  public NavItem? SelectedItem
  {
    get => _selectedItem;
    set
    {
      if (ReferenceEquals(_selectedItem, value))
      {
        return;
      }

      _selectedItem = value;

      if (value is not null)
      {
        Navigate(value.Key);
      }

      OnPropertyChanged();
    }
  }

  /// <summary>当前页面。</summary>
  public PageViewModelBase? CurrentPage
  {
    get => _currentPage;
    private set
    {
      _currentPage = value;
      OnPropertyChanged();
      OnPropertyChanged(nameof(CurrentTitle));
      OnPropertyChanged(nameof(CurrentSubtitle));
    }
  }

  /// <summary>标题栏标题。</summary>
  public string CurrentTitle => CurrentPage?.Title ?? Lang.Instance.App_Title;

  /// <summary>标题栏副标题。</summary>
  public string CurrentSubtitle => CurrentPage?.Subtitle ?? string.Empty;

  /// <summary>导航是否折叠。</summary>
  public bool IsNavCollapsed
  {
    get => _isNavCollapsed;
    set
    {
      if (_isNavCollapsed == value)
      {
        return;
      }

      _isNavCollapsed = value;
      OnPropertyChanged();
      OnPropertyChanged(nameof(NavWidth));
      OnPropertyChanged(nameof(NavToggleGlyph));

      _settings.Settings.Appearance.NavCollapsed = value;
      _settings.MarkDirty("appearance");
    }
  }

  /// <summary>导航宽度：折叠与展开都取主题 token。</summary>
  public double NavWidth => IsNavCollapsed
    ? GetDimension("BestNavCollapsedWidth", 56)
    : GetDimension("BestNavWidth", 220);

  /// <summary>折叠按钮字形。</summary>
  public string NavToggleGlyph => IsNavCollapsed ? "»" : "«";

  /// <summary>状态栏左侧文案。</summary>
  public string StatusText
  {
    get => _statusText;
    private set
    {
      _statusText = value;
      OnPropertyChanged();
    }
  }

  /// <summary>状态栏中部：通道与报文计数。</summary>
  public string RuntimeSummary
  {
    get => _runtimeSummary;
    private set
    {
      _runtimeSummary = value;
      OnPropertyChanged();
    }
  }

  /// <summary>标题栏语言按钮文案。</summary>
  public static string LanguageZhLabel => Lang.Instance.Language_Zh;

  /// <summary>标题栏英文按钮文案。</summary>
  public static string LanguageEnLabel => Lang.Instance.Language_En;

  /// <summary>切换语言。</summary>
  /// <param name="culture">语言名。</param>
  [RelayCommand]
  private void SetLanguage(string? culture) => _localization.Switch(culture);

  /// <summary>切换主题。</summary>
  /// <param name="mode">light / dark / system。</param>
  [RelayCommand]
  private void SetTheme(string? mode)
  {
    var theme = mode switch
    {
      "light" => ThemeMode.Light,
      "dark" => ThemeMode.Dark,
      _ => ThemeMode.System
    };

    _settings.Settings.Appearance.Theme = theme;
    _settings.MarkDirty("appearance");
    ApplyTheme(theme);
  }

  /// <summary>折叠或展开导航。</summary>
  [RelayCommand]
  private void ToggleNav() => IsNavCollapsed = !IsNavCollapsed;

  /// <summary>把主题模式应用到应用级主题变体。</summary>
  /// <param name="mode">主题模式。</param>
  public static void ApplyTheme(ThemeMode mode)
  {
    if (Application.Current is not { } application)
    {
      return;
    }

    application.RequestedThemeVariant = mode switch
    {
      ThemeMode.Light => ThemeVariant.Light,
      ThemeMode.Dark => ThemeVariant.Dark,
      _ => ThemeVariant.Default
    };
  }

  /// <inheritdoc />
  public void Dispose()
  {
    _statusTimer.Stop();
    _statusTimer.Tick -= OnStatusTick;
    _localization.LanguageChanged -= OnLanguageChanged;
  }

  /// <summary>在 UI 线程创建全部页面：报文订阅从启动起生效，不依赖首次导航。</summary>
  /// <param name="services">服务容器。</param>
  private void CreatePages(IServiceProvider services)
  {
    _pages["connections"] = services.GetRequiredService<Pages.ConnectionsPageViewModel>();
    _pages["serial"] = services.GetRequiredService<Pages.SerialAssistantPageViewModel>();
    _pages["modbus"] = services.GetRequiredService<Pages.ModbusClientPageViewModel>();
    _pages["server"] = services.GetRequiredService<Pages.ModbusServerPageViewModel>();
    _pages["bridge"] = services.GetRequiredService<Pages.BridgePageViewModel>();
    _pages["vserial"] = services.GetRequiredService<Pages.VirtualSerialPageViewModel>();
    _pages["frames"] = services.GetRequiredService<Pages.FramesPageViewModel>();
  }

  private void Navigate(string key)
  {
    if (!_pages.TryGetValue(key, out var page))
    {
      return;
    }

    page.OnNavigatedTo();
    CurrentPage = page;
  }

  private IReadOnlyList<NavItem> BuildNavItems()
  {
    var lang = Lang.Instance;

    return PageOrder
      .Select(item => new NavItem(item.Key, item.Key switch
      {
        "connections" => lang.Nav_Connections,
        "serial" => lang.Nav_Serial,
        "modbus" => lang.Nav_Modbus,
        "server" => lang.Nav_Server,
        "bridge" => lang.Nav_Bridge,
        "vserial" => lang.Nav_Vserial,
        _ => lang.Nav_Frames
      }, item.Glyph))
      .ToArray();
  }

  private void OnStatusTick(object? sender, EventArgs e) => RefreshStatus();

  private void RefreshStatus()
  {
    var lang = Lang.Instance;
    var total = _channels.Profiles.Count;
    var open = _channels.Profiles.Count(profile => _channels.GetState(profile.Id) == ChannelState.Open);

    StatusText = lang.Common_Ready;
    RuntimeSummary =
      $"{open}/{total} {lang.Status_Channels} · {lang.Status_Frames} {_frames.Published}";
  }

  private void OnLanguageChanged(object? sender, EventArgs e)
  {
    var selectedKey = SelectedItem?.Key;

    NavItems = BuildNavItems();

    if (selectedKey is not null)
    {
      var restored = NavItems.FirstOrDefault(item => item.Key == selectedKey) ?? NavItems[0];

      // 直接改字段再通知，避免 SelectedItem 的 setter 触发一次多余导航。
      _selectedItem = restored;
      OnPropertyChanged(nameof(SelectedItem));
    }

    foreach (var page in _pages.Values)
    {
      page.NotifyLocalization();
    }

    OnPropertyChanged(nameof(CurrentTitle));
    OnPropertyChanged(nameof(CurrentSubtitle));
    OnPropertyChanged(nameof(LanguageZhLabel));
    OnPropertyChanged(nameof(LanguageEnLabel));
    RefreshStatus();
  }

  private static double GetDimension(string key, double fallback) =>
    Application.Current?.TryFindResource(key, out var value) == true && value is double size
      ? size
      : fallback;
}
