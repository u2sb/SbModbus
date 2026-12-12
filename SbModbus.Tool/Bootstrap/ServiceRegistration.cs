using Microsoft.Extensions.DependencyInjection;
using SbModbus.Tool.Configuration;

namespace SbModbus.Tool.Bootstrap;

/// <summary>组合根：所有服务在此注册，按子系统拆分到 ServiceRegistration.&lt;子系统&gt;.cs。</summary>
internal static partial class ServiceRegistration
{
  /// <summary>注册全部服务。</summary>
  /// <param name="services">服务集合。</param>
  /// <param name="settings">已加载的配置。</param>
  public static void Configure(IServiceCollection services, SettingsService settings)
  {
    RegisterCore(services, settings);
    RegisterConnections(services);
    RegisterFrames(services);
    RegisterBridges(services);
    RegisterLocalization(services);
    RegisterPages(services);
    RegisterLegacy(services);
  }

  /// <summary>注册配置与核心服务。</summary>
  /// <param name="services">服务集合。</param>
  /// <param name="settings">已加载的配置。</param>
  private static void RegisterCore(IServiceCollection services, SettingsService settings) =>
    services.AddSingleton(settings);
}
