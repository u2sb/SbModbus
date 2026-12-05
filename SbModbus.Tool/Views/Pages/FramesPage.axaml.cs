using Avalonia.Controls;
using Avalonia.Threading;
using SbModbus.Tool.ViewModels;

namespace SbModbus.Tool.Views.Pages;

public partial class FramesPage : UserControl
{
  private FramesPageViewModel? _vm;

  public FramesPage()
  {
    InitializeComponent();
    DataContextChanged += OnDataContextChanged;
  }

  private void OnDataContextChanged(object? sender, EventArgs e)
  {
    if (_vm is not null)
    {
      _vm.FrameAdded -= OnFrameAdded;
    }

    _vm = DataContext as FramesPageViewModel;
    if (_vm is not null)
    {
      _vm.FrameAdded += OnFrameAdded;
    }
  }

  private void OnFrameAdded()
  {
    if (_vm?.AutoScroll != true)
    {
      return;
    }

    Dispatcher.UIThread.Post(() =>
    {
      var scroll = this.FindControl<ScrollViewer>("LogScroll");
      scroll?.ScrollToEnd();
    }, DispatcherPriority.Background);
  }
}
