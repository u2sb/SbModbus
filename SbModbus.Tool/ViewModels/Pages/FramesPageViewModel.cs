using SbModbus.Tool.Localization;

namespace SbModbus.Tool.ViewModels.Pages;

/// <summary>报文监视页：实时帧与按连接分文件的历史日志。</summary>
public sealed class FramesPageViewModel : PageViewModelBase
{
  /// <inheritdoc />
  public override string Title => Lang.Instance.Nav_Frames;
}
