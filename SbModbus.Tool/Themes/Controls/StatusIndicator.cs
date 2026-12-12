using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace SbModbus.Tool.Themes.Controls;

/// <summary>状态指示灯：8px 圆点（颜色随 <see cref="State" /> 切换）加可选 13px 文字。</summary>
/// <remarks>
///   状态通过样式类下发（<c>running</c>/<c>idle</c>/<c>error</c>/<c>warning</c>/<c>connected</c>/<c>disconnected</c>），由 <c>Themes/Controls/StatusIndicator.axaml</c> 的 ControlTheme 映射到语义画刷；控件本身不持有颜色值，亮暗切换与 token 覆写自动生效。
///   工控场景要求状态点必须带文字，请始终给 <see cref="Text" /> 赋值。
/// </remarks>
public sealed class StatusIndicator : TemplatedControl
{
  /// <summary>状态语义，默认 <see cref="StatusState.Running" />。</summary>
  public static readonly StyledProperty<StatusState> StateProperty =
    AvaloniaProperty.Register<StatusIndicator, StatusState>(nameof(State), StatusState.Running);

  /// <summary>指示文字（可选，但工控场景必须提供）。</summary>
  public static readonly StyledProperty<string?> TextProperty =
    AvaloniaProperty.Register<StatusIndicator, string?>(nameof(Text), string.Empty);

  static StatusIndicator()
  {
    StateProperty.Changed.AddClassHandler<StatusIndicator>(static (control, _) => control.UpdateStateClasses());
    TextProperty.Changed.AddClassHandler<StatusIndicator>(static (control, _) => control.UpdateTextVisibility());
  }

  private TextBlock? _textBlock;

  /// <summary>初始化 <see cref="StatusIndicator" />，并写入默认状态类。</summary>
  public StatusIndicator() => UpdateStateClasses();

  /// <summary>状态语义。</summary>
  public StatusState State
  {
    get => GetValue(StateProperty);
    set => SetValue(StateProperty, value);
  }

  /// <summary>指示文字（可选）。</summary>
  public string? Text
  {
    get => GetValue(TextProperty);
    set => SetValue(TextProperty, value);
  }

  /// <inheritdoc />
  protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
  {
    base.OnApplyTemplate(e);
    _textBlock = e.NameScope.Find<TextBlock>("PART_Text");
    UpdateStateClasses();
    UpdateTextVisibility();
  }

  private void UpdateStateClasses()
  {
    var state = State;
    Classes.Set("running", state == StatusState.Running);
    Classes.Set("idle", state == StatusState.Idle);
    Classes.Set("error", state == StatusState.Error);
    Classes.Set("warning", state == StatusState.Warning);
    Classes.Set("connected", state == StatusState.Connected);
    Classes.Set("disconnected", state == StatusState.Disconnected);
  }

  private void UpdateTextVisibility()
  {
    if (_textBlock is not null)
    {
      _textBlock.IsVisible = !string.IsNullOrEmpty(Text);
    }
  }
}
