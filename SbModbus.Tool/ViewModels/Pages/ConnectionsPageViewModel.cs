using SbModbus.Tool.Localization;

namespace SbModbus.Tool.ViewModels.Pages;

/// <summary>连接管理页：统一管理通道与端点。</summary>
public sealed class ConnectionsPageViewModel : PageViewModelBase
{
  /// <inheritdoc />
  public override string Title => Lang.Instance.Nav_Connections;

  /// <inheritdoc />
  public override string Subtitle => Lang.Instance.Page_ConnectionsSubtitle;
}
