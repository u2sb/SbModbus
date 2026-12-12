using System.Text.Json;

namespace SbModbus.Tool.Tests.Localization;

/// <summary>双语文案文件一致性：每个文件的 zh-CN 与 en-US 键集合必须完全相同。</summary>
public sealed class LangFileConsistencyTests
{
  /// <summary>测试输出目录下的文案目录（与运行时默认目录的相对结构一致）。</summary>
  internal static readonly string ContentDirectory =
    Path.Combine(AppContext.BaseDirectory, "i18n", "SbModbus.Tool");

  /// <summary>文案文件基名用例：主文件 + 7 个页面文件。</summary>
  public static TheoryData<string> FileBaseNames => new()
  {
    "",
    "Serial",
    "Modbus",
    "ModbusProgram",
    "ModbusServer",
    "Bridge",
    "VirtualSerial",
    "Frames"
  };

  /// <summary>加载某文件的扁平键集合；缺失文件、非法 JSON 或非对象根都视为失败。</summary>
  internal static SortedSet<string> LoadKeys(string fileBaseName, string culture)
  {
    var fileName = fileBaseName.Length == 0 ? $"{culture}.lang.json" : $"{fileBaseName}.{culture}.lang.json";
    var path = Path.Combine(ContentDirectory, fileName);
    Assert.True(File.Exists(path), $"缺少文案文件：{path}");

    using var document = JsonDocument.Parse(File.ReadAllBytes(path));
    Assert.Equal(JsonValueKind.Object, document.RootElement.ValueKind);

    var keys = new SortedSet<string>(StringComparer.Ordinal);
    Flatten(document.RootElement, string.Empty, keys);
    return keys;
  }

  /// <summary>zh-CN 与 en-US 的键集合一致。</summary>
  [Theory]
  [MemberData(nameof(FileBaseNames))]
  public void ZhAndEn_HaveIdenticalKeySets(string fileBaseName)
  {
    var zh = LoadKeys(fileBaseName, "zh-CN");
    var en = LoadKeys(fileBaseName, "en-US");

    Assert.Equal(zh, en);
  }

  /// <summary>嵌套 JSON 对象拍平成点分键。</summary>
  private static void Flatten(JsonElement node, string prefix, SortedSet<string> keys)
  {
    foreach (var property in node.EnumerateObject())
    {
      var fullKey = prefix.Length == 0 ? property.Name : prefix + "." + property.Name;
      if (property.Value.ValueKind == JsonValueKind.Object)
      {
        Flatten(property.Value, fullKey, keys);
      }
      else
      {
        keys.Add(fullKey);
      }
    }
  }
}
