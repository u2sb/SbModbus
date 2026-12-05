using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using SbModbus.Tool.Infrastructure;
using SbModbus.Tool.ViewModels;
using SbModbus.Tool.Views;

namespace SbModbus.Tool;

public class App : Application
{
  public static IServiceProvider Services { get; private set; } = default!;

  public override void Initialize() => AvaloniaXamlLoader.Load(this);

  public override void OnFrameworkInitializationCompleted()
  {
    Services = new ServiceCollection()
      .AddSingleton<AppSettings>()
      .AddSingleton<ChannelManager>()
      .AddSingleton<MainWindowViewModel>()
      .AddTransient<ConnectionsPageViewModel>()
      .AddTransient<SerialAssistantPageViewModel>()
      .AddTransient(sp => new ModbusRtuPageViewModel(
        sp.GetRequiredService<ChannelManager>(), sp.GetRequiredService<AppSettings>()))
      .AddTransient(sp => new ModbusTcpPageViewModel(
        sp.GetRequiredService<ChannelManager>(), sp.GetRequiredService<AppSettings>()))
      .AddTransient<ModbusServerPageViewModel>()
      .AddTransient<FramesPageViewModel>()
      .BuildServiceProvider();

    if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
    {
      desktop.MainWindow = new MainWindow
      {
        DataContext = Services.GetRequiredService<MainWindowViewModel>()
      };
    }

    base.OnFrameworkInitializationCompleted();
  }
}
