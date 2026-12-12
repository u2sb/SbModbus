using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;

namespace SbModbus.Tool.Themes.Controls;

/// <summary>分组卡片：标题行（H6 与可选右侧操作）、1px 分隔与内容。</summary>
/// <remarks>
///   白底 <c>BestSurface2</c>、1px <c>BestLine</c>、圆角 <c>BestRadiusCard</c>；标题 padding <c>12 12 0</c>、分隔线 margin <c>8 0</c>、内容 padding <c>0 12 12</c>。
///   可折叠变体（<see cref="IsCollapsible" />）在标题左侧显示 12px 箭头，点击切换 <see cref="IsExpanded" />。
/// </remarks>
public class SectionCard : ContentControl
{
  /// <summary>卡片标题（H6：16 / 600），为空时不显示标题行与分隔线。</summary>
  public static readonly StyledProperty<string?> TitleProperty =
    AvaloniaProperty.Register<SectionCard, string?>(nameof(Title));

  /// <summary>标题行右侧操作内容（按钮组等），与标题间距 8。</summary>
  public static readonly StyledProperty<object?> HeaderActionsProperty =
    AvaloniaProperty.Register<SectionCard, object?>(nameof(HeaderActions));

  /// <summary>是否可折叠（标题左侧显示折叠箭头），默认 false。</summary>
  public static readonly StyledProperty<bool> IsCollapsibleProperty =
    AvaloniaProperty.Register<SectionCard, bool>(nameof(IsCollapsible));

  /// <summary>是否展开，默认 true；仅 <see cref="IsCollapsible" /> 为 true 时用户可切换。</summary>
  public static readonly StyledProperty<bool> IsExpandedProperty =
    AvaloniaProperty.Register<SectionCard, bool>(nameof(IsExpanded), true);

  /// <summary>卡片标题。</summary>
  public string? Title
  {
    get => GetValue(TitleProperty);
    set => SetValue(TitleProperty, value);
  }

  /// <summary>标题行右侧操作内容。</summary>
  public object? HeaderActions
  {
    get => GetValue(HeaderActionsProperty);
    set => SetValue(HeaderActionsProperty, value);
  }

  /// <summary>是否可折叠。</summary>
  public bool IsCollapsible
  {
    get => GetValue(IsCollapsibleProperty);
    set => SetValue(IsCollapsibleProperty, value);
  }

  /// <summary>是否展开。</summary>
  public bool IsExpanded
  {
    get => GetValue(IsExpandedProperty);
    set => SetValue(IsExpandedProperty, value);
  }

  /// <inheritdoc />
  protected override Type StyleKeyOverride => typeof(SectionCard);

  /// <inheritdoc />
  protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
  {
    base.OnApplyTemplate(e);

    if (e.NameScope.Find<Button>("PART_ExpandButton") is { } expandButton)
    {
      expandButton.Click += OnExpandButtonClick;
    }

    UpdateStateClasses();
  }

  /// <inheritdoc />
  protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
  {
    base.OnPropertyChanged(change);

    if (change.Property == IsExpandedProperty || change.Property == IsCollapsibleProperty)
    {
      UpdateStateClasses();
    }
  }

  private void UpdateStateClasses()
  {
    Classes.Set("collapsible", IsCollapsible);
    Classes.Set("collapsed", IsCollapsible && !IsExpanded);
  }

  private void OnExpandButtonClick(object? sender, RoutedEventArgs e)
  {
    if (IsCollapsible)
    {
      IsExpanded = !IsExpanded;
    }
  }
}
