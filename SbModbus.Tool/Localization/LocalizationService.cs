using System.Globalization;
using Microsoft.Extensions.Logging;
using SbModbus.Tool.Configuration;

namespace SbModbus.Tool.Localization;

/// <summary>语言切换：同步应用文案与当前 UI 文化，并持久化选择。</summary>
public sealed class LocalizationService
{
  /// <summary>默认语言。</summary>
  public const string DefaultLanguage = "zh-CN";

  /// <summary>支持的语言。</summary>
  public static readonly IReadOnlyList<string> SupportedLanguages = ["zh-CN", "en-US"];

  private readonly SettingsService _settings;

  private readonly ILogger<LocalizationService> _logger;

  /// <summary>创建语言服务。</summary>
  /// <param name="settings">配置服务。</param>
  /// <param name="logger">日志。</param>
  public LocalizationService(SettingsService settings, ILogger<LocalizationService> logger)
  {
    _settings = settings;
    _logger = logger;
  }

  /// <summary>语言变更完成（文案属性已逐个通知）。</summary>
  public event EventHandler? LanguageChanged;

  /// <summary>当前语言。</summary>
  public string CurrentLanguage => _settings.Settings.Appearance.Language;

  /// <summary>应用配置中的语言（文案从文案目录加载，zh-CN 也显式加载一次）。</summary>
  public void Initialize()
  {
    var saved = _settings.Settings.Appearance.Language;
    var language = Normalize(saved);

    if (!string.Equals(language, saved, StringComparison.Ordinal))
    {
      _settings.Settings.Appearance.Language = language;
      _settings.MarkDirty("appearance");
    }

    LangManager.SwitchCulture(language);
    ApplyUiCulture(language);
  }

  /// <summary>切换语言并持久化（须在 UI 线程调用）。</summary>
  /// <param name="culture">语言名；不支持时回退默认语言。</param>
  public void Switch(string? culture)
  {
    var language = Normalize(culture);

    if (string.Equals(language, CurrentLanguage, StringComparison.Ordinal))
    {
      return;
    }

    LangManager.SwitchCulture(language);
    ApplyUiCulture(language);

    _settings.Settings.Appearance.Language = language;
    _settings.MarkDirty("appearance");

    LanguageChanged?.Invoke(this, EventArgs.Empty);
    _logger.LogInformation("界面语言切换为 {Language}", language);
  }

  /// <summary>把当前 UI 文化同步为界面语言。</summary>
  private static void ApplyUiCulture(string language) =>
    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);

  /// <summary>把实参归一化到支持的语言；不支持时回退默认语言。</summary>
  private static string Normalize(string? culture) =>
    SupportedLanguages.FirstOrDefault(language =>
      language.Equals(culture, StringComparison.OrdinalIgnoreCase)) ?? DefaultLanguage;
}
