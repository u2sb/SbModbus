using SbModbus.Tool.Bootstrap;
using Zio;

namespace SbModbus.Tool.Tests.Bootstrap;

/// <summary>SbZio 文件系统根的路径映射测试。</summary>
public sealed class SbZioTests
{
  /// <summary>UPath "/" 映射到 AppContext.BaseDirectory，子路径映射到其下的系统绝对路径。</summary>
  [Fact]
  public void ConvertPathToInternal_ReturnsPathUnderBaseDirectory()
  {
    SbZio.Initialize();

    var path = SbZio.FileSystem.ConvertPathToInternal(new UPath("/Logs/Frames"));

    Assert.StartsWith(AppContext.BaseDirectory, path);
    Assert.EndsWith(Path.Combine("Logs", "Frames"), path);
  }

  /// <summary>根自身映射到程序目录本身。</summary>
  [Fact]
  public void ConvertPathToInternal_RootMapsToBaseDirectory()
  {
    SbZio.Initialize();

    Assert.Equal(
      AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
      SbZio.FileSystem.ConvertPathToInternal(UPath.Root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
  }

  /// <summary>重复初始化幂等：文件系统实例保持不变。</summary>
  [Fact]
  public void Initialize_IsIdempotent()
  {
    SbZio.Initialize();
    var first = SbZio.FileSystem;

    SbZio.Initialize();

    Assert.Same(first, SbZio.FileSystem);
    Assert.True(SbZio.IsInitialized);
  }
}
