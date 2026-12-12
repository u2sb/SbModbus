using Microsoft.Extensions.DependencyInjection;
using SbModbus.Tool.Infrastructure;
using SbModbus.Tool.ViewModels;

namespace SbModbus.Tool.Bootstrap;

/// <summary>旧 UI 过渡期服务注册；外壳切换后随旧代码一起删除。</summary>
internal static partial class ServiceRegistration
{
  /// <summary>注册旧 UI 现在需要的全部服务，生命周期与重构前 App.axaml.cs 的写法一致。</summary>
  /// <param name="services">服务集合。</param>
  private static void RegisterLegacy(IServiceCollection services)
  {
    services.AddSingleton<AppSettings>();
    services.AddSingleton<ChannelManager>();
    services.AddSingleton<MainWindowViewModel>();
    services.AddTransient<ConnectionsPageViewModel>();
    services.AddTransient<SerialAssistantPageViewModel>();
    services.AddTransient<ModbusClientPageViewModel>();
    services.AddTransient<ModbusServerPageViewModel>();
    services.AddTransient<FramesPageViewModel>();
  }
}
