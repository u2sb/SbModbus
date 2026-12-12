using System.Diagnostics;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SbModbus.Tool.Configuration;
using SbModbus.Tool.Localization;
using SbModbus.Tool.ViewModels.Shell;
using SbModbus.Tool.Views.Shell;
using ZLogger;
using Zio;

namespace SbModbus.Tool.Bootstrap;

/// <summary>启动引导：文件系统 → 配置 → 宿主 → 语言与主题 → 主窗口 → 退出清理。</summary>
internal static class AppBootstrap
{
  /// <summary>应用日志保留天数；启动时删除更早的滚动文件。</summary>
  private const int LogRetentionDays = 14;

  /// <summary>单个应用日志文件滚动上限：8MB。</summary>
  private const int LogRollingSizeKB = 8 * 1024;

  private static IHost? _host;

  private static SettingsService? _settings;

  private static StartupTimeline? _timeline;

  /// <summary>初始化宿主（不创建窗口）。</summary>
  public static void Initialize()
  {
    var timeline = new StartupTimeline();

    // 配置、日志都以程序目录为文件系统根，必须最先注册。
    SbZio.Initialize();

    _settings = SettingsService.Load();

    // 诊断用：SBMODBUS_LANGUAGE / SBMODBUS_THEME 覆盖本次启动的语言与主题，便于截图核对。
    var languageOverride = Environment.GetEnvironmentVariable("SBMODBUS_LANGUAGE");
    if (!string.IsNullOrWhiteSpace(languageOverride))
    {
      _settings.Settings.Appearance.Language = languageOverride;
    }

    var themeOverride = Environment.GetEnvironmentVariable("SBMODBUS_THEME");
    if (!string.IsNullOrWhiteSpace(themeOverride))
    {
      _settings.Settings.Appearance.Theme = themeOverride.ToLowerInvariant() switch
      {
        "light" => ThemeMode.Light,
        "dark" => ThemeMode.Dark,
        _ => ThemeMode.System
      };
    }

    timeline.Mark("配置");

    var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
    {
      Args = [],
      ApplicationName = "SbModbus.Tool"
    });

    ConfigureLogging(builder.Logging);
    ServiceRegistration.Configure(builder.Services, _settings);
    _host = builder.Build();
    timeline.Mark("宿主");

    _settings.AttachLogger(_host.Services.GetRequiredService<ILogger<SettingsService>>());

    if (_settings.NeedsInitialSave)
    {
      _settings.MarkDirty("init");
    }

    _timeline = timeline;
  }

  /// <summary>启动宿主并显示主窗口。</summary>
  public static void Start()
  {
    var host = _host ?? throw new InvalidOperationException("宿主尚未初始化。");
    var settings = _settings ?? throw new InvalidOperationException("宿主尚未初始化。");
    var timeline = _timeline ?? new StartupTimeline();

    // Host 启动放到线程池并等待完成：UI 线程上同步等待会因延续回发而死锁。
    Task.Run(() => host.StartAsync()).GetAwaiter().GetResult();
    timeline.Mark("Host 启动");

    // 语言必须先于页面创建：页面标题在构造时按当前语言取值。
    host.Services.GetRequiredService<LocalizationService>().Initialize();
    MainWindowViewModel.ApplyTheme(settings.Settings.Appearance.Theme);
    timeline.Mark("语言与主题");

    if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
    {
      desktop.MainWindow = new MainWindow
      {
        DataContext = host.Services.GetRequiredService<MainWindowViewModel>()
      };
    }

    timeline.Mark("主窗口");

    // 诊断用：SBMODBUS_SELF_TEST=1 启动即注入合成帧核对实时显示；=2 注入后再清空核对清空语义。
    var selfTest = Environment.GetEnvironmentVariable("SBMODBUS_SELF_TEST");
    if (selfTest is "1" or "2")
    {
      var source = host.Services.GetRequiredService<Frames.SyntheticFrameSource>();
      _ = Task.Run(async () =>
      {
        await source.RunAsync(2000, TimeSpan.FromSeconds(1), 4).ConfigureAwait(false);
        if (selfTest == "2")
        {
          await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
          var frames = host.Services.GetRequiredService<ViewModels.Pages.FramesPageViewModel>();
          Avalonia.Threading.Dispatcher.UIThread.Post(() => frames.ClearCommand.Execute(null));
        }
      });
    }

    var startupLogger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Bootstrap");
    startupLogger.LogInformation("启动完成：{Summary}", timeline.Summary);
    startupLogger.LogInformation("界面语言：{Culture}，文案目录：{Directory}，导航首项：{Nav}",
      LangManager.CurrentCulture, LangBase.ContentDirectory, Lang.Instance.Nav_Connections);
  }

  /// <summary>停止宿主并排空配置；重复调用无副作用。</summary>
  public static void Shutdown()
  {
    var host = _host;
    var settings = _settings;
    _host = null;
    _settings = null;

    if (host is null)
    {
      return;
    }

    try
    {
      Task.Run(async () =>
      {
        await host.StopAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);

        if (settings is not null)
        {
          await settings.FlushAsync().ConfigureAwait(true);
        }

        if (host is IAsyncDisposable asyncDisposable)
        {
          await asyncDisposable.DisposeAsync().ConfigureAwait(true);
        }
        else
        {
          host.Dispose();
        }
      }).GetAwaiter().GetResult();
    }
    catch (Exception ex)
    {
      // 关停阶段的日志管线可能已释放，只留痕，不阻止退出。
      Trace.WriteLine($"退出清理失败：{ex}");
    }
  }

  /// <summary>装配应用日志：ZLogger 滚动文件，按天 + 8MB 滚动，启动时清理过期文件。</summary>
  /// <param name="logging">宿主日志建造器。</param>
  private static void ConfigureLogging(ILoggingBuilder logging)
  {
    var logDirectory = SbZio.FileSystem.ConvertPathToInternal(new UPath("/Logs/App"));
    CleanupOldLogs(logDirectory, TimeSpan.FromDays(LogRetentionDays));

    logging.ClearProviders();
    logging.SetMinimumLevel(LogLevel.Information);
    logging.AddZLoggerRollingFile(options =>
    {
      options.FilePathSelector = (offset, index) =>
        Path.Combine(logDirectory, $"app-{offset.LocalDateTime:yyyyMMdd}-{index:D3}.log");
      options.RollingSizeKB = LogRollingSizeKB;
    });
  }

  /// <summary>删除保留窗口之外的应用日志文件。</summary>
  /// <param name="logDirectory">日志目录（系统绝对路径）。</param>
  /// <param name="retention">保留时长。</param>
  private static void CleanupOldLogs(string logDirectory, TimeSpan retention)
  {
    try
    {
      if (!Directory.Exists(logDirectory))
      {
        return;
      }

      foreach (var file in Directory.EnumerateFiles(logDirectory, "app-*.log"))
      {
        if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow - retention)
        {
          File.Delete(file);
        }
      }
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
      // 清理失败只留痕，不阻断启动。
      Trace.WriteLine($"应用日志清理失败：{ex.Message}");
    }
  }
}
