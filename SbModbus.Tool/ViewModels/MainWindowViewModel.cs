using System.Diagnostics;
using Avalonia;
using Avalonia.Styling;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using SbModbus.Tool.Infrastructure;
using SbModbus.Tool.ViewModels.Pages;

namespace SbModbus.Tool.ViewModels;

/// <summary>页面标识。</summary>
public enum PageKey
{
  Serial,
  ModbusClient,
  ModbusServer
}

/// <summary>主窗口：侧边导航、主题切换、日志目录入口。</summary>
public partial class MainWindowViewModel : ObservableObject, IDisposable
{
  private readonly AppSettings _settings;
  private readonly Dictionary<PageKey, ObservableObject> _pages = [];

  public MainWindowViewModel()
  {
    _settings = App.Services.GetRequiredService<AppSettings>();
    CurrentTheme = _settings.Theme;
    ApplyTheme(CurrentTheme);
    CurrentPage = GetPage(PageKey.Serial);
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
        PageKey.ModbusClient => App.Services.GetRequiredService<ModbusClientPageViewModel>(),
        PageKey.ModbusServer => App.Services.GetRequiredService<ModbusServerPageViewModel>(),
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

    Application.Current.RequestedThemeVariant = theme == "Light" ? ThemeVariant.Light : ThemeVariant.Dark;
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

    _pages.Clear();
  }
}
