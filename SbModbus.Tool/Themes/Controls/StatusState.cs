namespace SbModbus.Tool.Themes.Controls;

/// <summary>仪器状态语义（用于 <see cref="StatusIndicator" /> 指示点颜色）。</summary>
/// <remarks>颜色映射：Running=Success、Idle=BestVendoredGrey4、Error=Danger、Warning=Warning、Connected=Primary、Disconnected=BestVendoredGrey3。</remarks>
public enum StatusState
{
  /// <summary>运行中（Success 绿）。</summary>
  Running,

  /// <summary>空闲（中性灰）。</summary>
  Idle,

  /// <summary>报警/错误（Danger 红）。</summary>
  Error,

  /// <summary>预警（Warning 橙）。</summary>
  Warning,

  /// <summary>已连接（Primary 蓝）。</summary>
  Connected,

  /// <summary>已断开（弱灰）。</summary>
  Disconnected
}
