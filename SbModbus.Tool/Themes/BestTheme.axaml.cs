using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Styling;

namespace SbModbus.Tool.Themes;

/// <summary>SbModbus.Tool 主题入口（基于官方 Semi.Avalonia 层的 Best 覆盖主题）。</summary>
/// <remarks>
///   <para>使用方式：在 <c>Application.Styles</c> 中先挂载 <c>&lt;semi:SemiTheme /&gt;</c>，最后追加 <c>&lt;theme:BestTheme /&gt;</c>（唯一，且置于末尾）。</para>
///   <para>挂载顺序保证同名资源由 Best 覆盖层生效；语义画刷经 ThemeDictionaries 按 Light / Dark 解析，先加载 Semi 层、后加载 Best 层，避免像素漂移。</para>
/// </remarks>
public sealed partial class BestTheme : Styles
{
  /// <summary>全局 UI 字体资源键（<see cref="FontFamily" /> 属性写入的目标；ControlTheme 以 DynamicResource 引用）。</summary>
  public const string FontFamilyKey = "BestFontFamily";

  /// <summary>等宽字体资源键（日志/报文/十六进制；<see cref="FontFamilyMono" /> 属性写入的目标）。</summary>
  public const string FontFamilyMonoKey = "BestFontFamilyMono";

  /// <summary>初始化 <see cref="BestTheme" />：加载 Best 覆盖层（Semantic 变体 + Dimensions/Controls + Base 样式）。</summary>
  public BestTheme()
  {
    // Best 覆盖层（Semantic/Tokens/Controls/Base）；Semi 层由 App.axaml 在本主题之前挂载
    AvaloniaXamlLoader.Load(this);
  }

  /// <summary>全局 UI 字体（默认：思源黑体 CN、Source Han Sans CN、PingFang SC、Microsoft YaHei UI、Segoe UI、sans-serif）。</summary>
  /// <remarks>
  ///   <para>应用可在挂载主题后整体替换字体，例如：</para>
  ///   <code>theme.FontFamily = new FontFamily("思源宋体 CN");</code>
  /// </remarks>
  public FontFamily? FontFamily
  {
    get => Resources.TryGetValue(FontFamilyKey, out var value) ? value as FontFamily : null;
    set
    {
      if (value is not null)
      {
        Resources[FontFamilyKey] = value;
      }
    }
  }

  /// <summary>等宽字体（日志、报文、十六进制数据展示；默认等距更纱黑体 SC 回退链）。</summary>
  /// <remarks>应用可整体替换（例如换成 Cascadia Mono）。</remarks>
  public FontFamily? FontFamilyMono
  {
    get => Resources.TryGetValue(FontFamilyMonoKey, out var value) ? value as FontFamily : null;
    set
    {
      if (value is not null)
      {
        Resources[FontFamilyMonoKey] = value;
      }
    }
  }
}
