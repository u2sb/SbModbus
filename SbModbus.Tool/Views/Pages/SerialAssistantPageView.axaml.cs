using Avalonia.Controls;
using Avalonia.Input;

using SbModbus.Tool.ViewModels.Pages;

namespace SbModbus.Tool.Views.Pages;

/// <summary>串口助手页视图。</summary>
public partial class SerialAssistantPageView : UserControl
{
  /// <summary>创建视图。</summary>
  public SerialAssistantPageView() => InitializeComponent();

  /// <summary>双击历史记录回填到发送框。</summary>
  /// <param name="sender">事件源。</param>
  /// <param name="e">事件参数。</param>
  private void OnHistoryDoubleTapped(object? sender, TappedEventArgs e)
  {
    if (sender is ListBox { SelectedItem: string text } && DataContext is SerialAssistantPageViewModel viewModel)
    {
      viewModel.SendText = text;
    }
  }
}
