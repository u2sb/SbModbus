using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace SbModbus.Tool.Localization;

/// <summary>
///   多语言 INPC 基类：属性通过 <see cref="Get" /> 读当前语言字典取值，缺失时回退 zh-CN，仍缺失返回键名；
///   占位符文本通过 <see cref="Interpolate" /> 内插输出
/// </summary>
public abstract class LangBase : INotifyPropertyChanged
{
  private const int TemplateCacheLimit = 4096;

  /// <summary>回退文化：键在某语言文件缺失时取 zh-CN 的值。</summary>
  private const string DefaultCulture = "zh-CN";

  /// <summary>模板规范化结果缓存：原始模板映射到已把具名占位符改写为 <c>{0}</c>/<c>{1}</c> 的模板。</summary>
  /// <remarks>规范化结果只取决于模板，模板数量为 key 数乘语言数且有界。条目数超过上限后停止写入，退化为每次重新规范化。</remarks>
  private static readonly ConcurrentDictionary<string, string> TemplateCache = new(StringComparer.Ordinal);

  /// <summary>全部已构造的语言类；<see cref="LangManager.SwitchCulture" /> 逐个加载文案。</summary>
  private static readonly List<LangBase> Registry = [];

  /// <summary>文案目录，默认 <c>&lt;程序目录&gt;\i18n\SbModbus.Tool</c>；测试可改指临时目录。</summary>
  public static string ContentDirectory { get; set; } =
    Path.Combine(AppContext.BaseDirectory, "i18n", "SbModbus.Tool");

  private readonly string _fileBaseName;

  /// <summary>当前语言的扁平文案字典。</summary>
  private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

  /// <summary>zh-CN 回退字典（首次取值时从文案目录加载）。</summary>
  private readonly Dictionary<string, string> _defaults = new(StringComparer.Ordinal);

  private bool _defaultsLoaded;

  /// <summary>创建语言类并登记进静态注册表。</summary>
  /// <param name="fileBaseName">文案文件基名；空串为主文件 <c>{culture}.lang.json</c>，否则 <c>{基名}.{culture}.lang.json</c>。</param>
  protected LangBase(string fileBaseName)
  {
    _fileBaseName = fileBaseName;
    lock (Registry)
    {
      Registry.Add(this);
    }
  }

  /// <summary>由各语言类实现：全部属性名（切换时批量通知）。</summary>
  protected abstract string[] PropertyNames { get; }

  /// <inheritdoc />
  public event PropertyChangedEventHandler? PropertyChanged;

  /// <summary>已注册语言类快照（供 <see cref="LangManager" /> 遍历）。</summary>
  internal static LangBase[] Registered
  {
    get
    {
      lock (Registry)
      {
        return [.. Registry];
      }
    }
  }

  /// <summary>取当前语言值：当前语言 → zh-CN 回退 → 返回键名。</summary>
  /// <param name="key">语言键（点分层级）。</param>
  /// <returns>当前语言文本。</returns>
  protected string Get(string key)
  {
    if (_values.TryGetValue(key, out var value))
    {
      return value;
    }

    EnsureDefaults();
    return _defaults.TryGetValue(key, out value) ? value : key;
  }

  /// <summary>把模板按首次出现顺序内插为文本；占位符与参数失配时返回原模板。</summary>
  /// <param name="template">含占位符的语言文本。</param>
  /// <param name="args">按占位符首次出现顺序排列的参数。</param>
  /// <returns>内插后的文本。</returns>
  /// <remarks>支持 <c>{0}</c> 与具名 <c>{name}</c>，同名占位符复用同一参数，格式说明符透传，字面量花括号用 <c>{{</c>/<c>}}</c> 转义。</remarks>
  protected string Interpolate(string template, params object?[] args)
  {
    if (string.IsNullOrEmpty(template) || args.Length == 0)
    {
      return template;
    }

    var normalized = Normalize(template);

    try
    {
      return string.Format(CultureInfo.CurrentCulture, normalized, args);
    }
    catch (FormatException)
    {
      return template; // 占位符与参数失配时回退原模板，避免 UI 因语言文件错误崩溃
    }
  }

  /// <summary>语言切换：整体替换字典 + 逐个触发 <see cref="PropertyChanged" />，XAML 绑定自动刷新。</summary>
  /// <param name="values">目标语言扁平字典。</param>
  public void ApplyLanguage(IReadOnlyDictionary<string, string> values)
  {
    _values.Clear();
    foreach (var pair in values)
    {
      _values[pair.Key] = pair.Value;
    }

    foreach (var name in PropertyNames)
    {
      PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    OnLanguageApplied();
  }

  /// <summary>语言切换完成后的扩展钩子：语言类可覆写以执行附加逻辑（如刷新非绑定 UI）。</summary>
  protected virtual void OnLanguageApplied()
  {
  }

  /// <summary>给注册表里的当前语言类加载指定文化的文案并整体替换；目标文件缺失时回退 zh-CN。</summary>
  /// <param name="culture">文化名（如 zh-CN）。</param>
  internal void SwitchCulture(string culture)
  {
    var values = LoadCulture(culture);
    if (values is null && !string.Equals(culture, DefaultCulture, StringComparison.Ordinal))
    {
      values = LoadCulture(DefaultCulture); // 缺文件回退 zh-CN
    }

    ApplyLanguage(values ?? []);
  }

  /// <summary>确保 zh-CN 回退字典已加载；文案目录在首个属性取值前可能才被测试改定，故惰性加载。</summary>
  private void EnsureDefaults()
  {
    if (_defaultsLoaded)
    {
      return;
    }

    _defaultsLoaded = true;
    var defaults = LoadCulture(DefaultCulture);
    if (defaults is null)
    {
      return;
    }

    foreach (var pair in defaults)
    {
      _defaults[pair.Key] = pair.Value;
    }
  }

  /// <summary>读取本语言类指定文化的文案文件；文件缺失或解析失败返回 <see langword="null" />。</summary>
  /// <param name="culture">文化名。</param>
  /// <returns>扁平 key-value 字典，失败为 <see langword="null" />。</returns>
  private Dictionary<string, string>? LoadCulture(string culture)
  {
    var fileName = _fileBaseName.Length == 0
      ? $"{culture}.lang.json"
      : $"{_fileBaseName}.{culture}.lang.json";
    var path = Path.Combine(ContentDirectory, fileName);
    if (!File.Exists(path))
    {
      return null;
    }

    try
    {
      using var document = JsonDocument.Parse(File.ReadAllBytes(path));
      if (document.RootElement.ValueKind != JsonValueKind.Object)
      {
        return null;
      }

      var result = new Dictionary<string, string>(StringComparer.Ordinal);
      Flatten(document.RootElement, string.Empty, result);
      return result;
    }
    catch (Exception ex) when (ex is JsonException or IOException)
    {
      return null; // 解析失败返回 null，调用方保持当前语言
    }
  }

  /// <summary>把嵌套 JSON 对象拍平为点分键（多层用点连接）；非字符串值忽略。</summary>
  private static void Flatten(JsonElement node, string prefix, Dictionary<string, string> result)
  {
    foreach (var property in node.EnumerateObject())
    {
      var fullKey = prefix.Length == 0 ? property.Name : prefix + "." + property.Name;

      switch (property.Value.ValueKind)
      {
        case JsonValueKind.String:
          result[fullKey] = property.Value.GetString() ?? string.Empty;
          break;
        case JsonValueKind.Object:
          Flatten(property.Value, fullKey, result);
          break;
      }
    }
  }

  /// <summary>取模板的规范化形式（命中缓存则直接返回，避免每次调用重新扫描）。</summary>
  private static string Normalize(string template)
  {
    if (TemplateCache.TryGetValue(template, out var cached))
    {
      return cached;
    }

    var normalized = NormalizeCore(template);
    if (TemplateCache.Count < TemplateCacheLimit)
    {
      TemplateCache.TryAdd(template, normalized);
    }

    return normalized;
  }

  /// <summary>把具名占位符改写为按首次出现顺序编号的 <c>{0}</c> / <c>{1}</c>…，保留格式说明符与转义花括号。</summary>
  private static string NormalizeCore(string template)
  {
    var sb = new StringBuilder(template.Length + 16);
    var argMap = new Dictionary<string, int>(StringComparer.Ordinal); // 占位符 id 到参数下标的映射
    var argIndex = 0;

    for (var i = 0; i < template.Length; i++)
    {
      var c = template[i];

      // 转义字面花括号：{{ }} 原样保留给 string.Format 处理
      if (c == '{' && i + 1 < template.Length && template[i + 1] == '{')
      {
        sb.Append("{{");
        i++;
        continue;
      }

      if (c == '}' && i + 1 < template.Length && template[i + 1] == '}')
      {
        sb.Append("}}");
        i++;
        continue;
      }

      if (c == '{')
      {
        var close = template.IndexOf('}', i + 1);
        if (close < 0)
        {
          sb.Append(c); // 无闭合 }：原样输出
          continue;
        }

        var inner = template.Substring(i + 1, close - i - 1);
        var colon = inner.IndexOf(':');
        var id = colon >= 0 ? inner.Substring(0, colon) : inner;
        var format = colon >= 0 ? inner.Substring(colon) : string.Empty;

        if (IsPlaceholderId(id))
        {
          if (!argMap.TryGetValue(id, out var mapped))
          {
            mapped = argIndex;
            argMap[id] = mapped;
            argIndex++;
          }

          sb.Append('{').Append(mapped).Append(format).Append('}');
          i = close;
          continue;
        }

        sb.Append(c); // 非法占位符：原样输出
        continue;
      }

      sb.Append(c);
    }

    return sb.ToString();
  }

  /// <summary>占位符 id 合法性：全数字（如 <c>0</c>），或以字母 / 下划线开头的字母数字下划线串（如 <c>name</c>）</summary>
  private static bool IsPlaceholderId(string id)
  {
    if (id.Length == 0)
    {
      return false;
    }

    var first = id[0];
    if (char.IsDigit(first))
    {
      foreach (var c in id)
      {
        if (!char.IsDigit(c))
        {
          return false;
        }
      }

      return true;
    }

    if (!char.IsLetter(first) && first != '_')
    {
      return false;
    }

    for (var i = 1; i < id.Length; i++)
    {
      var c = id[i];
      if (!char.IsLetterOrDigit(c) && c != '_')
      {
        return false;
      }
    }

    return true;
  }
}
