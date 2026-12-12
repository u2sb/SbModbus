namespace SbModbus.Tool.ViewModels.Shell;

/// <summary>导航项。</summary>
/// <param name="key">页面键。</param>
/// <param name="title">标题。</param>
/// <param name="glyph">图标字形。</param>
public sealed class NavItem(string key, string title, string glyph)
{
  /// <summary>页面键。</summary>
  public string Key { get; } = key;

  /// <summary>标题。</summary>
  public string Title { get; } = title;

  /// <summary>图标字形。</summary>
  public string Glyph { get; } = glyph;
}
