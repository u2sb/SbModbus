using System.Collections.Generic;

namespace SbModbus.Tool.Localization;

/// <summary>语言类统一管理：按文化给注册表里的全部语言类加载文案并整体替换。</summary>
public static class LangManager
{
  /// <summary>默认文化。</summary>
  public const string DefaultCulture = "zh-CN";

  /// <summary>支持的 culture 列表。</summary>
  public static readonly IReadOnlyList<string> SupportedCultures = ["zh-CN", "en-US"];

  /// <summary>
  ///   全部语言类单例：静态引用让类型初始化时即构造并登记，保证注册表先于首次 <see cref="SwitchCulture" /> 完整。
  /// </summary>
  private static readonly LangBase[] KnownInstances =
  [
    Lang.Instance,
    SerialLang.Instance,
    ModbusLang.Instance,
    ModbusProgramLang.Instance,
    ModbusServerLang.Instance,
    BridgeLang.Instance,
    VirtualSerialLang.Instance,
    FramesLang.Instance
  ];

  /// <summary>当前文化（最近一次 <see cref="SwitchCulture" /> 的实参）。</summary>
  public static string CurrentCulture { get; private set; } = DefaultCulture;

  /// <summary>切换全部语言类到指定文化；某语言的文件缺失时该语言类回退 zh-CN。</summary>
  /// <param name="culture">文化名（如 zh-CN）。</param>
  public static void SwitchCulture(string culture)
  {
    foreach (var lang in LangBase.Registered)
    {
      lang.SwitchCulture(culture);
    }

    CurrentCulture = culture;
  }
}
