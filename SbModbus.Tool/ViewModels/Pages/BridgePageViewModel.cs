using SbModbus.Tool.Localization;

namespace SbModbus.Tool.ViewModels.Pages;

/// <summary>桥接页：两个独立端点之间的传输层双向转发。</summary>
public sealed class BridgePageViewModel : PageViewModelBase
{
  /// <inheritdoc />
  public override string Title => Lang.Instance.Nav_Bridge;
}
