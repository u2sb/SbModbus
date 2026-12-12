using SbModbus.Tool.Localization;

namespace SbModbus.Tool.ViewModels.Pages;

/// <summary>虚拟串口页：HHD 虚拟串口对的创建、删除与安装引导。</summary>
public sealed class VirtualSerialPageViewModel : PageViewModelBase
{
  /// <inheritdoc />
  public override string Title => Lang.Instance.Nav_Vserial;
}
