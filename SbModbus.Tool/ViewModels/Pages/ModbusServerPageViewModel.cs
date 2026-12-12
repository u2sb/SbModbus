using SbModbus.Tool.Localization;

namespace SbModbus.Tool.ViewModels.Pages;

/// <summary>Modbus 服务端页：从站模拟与数据区绑定。</summary>
public sealed class ModbusServerPageViewModel : PageViewModelBase
{
  /// <inheritdoc />
  public override string Title => Lang.Instance.Nav_Server;
}
