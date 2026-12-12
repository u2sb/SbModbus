using Avalonia;
using SbModbus.Tool.Bootstrap;

namespace SbModbus.Tool;

internal static class Program
{
  /// <summary>程序入口。</summary>
  /// <param name="args">命令行参数。</param>
  [STAThread]
  public static void Main(string[] args)
  {
    // 配置与日志都以程序目录为文件系统根，必须在进入 Avalonia 之前注册（幂等）。
    SbZio.Initialize();

    BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
  }

  /// <summary>构建 Avalonia 应用（设计器与运行期共用）。</summary>
  /// <returns>Avalonia 应用构建器。</returns>
  public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
    .UsePlatformDetect()
    .LogToTrace();
}
