using SbModbus.Tool.Localization;

namespace SbModbus.Tool.ViewModels.Pages;

/// <summary>Modbus 客户端页：寄存器读写、轮询与编程。</summary>
public sealed class ModbusClientPageViewModel : PageViewModelBase
{
  /// <inheritdoc />
  public override string Title => Lang.Instance.Nav_Modbus;
}
