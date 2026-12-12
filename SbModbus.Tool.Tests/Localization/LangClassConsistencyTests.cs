using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using SbModbus.Tool.Localization;

namespace SbModbus.Tool.Tests.Localization;

/// <summary>Lang 类与文案文件一致性：属性数量、键映射、双语言取值与占位符 Format 方法。</summary>
public sealed class LangClassConsistencyTests
{
  /// <summary>带占位符文案的文件（主文件与串口助手没有占位符键）。</summary>
  private static readonly string[] FilesWithPlaceholders =
    ["Modbus", "ModbusProgram", "ModbusServer", "Bridge", "VirtualSerial", "Frames"];

  /// <summary>Lang 类与文案文件基名用例（Theory 数据源）。</summary>
  public static TheoryData<Type, string> Cases => new()
  {
    { typeof(Lang), "" },
    { typeof(SerialLang), "Serial" },
    { typeof(ModbusLang), "Modbus" },
    { typeof(ModbusProgramLang), "ModbusProgram" },
    { typeof(ModbusServerLang), "ModbusServer" },
    { typeof(BridgeLang), "Bridge" },
    { typeof(VirtualSerialLang), "VirtualSerial" },
    { typeof(FramesLang), "Frames" }
  };

  /// <summary>文案目录指到测试输出（防止默认目录被改）。</summary>
  public LangClassConsistencyTests()
  {
    LangBase.ContentDirectory = LangFileConsistencyTests.ContentDirectory;
  }

  /// <summary>PropertyNames 数量与 zh-CN 文件的键数一致，且属性名与键按生成规则一一对应。</summary>
  [Theory]
  [MemberData(nameof(Cases))]
  public void PropertyNames_MatchJsonKeys(Type type, string fileBaseName)
  {
    var keys = LangFileConsistencyTests.LoadKeys(fileBaseName, "zh-CN");
    var propertyNames = GetPropertyNames(type);

    Assert.Equal(keys.Count, propertyNames.Length);
    Assert.Equal(
      keys.Select(ToPropertyName).OrderBy(name => name, StringComparer.Ordinal),
      propertyNames.OrderBy(name => name, StringComparer.Ordinal));
  }

  /// <summary>切到 zh-CN 与 en-US 后，每个属性取值非空且不等于键名（防回退到键名）。</summary>
  [Theory]
  [MemberData(nameof(Cases))]
  public void PropertyValues_ResolveInBothLanguages(Type type, string fileBaseName)
  {
    var instance = (LangBase)GetInstance(type);
    var properties = GetStringProperties(type);

    foreach (var culture in new[] { "zh-CN", "en-US" })
    {
      LangManager.SwitchCulture(culture);
      var keys = LangFileConsistencyTests.LoadKeys(fileBaseName, culture);

      foreach (var property in properties)
      {
        var value = (string)property.GetValue(instance)!;
        Assert.False(string.IsNullOrEmpty(value), $"{type.Name}.{property.Name} 在 {culture} 下为空");

        var key = ToKey(property.Name);
        Assert.True(keys.Contains(key), $"{type.Name}.{property.Name} 没有对应键 {key}");
        Assert.NotEqual(key, value);
      }
    }
  }

  /// <summary>带占位符的键都有 Format 方法；传入参数后结果包含各参数文本，且属性本身在 PropertyNames 里。</summary>
  [Theory]
  [MemberData(nameof(Cases))]
  public void PlaceholderKeys_HaveFormatMethods(Type type, string fileBaseName)
  {
    var instance = (LangBase)GetInstance(type);
    var propertyNames = GetPropertyNames(type);
    var values = LoadValues(fileBaseName, "zh-CN");

    LangManager.SwitchCulture("zh-CN");

    var formatCaseCount = 0;
    foreach (var pair in values)
    {
      var placeholderIds = PlaceholderIds(pair.Value);
      if (placeholderIds.Count == 0)
      {
        continue;
      }

      formatCaseCount++;
      var propertyName = ToPropertyName(pair.Key);
      var method = type.GetMethod("Format" + propertyName, BindingFlags.Public | BindingFlags.Instance);
      Assert.True(method is not null, $"{type.Name} 缺少 Format{propertyName}");

      var args = placeholderIds.Select((_, i) => (object)$"<arg{i}>").ToArray();
      var result = Assert.IsType<string>(method!.Invoke(instance, [args]));

      for (var i = 0; i < placeholderIds.Count; i++)
      {
        Assert.Contains($"<arg{i}>", result);
      }

      Assert.Contains(propertyName, propertyNames);
    }

    // 主文件与串口助手没有占位符键；其余文件必须真的覆盖到 Format 方法
    if (FilesWithPlaceholders.Contains(fileBaseName))
    {
      Assert.True(formatCaseCount > 0, $"{fileBaseName} 应有占位符键");
    }
    else
    {
      Assert.Equal(0, formatCaseCount);
    }
  }

  /// <summary>读取 LangBase 的 protected PropertyNames。</summary>
  private static string[] GetPropertyNames(Type type)
  {
    var instance = GetInstance(type);
    var property = typeof(LangBase).GetProperty("PropertyNames", BindingFlags.NonPublic | BindingFlags.Instance);
    Assert.NotNull(property);
    return (string[])property!.GetValue(instance)!;
  }

  /// <summary>取 Lang 单例。</summary>
  private static object GetInstance(Type type)
  {
    var instance = type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
    Assert.NotNull(instance);
    return instance!.GetValue(null)!;
  }

  /// <summary>公开的 string 实例属性（即文案属性，Format 方法与 Instance 不在其中）。</summary>
  private static PropertyInfo[] GetStringProperties(Type type) =>
    type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
      .Where(property => property.PropertyType == typeof(string) && property.GetIndexParameters().Length == 0)
      .ToArray();

  /// <summary>读取某文件的扁平键值对。</summary>
  private static Dictionary<string, string> LoadValues(string fileBaseName, string culture)
  {
    var values = new Dictionary<string, string>(StringComparer.Ordinal);
    var fileName = fileBaseName.Length == 0 ? $"{culture}.lang.json" : $"{fileBaseName}.{culture}.lang.json";
    var path = Path.Combine(LangFileConsistencyTests.ContentDirectory, fileName);

    using var document = JsonDocument.Parse(File.ReadAllBytes(path));
    Flatten(document.RootElement, string.Empty, values);
    return values;
  }

  /// <summary>嵌套 JSON 对象拍平成点分键值。</summary>
  private static void Flatten(JsonElement node, string prefix, Dictionary<string, string> values)
  {
    foreach (var property in node.EnumerateObject())
    {
      var fullKey = prefix.Length == 0 ? property.Name : prefix + "." + property.Name;
      if (property.Value.ValueKind == JsonValueKind.Object)
      {
        Flatten(property.Value, fullKey, values);
      }
      else
      {
        values[fullKey] = property.Value.ToString();
      }
    }
  }

  /// <summary>取模板里的占位符 id（数字或字母/下划线开头串；与 Interpolate 的判定一致）。</summary>
  private static List<string> PlaceholderIds(string template)
  {
    var ids = new List<string>();
    foreach (Match match in Regex.Matches(template, @"\{([^{}]+)\}"))
    {
      var inner = match.Groups[1].Value;
      var colon = inner.IndexOf(':');
      var id = colon >= 0 ? inner[..colon] : inner;
      if (Regex.IsMatch(id, @"^[0-9]+$") || Regex.IsMatch(id, @"^[A-Za-z_][A-Za-z0-9_]*$"))
      {
        ids.Add(id);
      }
    }

    return ids;
  }

  /// <summary>属性名反推键名：段首字母小写后用点连接（生成规则的逆变换，覆盖本项目全部键形态）。</summary>
  private static string ToKey(string propertyName)
  {
    var segments = propertyName.Split('_');
    for (var i = 0; i < segments.Length; i++)
    {
      segments[i] = segments[i].Length == 0
        ? segments[i]
        : char.ToLowerInvariant(segments[i][0]) + segments[i][1..];
    }

    return string.Join('.', segments);
  }

  /// <summary>键名转属性名：与 Best.I18n KeyNameHelper 同规则（段间下划线、每段首字母大写）。</summary>
  private static string ToPropertyName(string key)
  {
    var sb = new System.Text.StringBuilder();
    var startOfSegment = true;
    foreach (var ch in key)
    {
      if (ch is '.' or '-' or '_' || char.IsWhiteSpace(ch))
      {
        startOfSegment = true;
        continue;
      }

      if (!char.IsLetterOrDigit(ch))
      {
        continue;
      }

      if (startOfSegment && sb.Length > 0)
      {
        sb.Append('_');
      }

      sb.Append(startOfSegment ? char.ToUpperInvariant(ch) : ch);
      startOfSegment = false;
    }

    return sb.ToString();
  }
}
