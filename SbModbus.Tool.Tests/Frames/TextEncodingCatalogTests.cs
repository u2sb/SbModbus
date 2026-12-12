using SbModbus.Tool.Frames;

namespace SbModbus.Tool.Tests.Frames;

/// <summary>文本编码目录测试：选项清单与按名解析回退。</summary>
public sealed class TextEncodingCatalogTests
{
  /// <summary>目录以 UTF-8 开头共 8 项，UTF-8 无 BOM。</summary>
  [Fact]
  public void Options_StartsWithBomLessUtf8()
  {
    Assert.Equal(8, TextEncodingCatalog.Options.Count);
    Assert.Equal(TextEncodingCatalog.DefaultName, TextEncodingCatalog.Options[0].Name);
    Assert.Empty(TextEncodingCatalog.Options[0].Encoding.GetPreamble());
  }

  /// <summary>按名称解析编码，大小写不敏感。</summary>
  [Fact]
  public void Resolve_ByNameIsCaseInsensitive()
  {
    Assert.Equal(936, TextEncodingCatalog.Resolve("GBK").Encoding.CodePage);
    Assert.Same(TextEncodingCatalog.Options[0], TextEncodingCatalog.Resolve("utf-8"));
  }

  /// <summary>未知或空名称回退到默认项。</summary>
  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("unknown")]
  public void Resolve_FallsBackToDefaultWhenUnknown(string? name) =>
    Assert.Same(TextEncodingCatalog.Options[0], TextEncodingCatalog.Resolve(name));
}
