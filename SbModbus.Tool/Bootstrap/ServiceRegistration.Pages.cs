using Microsoft.Extensions.DependencyInjection;
using SbModbus.Tool.ViewModels.Pages;
using SbModbus.Tool.ViewModels.Shell;

namespace SbModbus.Tool.Bootstrap;

internal static partial class ServiceRegistration
{
  /// <summary>注册外壳与七个页面；页面为单例，启动时一次性创建。</summary>
  /// <param name="services">服务集合。</param>
  private static void RegisterPages(IServiceCollection services)
  {
    // 外壳视图模型是窗口自身的上下文，显式注册便于排错。
    services.AddSingleton<MainWindowViewModel>();

    services.AddSingleton<ConnectionsPageViewModel>();
    services.AddSingleton<SerialAssistantPageViewModel>();
    services.AddSingleton<ModbusClientPageViewModel>();
    services.AddSingleton<ModbusServerPageViewModel>();
    services.AddSingleton<BridgePageViewModel>();
    services.AddSingleton<VirtualSerialPageViewModel>();
    services.AddSingleton<FramesPageViewModel>();
  }
}
