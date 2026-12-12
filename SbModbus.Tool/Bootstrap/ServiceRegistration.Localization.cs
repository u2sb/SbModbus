using Microsoft.Extensions.DependencyInjection;
using SbModbus.Tool.Localization;

namespace SbModbus.Tool.Bootstrap;

/// <summary>本地化服务注册。</summary>
internal static partial class ServiceRegistration
{
  /// <summary>注册本地化。</summary>
  /// <param name="services">服务集合。</param>
  private static void RegisterLocalization(IServiceCollection services) =>
    services.AddSingleton<LocalizationService>();
}
