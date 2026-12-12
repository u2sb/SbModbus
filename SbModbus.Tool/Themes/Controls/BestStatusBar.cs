using Avalonia.Controls;

namespace SbModbus.Tool.Themes.Controls;

/// <summary>
///   状态栏容器：26 高、<c>BestStatusBarBackground</c> 底、上边 1px。
/// </summary>
/// <remarks>左区放连接/运行/报警/TX-RX，右区放采样率/时间/版本；条目用 <see cref="BestStatusBarItem" /> 包裹。</remarks>
public class BestStatusBar : ContentControl
{
  /// <inheritdoc />
  protected override Type StyleKeyOverride => typeof(BestStatusBar);
}

/// <summary>
///   状态栏条目：图标/文本 + 可选值横向排列，垂直居中。
/// </summary>
/// <remarks>仅做布局与对齐，不放颜色/状态语义；状态语义由内嵌的 <see cref="StatusIndicator" /> 提供。</remarks>
public class BestStatusBarItem : ContentControl
{
  /// <inheritdoc />
  protected override Type StyleKeyOverride => typeof(BestStatusBarItem);
}
