using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;

namespace SbModbus.Tool.Themes.Controls;

/// <summary>空状态：图标 48 + 标题 18/600 + 描述 14 + 操作区，居中显示。</summary>
/// <remarks>
///   变体：页面级（默认，最小高 <c>BestEmptyStateMinHeight</c>）与表格内迷你版（<see cref="IsCompact" />：图标 32 + 文案 13、无操作）。
///   标题与描述由使用方传入（文案走 Localization）。
/// </remarks>
public class EmptyState : TemplatedControl
{
  /// <summary>图标内容（建议 48px 线性图标，迷你版 32px），可为空。</summary>
  public static readonly StyledProperty<object?> IconProperty =
    AvaloniaProperty.Register<EmptyState, object?>(nameof(Icon));

  /// <summary>标题（18/600）。</summary>
  public static readonly StyledProperty<string?> TitleProperty =
    AvaloniaProperty.Register<EmptyState, string?>(nameof(Title));

  /// <summary>描述文字（14 / <c>BestTextSecondary</c>，最多 2 行）。</summary>
  public static readonly StyledProperty<string?> DescriptionProperty =
    AvaloniaProperty.Register<EmptyState, string?>(nameof(Description));

  /// <summary>操作区内容（Primary/Default 按钮组），可为空。</summary>
  public static readonly StyledProperty<object?> ActionProperty =
    AvaloniaProperty.Register<EmptyState, object?>(nameof(Action));

  /// <summary>是否表格内迷你版（图标 32 + 文案 13、无操作、无最小高）。</summary>
  public static readonly StyledProperty<bool> IsCompactProperty =
    AvaloniaProperty.Register<EmptyState, bool>(nameof(IsCompact));

  /// <summary>标题。</summary>
  public string? Title
  {
    get => GetValue(TitleProperty);
    set => SetValue(TitleProperty, value);
  }

  /// <summary>描述文字。</summary>
  public string? Description
  {
    get => GetValue(DescriptionProperty);
    set => SetValue(DescriptionProperty, value);
  }

  /// <summary>操作区内容。</summary>
  public object? Action
  {
    get => GetValue(ActionProperty);
    set => SetValue(ActionProperty, value);
  }

  /// <summary>图标内容。</summary>
  public object? Icon
  {
    get => GetValue(IconProperty);
    set => SetValue(IconProperty, value);
  }

  /// <summary>是否表格内迷你版。</summary>
  public bool IsCompact
  {
    get => GetValue(IsCompactProperty);
    set => SetValue(IsCompactProperty, value);
  }

  /// <inheritdoc />
  protected override Type StyleKeyOverride => typeof(EmptyState);

  /// <inheritdoc />
  protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
  {
    base.OnPropertyChanged(change);

    if (change.Property == IsCompactProperty)
    {
      Classes.Set("compact", IsCompact);
    }
    else if (change.Property == DescriptionProperty)
    {
      UpdateDescriptionVisibility();
    }
    else if (change.Property == ActionProperty || change.Property == IconProperty)
    {
      UpdateOptionalContentVisibility();
    }
  }

  /// <inheritdoc />
  protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
  {
    base.OnApplyTemplate(e);
    _description = e.NameScope.Find<TextBlock>("PART_Description");
    _iconPresenter = e.NameScope.Find<ContentPresenter>("PART_Icon");
    _actionPresenter = e.NameScope.Find<ContentPresenter>("PART_Action");
    Classes.Set("compact", IsCompact);
    UpdateDescriptionVisibility();
    UpdateOptionalContentVisibility();
  }

  private TextBlock? _description;
  private ContentPresenter? _iconPresenter;
  private ContentPresenter? _actionPresenter;

  private void UpdateDescriptionVisibility()
  {
    if (_description is not null)
    {
      _description.IsVisible = !string.IsNullOrEmpty(Description);
    }
  }

  private void UpdateOptionalContentVisibility()
  {
    if (_iconPresenter is not null)
    {
      _iconPresenter.IsVisible = Icon is not null;
    }

    if (_actionPresenter is not null)
    {
      _actionPresenter.IsVisible = Action is not null;
    }
  }
}
