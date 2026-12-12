// 主题测试宿主：headless 平台 + SemiTheme/BestTheme 生产挂载顺序。
using Avalonia;
using Avalonia.Headless;
using Avalonia.Styling;
using Semi.Avalonia;
using SbModbus.Tool.Themes;

[assembly: Avalonia.Headless.AvaloniaTestApplication(typeof(SbModbus.Tool.Tests.Themes.ThemeTestHost))]

namespace SbModbus.Tool.Tests.Themes;

/// <summary>主题测试专用 Application：按生产顺序挂载官方 Semi 层与 Best 覆盖层。</summary>
public sealed class ThemeTestApp : Application
{
  /// <summary>挂载 <see cref="SemiTheme" /> 与 <see cref="BestTheme" />（顺序与 App.axaml 一致，BestTheme 在末尾）。</summary>
  public override void Initialize()
  {
    Styles.Add(new SemiTheme());
    Styles.Add(new BestTheme());
  }
}

/// <summary>主题测试运行器：headless 会话一次性初始化，并把测试体派发到 UI 线程。</summary>
public static class ThemeTestHost
{
  /// <summary>构建 headless 测试应用（AvaloniaTestApplication 约定入口）。</summary>
  /// <returns>挂好主题的 <see cref="AppBuilder" />。</returns>
  public static AppBuilder BuildAvaloniaApp()
  {
    return AppBuilder.Configure<ThemeTestApp>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
  }

  /// <summary>在 headless 会话的 UI 线程上执行测试体（会话按程序集复用）。</summary>
  /// <param name="action">测试体。</param>
  /// <returns>测试体执行完成的任务。</returns>
  public static Task DispatchAsync(Action action)
  {
    var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ThemeTestHost).Assembly);
    return session.Dispatch(action, CancellationToken.None);
  }
}
