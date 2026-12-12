using Avalonia;
using Avalonia.Controls.Primitives;

namespace SbModbus.Tool.Themes.Controls;

/// <summary>页面标题栏：H3 主标题、13px 副标题与右侧操作区。</summary>
/// <remarks>最小高 64、底部 1px <c>BestLine</c>、标题与副标题间距 4、标题区与 Actions 间距 12；可选面包屑置于标题上方（12px，项间分隔符 <c>›</c>）。纯布局壳，无额外行为。</remarks>
public class PageHeader : TemplatedControl
{
  /// <summary>主标题（H3：22 / 600）。</summary>
  public static readonly StyledProperty<string?> TitleProperty =
    AvaloniaProperty.Register<PageHeader, string?>(nameof(Title));

  /// <summary>副标题（13 / <c>BestTextSecondary</c>）。</summary>
  public static readonly StyledProperty<string?> SubtitleProperty =
    AvaloniaProperty.Register<PageHeader, string?>(nameof(Subtitle));

  /// <summary>右侧操作区内容（按钮、筛选器等），按钮组间距 8。</summary>
  public static readonly StyledProperty<object?> ActionsProperty =
    AvaloniaProperty.Register<PageHeader, object?>(nameof(Actions));

  /// <summary>可选面包屑内容（12px 行，显示在标题上方）。</summary>
  public static readonly StyledProperty<object?> BreadcrumbProperty =
    AvaloniaProperty.Register<PageHeader, object?>(nameof(Breadcrumb));

  /// <summary>主标题。</summary>
  public string? Title
  {
    get => GetValue(TitleProperty);
    set => SetValue(TitleProperty, value);
  }

  /// <summary>副标题。</summary>
  public string? Subtitle
  {
    get => GetValue(SubtitleProperty);
    set => SetValue(SubtitleProperty, value);
  }

  /// <summary>右侧操作区内容。</summary>
  public object? Actions
  {
    get => GetValue(ActionsProperty);
    set => SetValue(ActionsProperty, value);
  }

  /// <summary>可选面包屑内容。</summary>
  public object? Breadcrumb
  {
    get => GetValue(BreadcrumbProperty);
    set => SetValue(BreadcrumbProperty, value);
  }

  /// <inheritdoc />
  protected override Type StyleKeyOverride => typeof(PageHeader);
}
