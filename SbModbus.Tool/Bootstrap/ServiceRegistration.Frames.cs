using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SbModbus.Tool.Configuration;
using SbModbus.Tool.Frames;
using Zio;

namespace SbModbus.Tool.Bootstrap;

/// <summary>帧子系统服务注册。</summary>
internal static partial class ServiceRegistration
{
  /// <summary>注册帧子系统。</summary>
  /// <param name="services">服务集合。</param>
  private static void RegisterFrames(IServiceCollection services)
  {
    // Configure 的 settings 参数不在本文件作用域内，统一经容器取 SettingsService。
    services.AddSingleton(sp => new FrameBus(sp.GetRequiredService<SettingsService>().Settings.Frames));
    services.AddSingleton<FrameChannelNames>();
    services.AddSingleton<FrameKeyAllocator>();
    services.AddSingleton(sp => new FrameHistoryStore(
      SbZio.FileSystem.ConvertPathToInternal(new UPath("/Logs/Frames")),
      sp.GetRequiredService<SettingsService>().Settings.Frames.RetentionDays));
    services.AddSingleton(sp => new FrameLogPump(
      sp.GetRequiredService<FrameBus>(),
      sp.GetRequiredService<SettingsService>().Settings.Frames,
      sp.GetRequiredService<FrameChannelNames>(),
      sp.GetRequiredService<FrameHistoryStore>(),
      sp.GetRequiredService<ILogger<FrameLogPump>>()));
    services.AddSingleton<IHostedService>(sp => sp.GetRequiredService<FrameLogPump>());
    services.AddSingleton<SyntheticFrameSource>();
  }
}
