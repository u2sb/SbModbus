using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using AvaloniaPath = Avalonia.Controls.Shapes.Path;

namespace SbModbus.Tool.Themes.Controls;

/// <summary>Best 主题窗口：品牌蓝标题栏（Logo、标题、左内容、右内容、系统按钮）、内容区与状态栏插槽。</summary>
/// <remarks>
///   Avalonia 自绘 chrome：<c>WindowDecorations=None</c> + <c>ExtendClientAreaToDecorationsHint=True</c>，标题栏面板标记 <c>WindowDecorationProperties.ElementRole=TitleBar</c>（原生拖动与双击最大化）。
///   最小化/最大化/关闭按钮分别标记 <c>MinimizeButton</c> / <c>MaximizeButton</c> / <c>CloseButton</c>。
///   标题栏高 34，底色 <c>BestTitleBarBackground</c>（亮 #2374BE / 暗 #1E2A38），标题白字 14/500；状态栏默认隐藏，<see cref="IsStatusBarVisible" /> 为 true 时显示，高 26。
///   内容区默认前景色由主题在窗口上设置 <c>Foreground = BestTextPrimary</c>（Foreground 为继承属性），
///   仅用 <c>Classes</c> 定字号/字重的文本不需要逐个指定颜色即可随 Light/Dark 切换。
///   <para>插槽输入放行：Avalonia 命中测试从命中元素沿 <c>VisualParent</c> 向上取第一个非 <c>None</c> 的
///     <c>WindowDecorationProperties.ElementRole</c>。<see cref="LogoContent" /> 与 <see cref="TitleBarRightContent" />
///     由主题标记 <c>User</c>（Win32 下为 HTCLIENT），插槽内的按钮/输入控件可正常交互；<see cref="TitleBarLeftContent" />
///     保持标题栏拖动区（HTCAPTION，副标题/状态文本语义），若要在其中放交互控件，需由调用方在交互控件根上自行标记
///     <c>WindowDecorationProperties.ElementRole="User"</c>。</para>
/// </remarks>
[TemplatePart("PART_TitleBar", typeof(Border))]
[TemplatePart("PART_TitleText", typeof(TextBlock))]
[TemplatePart("PART_Logo", typeof(Panel))]
[TemplatePart("PART_LogoImage", typeof(Image))]
[TemplatePart("PART_LogoContent", typeof(ContentPresenter))]
[TemplatePart("PART_MinimizeButton", typeof(Button))]
[TemplatePart("PART_MaximizeButton", typeof(Button))]
[TemplatePart("PART_CloseButton", typeof(Button))]
[TemplatePart("PART_MaximizeGlyph", typeof(AvaloniaPath))]
[TemplatePart("PART_RestoreGlyph", typeof(AvaloniaPath))]
[TemplatePart("PART_StatusBar", typeof(Border))]
public class BestWindow : Window
{
  /// <summary>标题栏 Logo 区域（最左侧，任意控件）。</summary>
  public static readonly StyledProperty<object?> LogoContentProperty =
    AvaloniaProperty.Register<BestWindow, object?>(nameof(LogoContent));

  /// <summary>标题栏 Logo 图片（设置后替代 <see cref="LogoContent" />，默认 20×20）。</summary>
  public static readonly StyledProperty<IImage?> LogoSourceProperty =
    AvaloniaProperty.Register<BestWindow, IImage?>(nameof(LogoSource));

  /// <summary>标题文字右侧的自定义内容（副标题/状态等）。</summary>
  public static readonly StyledProperty<object?> TitleBarLeftContentProperty =
    AvaloniaProperty.Register<BestWindow, object?>(nameof(TitleBarLeftContent));

  /// <summary>系统按钮左侧的自定义内容（设置、帮助等）。</summary>
  public static readonly StyledProperty<object?> TitleBarRightContentProperty =
    AvaloniaProperty.Register<BestWindow, object?>(nameof(TitleBarRightContent));

  /// <summary>状态栏内容（配合 <see cref="IsStatusBarVisible" /> 使用）。</summary>
  public static readonly StyledProperty<object?> StatusBarContentProperty =
    AvaloniaProperty.Register<BestWindow, object?>(nameof(StatusBarContent));

  /// <summary>标题栏高度，默认 34（<c>BestTitleBarHeight</c>）。</summary>
  public static readonly StyledProperty<double> TitleBarHeightProperty =
    AvaloniaProperty.Register<BestWindow, double>(nameof(TitleBarHeight), 34d);

  /// <summary>标题文字字号，默认 14。</summary>
  public static readonly StyledProperty<double> TitleFontSizeProperty =
    AvaloniaProperty.Register<BestWindow, double>(nameof(TitleFontSize), 14d);

  /// <summary>标题文字字重，默认 Medium（500）。</summary>
  public static readonly StyledProperty<FontWeight> TitleFontWeightProperty =
    AvaloniaProperty.Register<BestWindow, FontWeight>(
      nameof(TitleFontWeight),
      FontWeight.Medium);

  /// <summary>是否显示状态栏，默认 false。</summary>
  public static readonly StyledProperty<bool> IsStatusBarVisibleProperty =
    AvaloniaProperty.Register<BestWindow, bool>(nameof(IsStatusBarVisible));

  /// <summary>状态栏高度，默认 26（<c>BestStatusBarHeight</c>）。</summary>
  public static readonly StyledProperty<double> StatusBarHeightProperty =
    AvaloniaProperty.Register<BestWindow, double>(nameof(StatusBarHeight), 26d);

  /// <summary>启动时最大化（在 <c>OnOpened</c> 中赋值；Avalonia 12 的 WindowState 是 DirectProperty，不能写进 Style），默认 false。</summary>
  public static readonly StyledProperty<bool> StartMaximizedProperty =
    AvaloniaProperty.Register<BestWindow, bool>(nameof(StartMaximized));

  /// <summary>隐藏标题栏右侧的最小化/最大化/关闭按钮，默认 false。</summary>
  public static readonly StyledProperty<bool> HideSystemTitleButtonsProperty =
    AvaloniaProperty.Register<BestWindow, bool>(nameof(HideSystemTitleButtons));

  private Button? _minimizeButton;
  private Button? _maximizeButton;
  private Button? _closeButton;
  private Panel? _logoPanel;
  private Image? _logoImage;
  private ContentPresenter? _logoContent;
  private StackPanel? _captionButtons;
  private AvaloniaPath? _maximizeGlyph;
  private AvaloniaPath? _restoreGlyph;

  /// <summary>缩放热区（模板部件名 → 窗口边）；与 Themes/Controls/BestWindow.axaml 的 PART_Resize* 一一对应。</summary>
  private static readonly (string Name, WindowEdge Edge)[] ResizeGripParts =
  [
    ("PART_ResizeNorth", WindowEdge.North),
    ("PART_ResizeSouth", WindowEdge.South),
    ("PART_ResizeWest", WindowEdge.West),
    ("PART_ResizeEast", WindowEdge.East),
    ("PART_ResizeNorthWest", WindowEdge.NorthWest),
    ("PART_ResizeNorthEast", WindowEdge.NorthEast),
    ("PART_ResizeSouthWest", WindowEdge.SouthWest),
    ("PART_ResizeSouthEast", WindowEdge.SouthEast)
  ];

  private readonly List<Control> _resizeGrips = [];

  /// <summary>初始化 <see cref="BestWindow" />：启用 Avalonia 12 自绘 chrome。</summary>
  public BestWindow()
  {
    WindowDecorations = global::Avalonia.Controls.WindowDecorations.None;
    ExtendClientAreaToDecorationsHint = true;
    ExtendClientAreaTitleBarHeightHint = TitleBarHeight;
    Classes.Add("bestwindow");
  }

  /// <summary>标题栏 Logo 区域。</summary>
  /// <remarks>主题在插槽上标记 <c>WindowDecorationProperties.ElementRole=User</c>，插槽内控件可正常交互。</remarks>
  public object? LogoContent
  {
    get => GetValue(LogoContentProperty);
    set => SetValue(LogoContentProperty, value);
  }

  /// <summary>标题栏 Logo 图片。</summary>
  public IImage? LogoSource
  {
    get => GetValue(LogoSourceProperty);
    set => SetValue(LogoSourceProperty, value);
  }

  /// <summary>标题文字右侧的自定义内容。</summary>
  /// <remarks>该插槽保持标题栏拖动区（HTCAPTION）；放入交互控件时，需在交互控件根上自行标记
  ///   <c>WindowDecorationProperties.ElementRole="User"</c> 才能收到输入。</remarks>
  public object? TitleBarLeftContent
  {
    get => GetValue(TitleBarLeftContentProperty);
    set => SetValue(TitleBarLeftContentProperty, value);
  }

  /// <summary>系统按钮左侧的自定义内容。</summary>
  /// <remarks>主题在插槽上标记 <c>WindowDecorationProperties.ElementRole=User</c>，插槽内的按钮/输入控件可正常点击
  ///   （否则会继承外层 TitleBar 角色被 Win32 按 HTCAPTION 拖动处理）。</remarks>
  public object? TitleBarRightContent
  {
    get => GetValue(TitleBarRightContentProperty);
    set => SetValue(TitleBarRightContentProperty, value);
  }

  /// <summary>状态栏内容。</summary>
  public object? StatusBarContent
  {
    get => GetValue(StatusBarContentProperty);
    set => SetValue(StatusBarContentProperty, value);
  }

  /// <summary>标题栏高度。</summary>
  public double TitleBarHeight
  {
    get => GetValue(TitleBarHeightProperty);
    set => SetValue(TitleBarHeightProperty, value);
  }

  /// <summary>标题文字字号。</summary>
  public double TitleFontSize
  {
    get => GetValue(TitleFontSizeProperty);
    set => SetValue(TitleFontSizeProperty, value);
  }

  /// <summary>标题文字字重。</summary>
  public FontWeight TitleFontWeight
  {
    get => GetValue(TitleFontWeightProperty);
    set => SetValue(TitleFontWeightProperty, value);
  }

  /// <summary>是否显示状态栏。</summary>
  public bool IsStatusBarVisible
  {
    get => GetValue(IsStatusBarVisibleProperty);
    set => SetValue(IsStatusBarVisibleProperty, value);
  }

  /// <summary>状态栏高度。</summary>
  public double StatusBarHeight
  {
    get => GetValue(StatusBarHeightProperty);
    set => SetValue(StatusBarHeightProperty, value);
  }

  /// <summary>启动时最大化。</summary>
  public bool StartMaximized
  {
    get => GetValue(StartMaximizedProperty);
    set => SetValue(StartMaximizedProperty, value);
  }

  /// <summary>隐藏标题栏系统按钮。</summary>
  public bool HideSystemTitleButtons
  {
    get => GetValue(HideSystemTitleButtonsProperty);
    set => SetValue(HideSystemTitleButtonsProperty, value);
  }

  /// <inheritdoc />
  protected override Type StyleKeyOverride => typeof(BestWindow);

  /// <inheritdoc />
  protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
  {
    base.OnApplyTemplate(e);

    if (_minimizeButton is not null)
    {
      _minimizeButton.Click -= OnMinimizeClick;
    }

    if (_maximizeButton is not null)
    {
      _maximizeButton.Click -= OnMaximizeClick;
    }

    if (_closeButton is not null)
    {
      _closeButton.Click -= OnCloseClick;
    }

    _minimizeButton = e.NameScope.Find<Button>("PART_MinimizeButton");
    _maximizeButton = e.NameScope.Find<Button>("PART_MaximizeButton");
    _closeButton = e.NameScope.Find<Button>("PART_CloseButton");
    _logoPanel = e.NameScope.Find<Panel>("PART_Logo");
    _logoImage = e.NameScope.Find<Image>("PART_LogoImage");
    _logoContent = e.NameScope.Find<ContentPresenter>("PART_LogoContent");
    _captionButtons = e.NameScope.Find<StackPanel>("PART_CaptionButtons");
    _maximizeGlyph = e.NameScope.Find<AvaloniaPath>("PART_MaximizeGlyph");
    _restoreGlyph = e.NameScope.Find<AvaloniaPath>("PART_RestoreGlyph");

    if (_minimizeButton is not null)
    {
      _minimizeButton.Click += OnMinimizeClick;
    }

    if (_maximizeButton is not null)
    {
      _maximizeButton.Click += OnMaximizeClick;
    }

    if (_closeButton is not null)
    {
      _closeButton.Click += OnCloseClick;
    }

    UpdateLogoVisibility();
    UpdateCaptionButtonVisibility();
    UpdateMaximizeVisuals();
    ApplyResizeGrips(e);
  }

  /// <inheritdoc />
  protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
  {
    base.OnPropertyChanged(change);

    if (change.Property == WindowStateProperty)
    {
      UpdateMaximizeVisuals();
    }
    else if (change.Property == TitleBarHeightProperty)
    {
      ExtendClientAreaTitleBarHeightHint = TitleBarHeight;
    }
    else if (change.Property == LogoContentProperty || change.Property == LogoSourceProperty)
    {
      UpdateLogoVisibility();
    }
    else if (change.Property == HideSystemTitleButtonsProperty)
    {
      UpdateCaptionButtonVisibility();
    }
    else if (change.Property == CanResizeProperty)
    {
      UpdateResizeGripState();
    }
  }

  /// <inheritdoc />
  protected override void OnOpened(EventArgs e)
  {
    base.OnOpened(e);

    if (StartMaximized)
    {
      WindowState = global::Avalonia.Controls.WindowState.Maximized;
    }

    UpdateMaximizeVisuals();
  }

  private void OnMinimizeClick(object? sender, RoutedEventArgs e) =>
    WindowState = global::Avalonia.Controls.WindowState.Minimized;

  private void OnMaximizeClick(object? sender, RoutedEventArgs e) =>
    WindowState = WindowState == global::Avalonia.Controls.WindowState.Maximized
      ? global::Avalonia.Controls.WindowState.Normal
      : global::Avalonia.Controls.WindowState.Maximized;

  private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

  private void UpdateLogoVisibility()
  {
    if (_logoPanel is null)
    {
      return;
    }

    var hasImage = LogoSource is not null;
    _logoPanel.IsVisible = hasImage || LogoContent is not null;

    if (_logoImage is not null)
    {
      _logoImage.IsVisible = hasImage;
    }

    if (_logoContent is not null)
    {
      _logoContent.IsVisible = !hasImage && LogoContent is not null;
    }
  }

  private void UpdateCaptionButtonVisibility()
  {
    if (_captionButtons is not null)
    {
      _captionButtons.IsVisible = !HideSystemTitleButtons;
    }
  }

  private void UpdateMaximizeVisuals()
  {
    var maximized = WindowState == global::Avalonia.Controls.WindowState.Maximized;
    Classes.Set("maximized", maximized);

    if (_maximizeGlyph is not null)
    {
      _maximizeGlyph.IsVisible = !maximized;
    }

    if (_restoreGlyph is not null)
    {
      _restoreGlyph.IsVisible = maximized;
    }

    UpdateResizeGripState();
  }

  /// <summary>挂接缩放热区（模板重建时先摘旧引用，避免重复订阅）。</summary>
  /// <param name="e">模板应用事件参数。</param>
  private void ApplyResizeGrips(TemplateAppliedEventArgs e)
  {
    foreach (var grip in _resizeGrips)
    {
      grip.PointerPressed -= OnResizeGripPressed;
    }

    _resizeGrips.Clear();

    foreach (var (name, edge) in ResizeGripParts)
    {
      if (e.NameScope.Find<Control>(name) is not { } grip)
      {
        continue;
      }

      grip.Tag = edge;
      grip.PointerPressed += OnResizeGripPressed;
      _resizeGrips.Add(grip);
    }

    UpdateResizeGripState();
  }

  /// <summary>缩放热区按下：交给系统进入缩放循环（尺寸受 MinWidth/MinHeight 约束）。</summary>
  private void OnResizeGripPressed(object? sender, PointerPressedEventArgs e)
  {
    if (sender is not Control { Tag: WindowEdge edge } || WindowState == global::Avalonia.Controls.WindowState.Maximized)
    {
      return;
    }

    if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
    {
      return;
    }

    e.Handled = true;
    BeginResizeDrag(edge, e);
  }

  /// <summary>最大化或禁止缩放时隐藏热区（最大化态不应再拖出缩放）。</summary>
  private void UpdateResizeGripState()
  {
    var visible = CanResize && WindowState != global::Avalonia.Controls.WindowState.Maximized;
    foreach (var grip in _resizeGrips)
    {
      grip.IsVisible = visible;
    }
  }
}
