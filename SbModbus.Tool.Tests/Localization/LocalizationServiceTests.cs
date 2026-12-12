using Microsoft.Extensions.Logging.Abstractions;
using SbModbus.Tool.Configuration;
using SbModbus.Tool.Localization;
using SbModbus.Tool.Tests.TestSupport;
using Zio;
using Zio.FileSystems;

namespace SbModbus.Tool.Tests.Localization;

/// <summary>LocalizationService 的切换、事件与持久化测试。</summary>
public sealed class LocalizationServiceTests
{
  /// <summary>Switch 改变当前语言、触发 LanguageChanged、标记配置脏并把语言写入配置文件。</summary>
  [Fact]
  public async Task Switch_UpdatesLanguage_FiresEvent_AndMarksDirty()
  {
    using var temp = new TempDirectory();
    using var fileSystem = CreateFileSystem(temp.FullPath);
    var settings = SettingsService.Load(fileSystem);
    var localization = CreateService(settings);

    localization.Initialize();
    Assert.Equal("zh-CN", localization.CurrentLanguage);
    Assert.Equal("zh-CN", LangManager.CurrentCulture);

    var eventCount = 0;
    localization.LanguageChanged += (_, _) => eventCount++;

    localization.Switch("en-US");

    Assert.Equal("en-US", localization.CurrentLanguage);
    Assert.Equal("en-US", LangManager.CurrentCulture);
    Assert.Equal(1, eventCount);
    Assert.Equal("SbModbus Debug Tools", Lang.Instance.App_Title);

    // MarkDirty 后配置文件里已带上新语言
    await settings.FlushAsync();
    Assert.True(fileSystem.FileExists(SettingsService.FilePath));
    Assert.Contains("en-US", ReadAllText(fileSystem, SettingsService.FilePath));
  }

  /// <summary>不支持的语言回退默认语言 zh-CN。</summary>
  [Fact]
  public void Switch_WithUnsupportedCulture_FallsBackToDefault()
  {
    using var temp = new TempDirectory();
    using var fileSystem = CreateFileSystem(temp.FullPath);
    var settings = SettingsService.Load(fileSystem);
    var localization = CreateService(settings);

    localization.Initialize();

    var eventCount = 0;
    localization.LanguageChanged += (_, _) => eventCount++;

    localization.Switch("fr-FR");

    Assert.Equal("zh-CN", localization.CurrentLanguage);
    Assert.Equal("zh-CN", LangManager.CurrentCulture);
    Assert.Equal(0, eventCount); // 与当前语言相同：不切换、不发事件
  }

  /// <summary>Initialize 归一化配置里的非法语言并回写。</summary>
  [Fact]
  public void Initialize_WithInvalidSavedLanguage_NormalizesToDefault()
  {
    using var temp = new TempDirectory();
    using var fileSystem = CreateFileSystem(temp.FullPath);
    var settings = SettingsService.Load(fileSystem);
    settings.Settings.Appearance.Language = "ja-JP";
    var localization = CreateService(settings);

    localization.Initialize();

    Assert.Equal("zh-CN", localization.CurrentLanguage);
    Assert.Equal("zh-CN", settings.Settings.Appearance.Language);
  }

  /// <summary>创建语言服务。</summary>
  private static LocalizationService CreateService(SettingsService settings) =>
    new(settings, NullLogger<LocalizationService>.Instance);

  /// <summary>以临时目录为根的物理文件系统（等价 SbZio 的装配方式）。</summary>
  /// <param name="root">临时根目录。</param>
  private static IFileSystem CreateFileSystem(string root)
  {
    var physical = new PhysicalFileSystem();
    return new SubFileSystem(physical, physical.ConvertPathFromInternal(Path.GetFullPath(root)));
  }

  /// <summary>读取文件系统内的文本文件。</summary>
  private static string ReadAllText(IFileSystem fileSystem, UPath path)
  {
    using var stream = fileSystem.OpenFile(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    using var reader = new StreamReader(stream);
    return reader.ReadToEnd();
  }
}
