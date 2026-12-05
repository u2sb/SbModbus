using System.Diagnostics;
using Avalonia;
using Avalonia.Styling;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using SbModbus.Tool.Infrastructure;
using SbModbus.Tool.ViewModels;

namespace SbModbus.Tool.ViewModels;

/// <summary>页面标识。</summary>
public enum PageKey
{
  Connections,
  Serial,
  ModbusRtu,
  ModbusTcp,
  ModbusServer,
  Frames
}

/// <summary>主窗口：侧边导航、主题切换、日志目录入口。</summary>
public partial class MainWindowViewModel : ObservableObject, IDisposable
{
  private readonly AppSettings _settings;
  private readonly ChannelManager _channels;
  private readonly Dictionary<PageKey, ObservableObject> _pages = [];

  public MainWindowViewModel()
  {
    _settings = App.Services.GetRequiredService<AppSettings>();
    _channels = App.Services.GetRequiredService<ChannelManager>();
    CurrentTheme = _settings.Theme;
    ApplyTheme(CurrentTheme);

    // 开发/调试时可指定启动页：SBMODBUS_START_PAGE=Connections|Serial|ModbusRtu|ModbusTcp|ModbusServer|Frames
    var startPage = Enum.TryParse<PageKey>(Environment.GetEnvironmentVariable("SBMODBUS_START_PAGE"), true, out var key)
      ? key
      : PageKey.Connections;
    CurrentPageKey = startPage;
    CurrentPage = GetPage(startPage);

    // 打开标记为自动打开的通道
    foreach (var profile in _channels.Profiles.Where(p => p.AutoOpen).ToArray())
    {
      _ = _channels.OpenAsync(profile);
    }
  }

  /// <summary>当前页。</summary>
  [ObservableProperty]
  public partial PageKey CurrentPageKey { get; set; }

  /// <summary>当前页 ViewModel。</summary>
  [ObservableProperty]
  public partial ObservableObject CurrentPage { get; set; }

  /// <summary>当前主题（Light / Dark）。</summary>
  [ObservableProperty]
  public partial string CurrentTheme { get; set; }

  partial void OnCurrentPageKeyChanged(PageKey value) => CurrentPage = GetPage(value);

  private ObservableObject GetPage(PageKey key)
  {
    if (!_pages.TryGetValue(key, out var page))
    {
      page = key switch
      {
        PageKey.Connections => App.Services.GetRequiredService<ConnectionsPageViewModel>(),
        PageKey.ModbusRtu => App.Services.GetRequiredService<ModbusRtuPageViewModel>(),
        PageKey.ModbusTcp => App.Services.GetRequiredService<ModbusTcpPageViewModel>(),
        PageKey.ModbusServer => App.Services.GetRequiredService<ModbusServerPageViewModel>(),
        PageKey.Frames => App.Services.GetRequiredService<FramesPageViewModel>(),
        _ => App.Services.GetRequiredService<SerialAssistantPageViewModel>()
      };
      _pages[key] = page;
    }

    return page;
  }

  /// <summary>亮暗主题切换。</summary>
  [RelayCommand]
  private void ToggleTheme()
  {
    CurrentTheme = CurrentTheme == "Dark" ? "Light" : "Dark";
    ApplyTheme(CurrentTheme);
    _settings.Theme = CurrentTheme;
    _settings.Save();
  }

  private static void ApplyTheme(string theme)
  {
    if (Application.Current is null)
    {
      return;
    }

    Application.Current.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
  }

  /// <summary>打开帧日志目录。</summary>
  [RelayCommand]
  private void OpenLogDirectory()
  {
    var dir = FrameRecorder.LogDirPath;
    if (!Directory.Exists(dir))
    {
      Directory.CreateDirectory(dir);
    }

    if (OperatingSystem.IsWindows())
    {
      Process.Start("explorer.exe", dir);
    }
    else if (OperatingSystem.IsMacOS())
    {
      Process.Start("open", dir);
    }
    else if (OperatingSystem.IsLinux())
    {
      Process.Start("xdg-open", dir);
    }
  }

  public void Dispose()
  {
    foreach (var page in _pages.Values.OfType<IDisposable>())
    {
      page.Dispose();
    }

    _channels.CloseAll();
    _pages.Clear();
  }
}

/// <summary>Modbus RTU 客户端页（通道过滤为 RTU 主站）。</summary>
public sealed class ModbusRtuPageViewModel : ModbusClientPageViewModel
{
  public ModbusRtuPageViewModel(ChannelManager channels, AppSettings settings)
    : base(channels, settings, ChannelProtocol.ModbusRtuMaster)
  {
  }
}

/// <summary>Modbus TCP 客户端页（通道过滤为 TCP 主站）。</summary>
public sealed class ModbusTcpPageViewModel : ModbusClientPageViewModel
{
  public ModbusTcpPageViewModel(ChannelManager channels, AppSettings settings)
    : base(channels, settings, ChannelProtocol.ModbusTcpMaster)
  {
  }
}
