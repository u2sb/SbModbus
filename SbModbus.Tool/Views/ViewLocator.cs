using Avalonia.Controls;
using Avalonia.Controls.Templates;
using SbModbus.Tool.ViewModels.Pages;

namespace SbModbus.Tool.Views;

/// <summary>按命名约定映射页面视图：<c>ViewModels.Pages.XxxPageViewModel</c> → <c>Views.Pages.XxxPageView</c>。</summary>
public sealed class ViewLocator : IDataTemplate
{
  /// <summary>创建视图实例；找不到对应类型时返回提示文本。</summary>
  /// <param name="param">视图模型。</param>
  /// <returns>视图控件。</returns>
  public Control? Build(object? param)
  {
    if (param is null)
    {
      return null;
    }

    var viewModelType = param.GetType();
    var viewName = viewModelType.FullName!
      .Replace(".ViewModels.", ".Views.", StringComparison.Ordinal)
      .Replace("ViewModel", "View", StringComparison.Ordinal);

    return viewModelType.Assembly.GetType(viewName) is { } viewType
      ? (Control?)Activator.CreateInstance(viewType)
      : new TextBlock { Text = $"未找到视图：{viewName}" };
  }

  /// <summary>只接管页面视图模型。</summary>
  /// <param name="data">数据上下文。</param>
  /// <returns>属于页面视图模型时返回 true。</returns>
  public bool Match(object? data) => data is PageViewModelBase;
}
