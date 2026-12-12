using Avalonia.Controls;

namespace SbModbus.Tool.Themes.Controls;

/// <summary>
///   工具条容器：36 高、<c>BestToolBarBackground</c> 底、底边 1px。
/// </summary>
/// <remarks>内容横向排列；工具按钮常驻可见，不因窗口变窄而隐藏（可换行但高度固定 36）。</remarks>
public class BestToolBar : ContentControl
{
  /// <inheritdoc />
  protected override Type StyleKeyOverride => typeof(BestToolBar);
}
