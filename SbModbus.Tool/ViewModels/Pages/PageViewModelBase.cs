using CommunityToolkit.Mvvm.ComponentModel;

namespace SbModbus.Tool.ViewModels.Pages;

/// <summary>页面基类：标题、副标题与语言切换刷新。</summary>
public abstract class PageViewModelBase : ObservableObject
{
  /// <summary>页面标题。</summary>
  public abstract string Title { get; }

  /// <summary>页面副标题（显示在标题栏）。</summary>
  public virtual string Subtitle => string.Empty;

  /// <summary>语言切换后刷新标题、副标题与页面内文本。</summary>
  public virtual void NotifyLocalization()
  {
    OnPropertyChanged(nameof(Title));
    OnPropertyChanged(nameof(Subtitle));
  }

  /// <summary>导航到本页时调用；页面可在此时重建列表或重新评估默认状态。</summary>
  public virtual void OnNavigatedTo()
  {
  }
}
