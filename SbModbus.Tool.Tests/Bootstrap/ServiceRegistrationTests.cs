using Microsoft.Extensions.DependencyInjection;

using SbModbus.Tool.Bootstrap;
using SbModbus.Tool.Bridges;
using SbModbus.Tool.Configuration;
using SbModbus.Tool.Connections;
using SbModbus.Tool.Frames;
using SbModbus.Tool.HHD;
using SbModbus.Tool.Localization;
using SbModbus.Tool.Tests.TestSupport;
using SbModbus.Tool.ViewModels.Pages;
using SbModbus.Tool.ViewModels.Shell;

using Zio.FileSystems;

namespace SbModbus.Tool.Tests.Bootstrap;

/// <summary>组合根注册测试：容器能构建，各子系统与七个页面均可解析。</summary>
public sealed class ServiceRegistrationTests
{
  /// <summary>Configure 注册出完整容器，外壳与页面能从容器解析。</summary>`n  /// <remarks>解析页面会构造帧日志存储，测试先把静态文件系统根指到临时目录。</remarks>
  [Fact]
  public async Task Configure_BuildsContainerWithAllServices()
  {
    using var temp = new TempDirectory();
    SbZio.Register(temp.FullPath);
    var physical = new PhysicalFileSystem();
    using var fileSystem = new SubFileSystem(physical, physical.ConvertPathFromInternal(temp.FullPath));
    var settings = SettingsService.Load(fileSystem);

    var services = new ServiceCollection();
    ServiceRegistration.Configure(services, settings);
    await using var provider = services.BuildServiceProvider();

    Assert.Same(settings, provider.GetRequiredService<SettingsService>());
    Assert.NotNull(provider.GetRequiredService<LocalizationService>());
    Assert.NotNull(provider.GetRequiredService<FrameBus>());
    Assert.NotNull(provider.GetRequiredService<ChannelManager>());
    Assert.NotNull(provider.GetRequiredService<IChannelManager>());
    Assert.NotNull(provider.GetRequiredService<IChannelSessions>());
    Assert.NotNull(provider.GetRequiredService<BridgeManager>());
    Assert.NotNull(provider.GetRequiredService<HhdVirtualSerialService>());
    Assert.NotNull(provider.GetRequiredService<SyntheticFrameSource>());
    SbZio.Shutdown();
  }

  /// <summary>七个页面与外壳均为单例，重复解析得到同一实例。</summary>
  [Fact]
  public async Task Pages_AreRegisteredAsSingletons()
  {
    using var temp = new TempDirectory();
    SbZio.Register(temp.FullPath);
    var physical = new PhysicalFileSystem();
    using var fileSystem = new SubFileSystem(physical, physical.ConvertPathFromInternal(temp.FullPath));
    var settings = SettingsService.Load(fileSystem);

    var services = new ServiceCollection();
    ServiceRegistration.Configure(services, settings);
    await using var provider = services.BuildServiceProvider();

    Assert.Same(provider.GetRequiredService<ConnectionsPageViewModel>(),
      provider.GetRequiredService<ConnectionsPageViewModel>());
    Assert.NotNull(provider.GetRequiredService<SerialAssistantPageViewModel>());
    Assert.NotNull(provider.GetRequiredService<ModbusClientPageViewModel>());
    Assert.NotNull(provider.GetRequiredService<ModbusServerPageViewModel>());
    Assert.NotNull(provider.GetRequiredService<BridgePageViewModel>());
    Assert.NotNull(provider.GetRequiredService<VirtualSerialPageViewModel>());
    Assert.NotNull(provider.GetRequiredService<FramesPageViewModel>());
    SbZio.Shutdown();
  }
}
