using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Styling;

namespace SbModbus.Tool.Tests.Themes;

/// <summary>主题资源键完整性：Themes 源码引用的每个资源键都必须可解析（Light / Dark 各一遍）。</summary>
public sealed class ThemeResourceKeyTests
{
  /// <summary>资源引用语法：{DynamicResource X} / {StaticResource X}（含嵌套在长标记里的情况）。</summary>
  private static readonly Regex MarkupReference = new(
    @"\{\s*(?:DynamicResource|StaticResource)\s+([A-Za-z_][\w.\-]*?)\s*[|,}]");

  /// <summary>元素别名引用：&lt;StaticResource x:Key="A" ResourceKey="B" /&gt;。</summary>
  private static readonly Regex ElementReference = new("ResourceKey\\s*=\\s*\"([^\"]+)\"");

  /// <summary>资源定义：任何 x:Key（含 {x:Type ...} 形式的 ControlTheme）。</summary>
  private static readonly Regex DefinedKey = new("x:Key\\s*=\\s*\"([^\"]+)\"");

  /// <summary>Themes 源码目录（测试输出 ThemesSource\ 下，与 Tool 工程目录结构一致）。</summary>
  private static string ThemesSourceRoot =>
    Path.Combine(AppContext.BaseDirectory, "ThemesSource");

  /// <summary>Light / Dark 变体下，全部被引用键均可经应用资源解析或已在 Themes 源码内定义。</summary>
  [Fact]
  public async Task AllReferencedResourceKeys_Resolve_InBothVariants()
  {
    await ThemeTestHost.DispatchAsync(() =>
    {
      var files = Directory.EnumerateFiles(ThemesSourceRoot, "*.axaml", SearchOption.AllDirectories).ToList();
      Assert.NotEmpty(files);

      var defined = new HashSet<string>(StringComparer.Ordinal);
      var references = new List<(string Key, string File)>();
      foreach (var file in files)
      {
        var text = File.ReadAllText(file);
        defined.UnionWith(DefinedKey.Matches(text).Select(m => m.Groups[1].Value));
        foreach (var m in MarkupReference.Matches(text).Cast<Match>())
        {
          references.Add((m.Groups[1].Value, file));
        }

        foreach (var m in ElementReference.Matches(text).Cast<Match>())
        {
          references.Add((m.Groups[1].Value, file));
        }
      }

      Assert.NotEmpty(references);

      foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
      {
        var failures = new List<string>();
        foreach (var (key, file) in references.Distinct())
        {
          if (defined.Contains(key))
          {
            // 源码内有 x:Key 定义（含 ControlTheme 键），视为可解析。
            continue;
          }

          if (!Application.Current!.TryFindResource(key, variant, out _))
          {
            failures.Add($"{Path.GetFileName(file)}: '{key}' 在 {variant} 下不可解析");
          }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
      }
    });
  }
}
