using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Styling;

namespace SbModbus.Tool.Tests.Themes;

/// <summary>方角约束：BestRadius* token 值与 Themes 源码内的 CornerRadius 字面量。</summary>
public sealed class ThemeSquareCornersTests
{
  /// <summary>必须为 0 的语义圆角 token（设计稿 §5.1：Card/Control/Button/Input/Popup/Dialog/Tag/Focus）。</summary>
  private static readonly string[] SemanticRadiusKeys =
  [
    "BestRadiusCard",
    "BestRadiusControl",
    "BestRadiusButton",
    "BestRadiusInput",
    "BestRadiusPopup",
    "BestRadiusDialog",
    "BestRadiusTag",
    "BestRadiusFocus"
  ];

  /// <summary>腰型开关轨道豁免（语义圆形：值 = 轨道高 / 2；Best.Style 同款行为）。</summary>
  private static readonly Dictionary<string, int> SemanticPillExemptions = new(StringComparer.Ordinal)
  {
    ["ToggleSwitchDefaultCornerRadius"] = 10,
    ["ToggleSwitchIndicatorCornerRadius"] = 8
  };

  /// <summary>属性形式字面量：CornerRadius="0,0,0,0"；{DynamicResource ...} 形式不在匹配值内当作字面量。</summary>
  private static readonly Regex AttributeLiteral = new("CornerRadius\\s*=\\s*\"([^\"]+)\"");

  /// <summary>资源定义元素：&lt;CornerRadius x:Key="K"&gt;v&lt;/CornerRadius&gt;。</summary>
  private static readonly Regex ElementLiteral = new(
    "<CornerRadius\\s+([^>]*)>([^<]+)</CornerRadius>");

  /// <summary>Themes 源码目录。</summary>
  private static string ThemesSourceRoot =>
    Path.Combine(AppContext.BaseDirectory, "ThemesSource");

  /// <summary>八个语义圆角 token 在 Light / Dark 下均为 0，BestRadiusPill 保持腰型 999。</summary>
  [Fact]
  public async Task SemanticBestRadiusTokens_AreZero_PillStaysPill()
  {
    await ThemeTestHost.DispatchAsync(() =>
    {
      foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
      {
        foreach (var key in SemanticRadiusKeys)
        {
          var found = Application.Current!.TryFindResource(key, variant, out var value);
          Assert.True(found, $"{key} 在 {variant} 下缺失");
          var radius = Assert.IsType<CornerRadius>(value);
          Assert.True(radius == default, $"{key} 在 {variant} 下应为 0，实际 {radius}");
        }

        var pillFound = Application.Current!.TryFindResource("BestRadiusPill", variant, out var pillValue);
        Assert.True(pillFound, "BestRadiusPill 在 " + variant + " 下缺失");
        var pill = Assert.IsType<CornerRadius>(pillValue);
        Assert.True(pill.TopLeft >= 100, $"BestRadiusPill 应保持腰型，实际 {pill}");
      }
    });
  }

  /// <summary>Themes 源码内无非 0 的 CornerRadius 字面量（token 引用与声明豁免的腰型键除外）。</summary>
  [Fact]
  public void ThemesSource_HasNoNonZeroCornerRadiusLiterals()
  {
    var files = Directory.EnumerateFiles(ThemesSourceRoot, "*.axaml", SearchOption.AllDirectories).ToList();
    Assert.NotEmpty(files);

    var violations = new List<string>();
    foreach (var file in files)
    {
      var text = File.ReadAllText(file);
      var name = Path.GetFileName(file);

      foreach (var m in AttributeLiteral.Matches(text).Cast<Match>())
      {
        var raw = m.Groups[1].Value.Trim();
        if (raw.StartsWith('{'))
        {
          // token 引用（DynamicResource / StaticResource / TemplateBinding），由 token 值测试覆盖。
          continue;
        }

        if (ParseMax(raw) is > 0)
        {
          violations.Add($"{name}: CornerRadius=\"{raw}\" 非法（属性字面量非 0）");
        }
      }

      foreach (var m in ElementLiteral.Matches(text).Cast<Match>())
      {
        var tag = m.Groups[1].Value;
        var key = Regex.Match(tag, "x:Key\\s*=\\s*\"([^\"]+)\"").Groups[1].Value;
        var raw = m.Groups[2].Value.Trim();
        var max = ParseMax(raw);

        if (key.StartsWith("BestRadius", StringComparison.Ordinal))
        {
          // 圆角 token：语义 8 键已由资源值测试断言；Pill 与 2/4/6/8 备用档允许非 0。
          continue;
        }

        if (key.Length == 0)
        {
          if (max > 0)
          {
            violations.Add($"{name}: 匿名 <CornerRadius>{raw}</CornerRadius> 非法（无键字面量非 0）");
          }

          continue;
        }

        if (SemanticPillExemptions.TryGetValue(key, out var expected))
        {
          if (max != expected)
          {
            violations.Add($"{name}: {key} 应为 {expected}（腰型豁免值），实际 {raw}");
          }

          continue;
        }

        if (max > 0)
        {
          violations.Add($"{name}: {key} = {raw} 非法（CornerRadius 资源定义非 0 且不在豁免表内）");
        }
      }
    }

    Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
  }

  /// <summary>解析 "a,b,c,d" 形式的最大分量；无法解析返回 -1。</summary>
  /// <param name="raw">字面量原文。</param>
  /// <returns>最大分量值。</returns>
  private static int ParseMax(string raw)
  {
    var parts = raw.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    if (parts.Length == 0)
    {
      return -1;
    }

    var max = -1;
    foreach (var part in parts)
    {
      if (!int.TryParse(part, out var value))
      {
        return -1;
      }

      max = Math.Max(max, value);
    }

    return max;
  }
}
