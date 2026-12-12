using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.LogicalTree;
using Avalonia.Media;

namespace SbModbus.Tool.Themes.Controls;

/// <summary>表单项：标签（14/500 左对齐，宽 88）、必填星号、控件与帮助/错误文字。</summary>
/// <remarks>
///   默认横向布局（标签左、控件右）；<see cref="IsLabelAbove" /> 为 true 时纵向排列（标签在上）。
///   <see cref="FormCornerRadius" /> 与四个输入控件覆写属性用于统一输入控件外观：覆写会在视觉树中查找输入类控件（TextBox/ComboBox/NumericUpDown/DatePicker/TimePicker/AutoCompleteBox/CalendarDatePicker）并应用，清空覆写属性后恢复原值。
/// </remarks>
public class FormItem : ContentControl
{
  /// <summary>字段标签（14/500，左对齐）。</summary>
  public static readonly StyledProperty<string?> LabelProperty =
    AvaloniaProperty.Register<FormItem, string?>(nameof(Label));

  /// <summary>是否必填（在标签文本后紧跟红色星号）。</summary>
  public static readonly StyledProperty<bool> IsRequiredProperty =
    AvaloniaProperty.Register<FormItem, bool>(nameof(IsRequired));

  /// <summary>帮助文字（13，<c>BestTextTertiary</c>，左对齐）。</summary>
  public static readonly StyledProperty<string?> HelpTextProperty =
    AvaloniaProperty.Register<FormItem, string?>(nameof(HelpText));

  /// <summary>错误文字（13，<c>BestDangerText</c>）；有值时优先于帮助文字显示。</summary>
  public static readonly StyledProperty<string?> ErrorTextProperty =
    AvaloniaProperty.Register<FormItem, string?>(nameof(ErrorText));

  /// <summary>标签是否显示在控件上方（长文本/多行控件用），默认 false（标签左置）。</summary>
  public static readonly StyledProperty<bool> IsLabelAboveProperty =
    AvaloniaProperty.Register<FormItem, bool>(nameof(IsLabelAbove));

  /// <summary>表单项外框圆角；为空时不覆盖。</summary>
  public static readonly StyledProperty<CornerRadius?> FormCornerRadiusProperty =
    AvaloniaProperty.Register<FormItem, CornerRadius?>(nameof(FormCornerRadius));

  /// <summary>表单项内输入框圆角；为空时不覆盖。</summary>
  public static readonly StyledProperty<CornerRadius?> InputCornerRadiusProperty =
    AvaloniaProperty.Register<FormItem, CornerRadius?>(nameof(InputCornerRadius));

  /// <summary>表单项内输入框背景；为空时不覆盖。</summary>
  public static readonly StyledProperty<IBrush?> InputBackgroundProperty =
    AvaloniaProperty.Register<FormItem, IBrush?>(nameof(InputBackground));

  /// <summary>表单项内输入框边框画刷；为空时不覆盖。</summary>
  public static readonly StyledProperty<IBrush?> InputBorderBrushProperty =
    AvaloniaProperty.Register<FormItem, IBrush?>(nameof(InputBorderBrush));

  /// <summary>表单项内输入框文字画刷；为空时不覆盖。</summary>
  public static readonly StyledProperty<IBrush?> InputForegroundProperty =
    AvaloniaProperty.Register<FormItem, IBrush?>(nameof(InputForeground));

  private readonly Dictionary<TemplatedControl, OriginalValues> _originals = [];
  private Border? _root;
  private TextBlock? _requiredMark;
  private TextBlock? _errorText;
  private TextBlock? _helpText;
  private Control? _labelHost;
  private Control? _contentHost;
  private Control? _messageHost;

  static FormItem()
  {
    LabelProperty.Changed.AddClassHandler<FormItem>(static (item, _) => item.UpdateMessageVisibility());
    HelpTextProperty.Changed.AddClassHandler<FormItem>(static (item, _) => item.UpdateMessageVisibility());
    ErrorTextProperty.Changed.AddClassHandler<FormItem>(static (item, _) => item.UpdateMessageVisibility());
    IsRequiredProperty.Changed.AddClassHandler<FormItem>(static (item, _) => item.UpdateRequiredMark());
    IsLabelAboveProperty.Changed.AddClassHandler<FormItem>(static (item, _) => item.UpdateLayoutMode());
    ContentProperty.Changed.AddClassHandler<FormItem>(static (item, _) => item.ApplyInputOverrides());
    InputCornerRadiusProperty.Changed.AddClassHandler<FormItem>(static (item, _) => item.ApplyInputOverrides());
    InputBackgroundProperty.Changed.AddClassHandler<FormItem>(static (item, _) => item.ApplyInputOverrides());
    InputBorderBrushProperty.Changed.AddClassHandler<FormItem>(static (item, _) => item.ApplyInputOverrides());
    InputForegroundProperty.Changed.AddClassHandler<FormItem>(static (item, _) => item.ApplyInputOverrides());
    FormCornerRadiusProperty.Changed.AddClassHandler<FormItem>(static (item, _) => item.ApplyFormCornerRadius());
  }

  /// <summary>初始化 <see cref="FormItem" />。</summary>
  public FormItem() => UpdateMessageVisibility();

  /// <summary>字段标签。</summary>
  public string? Label
  {
    get => GetValue(LabelProperty);
    set => SetValue(LabelProperty, value);
  }

  /// <summary>是否必填。</summary>
  public bool IsRequired
  {
    get => GetValue(IsRequiredProperty);
    set => SetValue(IsRequiredProperty, value);
  }

  /// <summary>帮助文字。</summary>
  public string? HelpText
  {
    get => GetValue(HelpTextProperty);
    set => SetValue(HelpTextProperty, value);
  }

  /// <summary>错误文字（优先于帮助文字显示）。</summary>
  public string? ErrorText
  {
    get => GetValue(ErrorTextProperty);
    set => SetValue(ErrorTextProperty, value);
  }

  /// <summary>标签是否显示在控件上方。</summary>
  public bool IsLabelAbove
  {
    get => GetValue(IsLabelAboveProperty);
    set => SetValue(IsLabelAboveProperty, value);
  }

  /// <summary>表单项外框圆角；为空时不覆盖。</summary>
  public CornerRadius? FormCornerRadius
  {
    get => GetValue(FormCornerRadiusProperty);
    set => SetValue(FormCornerRadiusProperty, value);
  }

  /// <summary>表单项内输入框圆角；为空时不覆盖。</summary>
  public CornerRadius? InputCornerRadius
  {
    get => GetValue(InputCornerRadiusProperty);
    set => SetValue(InputCornerRadiusProperty, value);
  }

  /// <summary>表单项内输入框背景；为空时不覆盖。</summary>
  public IBrush? InputBackground
  {
    get => GetValue(InputBackgroundProperty);
    set => SetValue(InputBackgroundProperty, value);
  }

  /// <summary>表单项内输入框边框画刷；为空时不覆盖。</summary>
  public IBrush? InputBorderBrush
  {
    get => GetValue(InputBorderBrushProperty);
    set => SetValue(InputBorderBrushProperty, value);
  }

  /// <summary>表单项内输入框文字画刷；为空时不覆盖。</summary>
  public IBrush? InputForeground
  {
    get => GetValue(InputForegroundProperty);
    set => SetValue(InputForegroundProperty, value);
  }

  /// <inheritdoc />
  protected override Type StyleKeyOverride => typeof(FormItem);

  /// <inheritdoc />
  protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
  {
    base.OnApplyTemplate(e);
    _root = e.NameScope.Find<Border>("PART_Root");
    _requiredMark = e.NameScope.Find<TextBlock>("PART_RequiredMark");
    _errorText = e.NameScope.Find<TextBlock>("PART_ErrorText");
    _helpText = e.NameScope.Find<TextBlock>("PART_HelpText");
    _labelHost = e.NameScope.Find<Control>("PART_LabelHost");
    _contentHost = e.NameScope.Find<Control>("PART_ContentHost");
    _messageHost = e.NameScope.Find<Control>("PART_MessageHost");
    UpdateLayoutMode();
    UpdateMessageVisibility();
    UpdateRequiredMark();
    ApplyFormCornerRadius();
    ApplyInputOverrides();
  }

  /// <inheritdoc />
  protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
  {
    base.OnAttachedToVisualTree(e);
    ApplyInputOverrides();
  }

  /// <inheritdoc />
  protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
  {
    base.OnPropertyChanged(change);

    if (change.Property == ErrorTextProperty)
    {
      Classes.Set("error", !string.IsNullOrEmpty(ErrorText));
    }
  }

  private void UpdateRequiredMark()
  {
    if (_requiredMark is not null)
    {
      _requiredMark.IsVisible = IsRequired;
    }
  }

  private void UpdateMessageVisibility()
  {
    var hasError = !string.IsNullOrEmpty(ErrorText);
    if (_errorText is not null)
    {
      _errorText.Text = ErrorText;
      _errorText.IsVisible = hasError;
    }

    if (_helpText is not null)
    {
      _helpText.Text = HelpText;
      _helpText.IsVisible = !hasError && !string.IsNullOrEmpty(HelpText);
    }

    Classes.Set("error", hasError);
  }

  private void UpdateLayoutMode()
  {
    var labelHost = _labelHost;
    var contentHost = _contentHost;
    var messageHost = _messageHost;

    if (IsLabelAbove)
    {
      SetPosition(labelHost, row: 0, column: 0, columnSpan: 2);
      SetPosition(contentHost, row: 1, column: 0, columnSpan: 2);
      SetPosition(messageHost, row: 2, column: 0, columnSpan: 2);
      if (labelHost is not null)
      {
        labelHost.Margin = new Thickness(0, 0, 0, 4);
      }

      if (messageHost is not null)
      {
        messageHost.Margin = new Thickness(0, 4, 0, 0);
      }
    }
    else
    {
      SetPosition(labelHost, row: 0, column: 0, columnSpan: 1);
      SetPosition(contentHost, row: 0, column: 1, columnSpan: 1);
      SetPosition(messageHost, row: 1, column: 1, columnSpan: 1);
      if (labelHost is not null)
      {
        labelHost.Margin = new Thickness(0);
      }

      if (messageHost is not null)
      {
        messageHost.Margin = new Thickness(0, 4, 0, 0);
      }
    }
  }

  private static void SetPosition(Control? control, int row, int column, int columnSpan)
  {
    if (control is null)
    {
      return;
    }

    Grid.SetRow(control, row);
    Grid.SetColumn(control, column);
    Grid.SetColumnSpan(control, columnSpan);
  }

  private void ApplyFormCornerRadius()
  {
    if (_root is not null)
    {
      _root.CornerRadius = FormCornerRadius ?? default;
    }
  }

  private void ApplyInputOverrides()
  {
    foreach (var control in this.GetLogicalDescendants().OfType<TemplatedControl>())
    {
      if (!IsInput(control))
      {
        continue;
      }

      var hasOverride = InputCornerRadius.HasValue
                        || InputBackground is not null
                        || InputBorderBrush is not null
                        || InputForeground is not null;

      if (!hasOverride)
      {
        if (_originals.Remove(control, out var previous))
        {
          control.CornerRadius = previous.CornerRadius;
          control.Background = previous.Background;
          control.BorderBrush = previous.BorderBrush;
          control.Foreground = previous.Foreground;
        }

        continue;
      }

      if (!_originals.ContainsKey(control))
      {
        _originals[control] = new OriginalValues(
          control.CornerRadius,
          control.Background,
          control.BorderBrush,
          control.Foreground);
      }

      if (InputCornerRadius is { } radius)
      {
        control.CornerRadius = radius;
      }

      if (InputBackground is not null)
      {
        control.Background = InputBackground;
      }

      if (InputBorderBrush is not null)
      {
        control.BorderBrush = InputBorderBrush;
      }

      if (InputForeground is not null)
      {
        control.Foreground = InputForeground;
      }
    }
  }

  private static bool IsInput(TemplatedControl control) =>
    control is TextBox or ComboBox or NumericUpDown or DatePicker or TimePicker
      or AutoCompleteBox or CalendarDatePicker;

  private sealed record OriginalValues(
    CornerRadius CornerRadius,
    IBrush? Background,
    IBrush? BorderBrush,
    IBrush? Foreground);
}
