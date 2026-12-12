using Microsoft.Extensions.DependencyInjection;
using SbModbus.Tool.Bridges;
using SbModbus.Tool.HHD;

namespace SbModbus.Tool.Bootstrap;

internal static partial class ServiceRegistration
{
  /// <summary>注册桥接管理与虚拟串口服务。</summary>
  /// <param name="services">服务集合。</param>
  private static void RegisterBridges(IServiceCollection services)
  {
    services.AddSingleton<BridgeManager>();
    services.AddSingleton<HhdVirtualSerialService>();
  }
}
