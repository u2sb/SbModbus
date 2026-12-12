using System.Diagnostics;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using SbModbus.Tool.Bootstrap;

namespace SbModbus.Tool;

/// <summary>应用入口：挂主题样式、经 AppBootstrap 组装宿主与主窗口。</summary>
public class App : Application
{
  /// <summary>宿主服务容器；由 AppBootstrap 在宿主构建后指向其容器。</summary>
  public static IServiceProvider Services { get; internal set; } = default!;

  /// <inheritdoc />
  public override void Initialize() => AvaloniaXamlLoader.Load(this);

  /// <inheritdoc />
  public override void OnFrameworkInitializationCompleted()
  {
    try
    {
      AppBootstrap.Initialize();
      AppBootstrap.Start();

      if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
      {
        desktop.Exit += (_, _) => AppBootstrap.Shutdown();
      }
    }
    catch (Exception ex)
    {
      // 启动期日志与对话框可能都不可用，只能留痕并退出。
      Trace.TraceError($"SbModbus.Tool 启动失败：{ex}");
      Debug.WriteLine($"SbModbus.Tool 启动失败：{ex}");

      if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime failed)
      {
        failed.Shutdown(1);
      }
    }

    base.OnFrameworkInitializationCompleted();
  }
}
