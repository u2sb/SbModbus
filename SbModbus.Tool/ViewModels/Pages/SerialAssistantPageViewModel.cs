using SbModbus.Tool.Localization;

namespace SbModbus.Tool.ViewModels.Pages;

/// <summary>串口助手页：绑定原始字节通道收发。</summary>
public sealed class SerialAssistantPageViewModel : PageViewModelBase
{
  /// <inheritdoc />
  public override string Title => Lang.Instance.Nav_Serial;
}
