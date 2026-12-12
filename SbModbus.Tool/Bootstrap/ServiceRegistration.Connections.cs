using Microsoft.Extensions.DependencyInjection;

using SbModbus.Tool.Connections;

namespace SbModbus.Tool.Bootstrap;

/// <summary>连接层服务注册。</summary>
internal static partial class ServiceRegistration
{
  /// <summary>注册连接层。</summary>
  /// <param name="services">服务集合。</param>
  private static void RegisterConnections(IServiceCollection services)
  {
    services.AddSingleton<ChannelManager>();
    services.AddSingleton<IChannelManager>(sp => sp.GetRequiredService<ChannelManager>());
    services.AddSingleton<IChannelSessions>(sp => sp.GetRequiredService<ChannelManager>());
  }
}
