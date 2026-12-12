using System.Text;

namespace SbModbus.Tool.Frames;

/// <summary>可选文本编码；名称同时用于配置持久化和下拉显示。</summary>
/// <param name="Name">显示名。</param>
/// <param name="Encoding">编码实例。</param>
public sealed record TextEncodingOption(string Name, Encoding Encoding);

/// <summary>串口页可选的文本编码。</summary>
/// <remarks>GBK、GB18030、Big5 等代码页编码不在默认提供程序里，需要先注册代码页提供程序。</remarks>
public static class TextEncodingCatalog
{
  /// <summary>默认编码名。</summary>
  public const string DefaultName = "UTF-8";

  static TextEncodingCatalog()
  {
    // 字段初始化器先于静态构造函数执行，代码页编码必须在构造 Options 前完成注册。
    Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    Options =
    [
      new("UTF-8", new UTF8Encoding(false)),
      new("ASCII", Encoding.ASCII),
      new("GBK", Encoding.GetEncoding(936)),
      new("GB18030", Encoding.GetEncoding(54936)),
      new("Big5", Encoding.GetEncoding(950)),
      new("UTF-16 LE", Encoding.Unicode),
      new("UTF-16 BE", Encoding.BigEndianUnicode),
      new("ISO-8859-1", Encoding.Latin1)
    ];
  }

  /// <summary>全部可选编码。</summary>
  public static IReadOnlyList<TextEncodingOption> Options { get; }

  /// <summary>按名称取编码；未命中时回退到 UTF-8。</summary>
  /// <param name="name">编码名。</param>
  /// <returns>对应编码；名称为空或未知时返回默认项。</returns>
  public static TextEncodingOption Resolve(string? name) =>
    Options.FirstOrDefault(option => string.Equals(option.Name, name, StringComparison.OrdinalIgnoreCase))
    ?? Options[0];
}
