using Microsoft.Extensions.DependencyInjection;
using SbModbus.Tool.Bootstrap;
using SbModbus.Tool.Configuration;
using SbModbus.Tool.Tests.TestSupport;
using Zio.FileSystems;
using LegacyAppSettings = SbModbus.Tool.Infrastructure.AppSettings;
using LegacyChannelManager = SbModbus.Tool.Infrastructure.ChannelManager;

namespace SbModbus.Tool.Tests.Bootstrap;

/// <summary>组合根注册测试：容器能构建，配置与旧 UI 类型均可解析。</summary>
public sealed class ServiceRegistrationTests
{
  /// <summary>Configure 注册出完整容器：SettingsService 与旧 UI 类型都能解析。</summary>
  [Fact]
  public void Configure_BuildsContainerWithSettingsAndLegacyServices()
  {
    using var temp = new TempDirectory();
    var physical = new PhysicalFileSystem();
    using var fileSystem = new SubFileSystem(physical, physical.ConvertPathFromInternal(temp.FullPath));
    var settings = SettingsService.Load(fileSystem);

    var services = new ServiceCollection();
    ServiceRegistration.Configure(services, settings);
    using var provider = services.BuildServiceProvider();

    Assert.Same(settings, provider.GetRequiredService<SettingsService>());

    // 旧 UI 的 VM 经静态属性取服务，先接上容器再解析窗口上下文
    App.Services = provider;
    Assert.NotNull(provider.GetRequiredService<LegacyAppSettings>());
    Assert.NotNull(provider.GetRequiredService<LegacyChannelManager>());
    Assert.NotNull(provider.GetRequiredService<ViewModels.MainWindowViewModel>());
    Assert.NotNull(provider.GetRequiredService<ViewModels.ConnectionsPageViewModel>());
    Assert.NotNull(provider.GetRequiredService<ViewModels.SerialAssistantPageViewModel>());
    Assert.NotNull(provider.GetRequiredService<ViewModels.ModbusClientPageViewModel>());
    Assert.NotNull(provider.GetRequiredService<ViewModels.ModbusServerPageViewModel>());
    Assert.NotNull(provider.GetRequiredService<ViewModels.FramesPageViewModel>());
  }
}
