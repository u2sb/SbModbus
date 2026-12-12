using Avalonia.Controls;
using Avalonia.VisualTree;
using SbModbus.Tool.Themes.Controls;

namespace SbModbus.Tool.Tests.Themes;

/// <summary>Best 控件实例化：各控件套上 ControlTheme 模板且不抛异常。</summary>
public sealed class ThemeControlInstantiationTests
{
  /// <summary>页面骨架与反馈控件（PageHeader/SectionCard/EmptyState/FormItem/StatusIndicator）+ 外壳件（BestWindow/BestToolBar/BestStatusBar）模板应用成功。</summary>
  [Fact]
  public async Task BestControls_ApplyTemplate_WithoutThrow()
  {
    await ThemeTestHost.DispatchAsync(() =>
    {
      var pageHeader = new PageHeader { Title = "连接管理", Subtitle = "副标题" };
      var sectionCard = new SectionCard { Title = "参数", IsCollapsible = true };
      var emptyState = new EmptyState { Title = "暂无数据", IsCompact = true };
      var formItem = new FormItem { Label = "端口", IsRequired = true, Content = new TextBox() };
      var statusIndicator = new StatusIndicator { State = StatusState.Running, Text = "运行中" };
      var toolBar = new BestToolBar { Content = new Button { Content = "新建" } };
      var statusBar = new BestStatusBar
      {
        Content = new BestStatusBarItem
        {
          Content = new StatusIndicator { State = StatusState.Connected, Text = "已连接" }
        }
      };

      var panel = new StackPanel();
      panel.Children.Add(pageHeader);
      panel.Children.Add(sectionCard);
      panel.Children.Add(emptyState);
      panel.Children.Add(formItem);
      panel.Children.Add(statusIndicator);
      panel.Children.Add(toolBar);
      panel.Children.Add(statusBar);

      var window = new Window { Width = 800, Height = 600, Content = panel };
      window.Show();
      window.UpdateLayout();

      AssertVisualApplied(pageHeader);
      AssertVisualApplied(sectionCard);
      AssertVisualApplied(emptyState);
      AssertVisualApplied(formItem);
      AssertVisualApplied(statusIndicator);
      AssertVisualApplied(toolBar);
      AssertVisualApplied(statusBar);
      window.Close();

      // BestWindow：自绘 chrome 窗口，模板含标题栏、内容区与 8 向缩放热区。
      var bestWindow = new BestWindow
      {
        Width = 640,
        Height = 480,
        IsStatusBarVisible = true,
        StatusBarContent = new TextBlock { Text = "2 通道" },
        Content = new TextBox { Text = "内容" }
      };
      bestWindow.Show();
      bestWindow.UpdateLayout();
      AssertVisualApplied(bestWindow);
      bestWindow.Close();
    });
  }

  /// <summary>断言 TemplatedControl 已套上模板（存在可视子节点即模板已应用）。</summary>
  /// <param name="control">被测控件。</param>
  private static void AssertVisualApplied(Control control)
  {
    Assert.True(control.GetVisualChildren().Any(), $"{control.GetType().Name} 模板未应用（无可视子节点）");
  }
}
