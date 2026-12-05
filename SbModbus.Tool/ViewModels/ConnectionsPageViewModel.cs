using System.Collections.ObjectModel;
using System.IO.Ports;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using SbModbus.Tool.Infrastructure;

namespace SbModbus.Tool.ViewModels;

/// <summary>连接管理页：通道配置的增删改与打开/关闭。</summary>
public partial class ConnectionsPageViewModel : ObservableObject, IDisposable
{
  private readonly ChannelManager _channels;
  private readonly AppSettings _settings;

  public ConnectionsPageViewModel()
  {
    _channels = App.Services.GetRequiredService<ChannelManager>();
    _settings = App.Services.GetRequiredService<AppSettings>();
    _channels.Changed += OnChannelsChanged;
    SelectedProfile = Profiles.FirstOrDefault();
    RefreshSerialPorts();
  }

  /// <summary>通道列表。</summary>
  public ObservableCollection<ChannelProfile> Profiles => _channels.Profiles;

  [ObservableProperty]
  public partial ChannelProfile? SelectedProfile { get; set; }

  /// <summary>状态文本。</summary>
  [ObservableProperty]
  public partial string StatusText { get; set; } = string.Empty;

  public string[] ParityNames { get; } = ["None", "Odd", "Even", "Mark", "Space"];

  public string[] StopBitsNames { get; } = ["None", "1", "2", "1.5"];

  public int[] DataBitsValues { get; } = [5, 6, 7, 8];

  public EndpointKind[] Endpoints { get; } = [.. Enum.GetValues<EndpointKind>()];

  public ChannelProtocol[] Protocols { get; } = [.. Enum.GetValues<ChannelProtocol>()];

  public ObservableCollection<string> SerialPortNames { get; } = [];

  public void Dispose()
  {
    _channels.Changed -= OnChannelsChanged;
  }

  partial void OnSelectedProfileChanged(ChannelProfile? oldValue, ChannelProfile? newValue)
  {
    if (oldValue is not null)
    {
      oldValue.PropertyChanged -= OnProfileChanged;
    }

    if (newValue is not null)
    {
      newValue.PropertyChanged += OnProfileChanged;
    }

    RefreshStatus();
  }

  private void OnProfileChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
  {
    _settings.Channels = [.. Profiles];
    _settings.Save();
  }

  private void OnChannelsChanged() => RefreshStatus();

  private void RefreshStatus()
  {
    if (SelectedProfile is null)
    {
      StatusText = "未选择通道";
      return;
    }

    var runtime = _channels.GetRuntime(SelectedProfile);
    StatusText = runtime.IsOpen
      ? $"已打开（会话 {runtime.Sessions.Count}）"
      : runtime.LastError is { Length: > 0 } error ? $"未打开：{error}" : "未打开";
  }

  [RelayCommand]
  private void Add()
  {
    SelectedProfile = _channels.Add();
    _settings.Save();
  }

  [RelayCommand]
  private void Copy()
  {
    if (SelectedProfile is not null)
    {
      SelectedProfile = _channels.Copy(SelectedProfile);
      _settings.Save();
    }
  }

  [RelayCommand]
  private void Remove()
  {
    if (SelectedProfile is not null)
    {
      _channels.Remove(SelectedProfile);
      SelectedProfile = Profiles.FirstOrDefault();
      _settings.Save();
    }
  }

  [RelayCommand]
  private async Task OpenAsync()
  {
    if (SelectedProfile is null)
    {
      return;
    }

    var ok = await _channels.OpenAsync(SelectedProfile);
    RefreshStatus();
    if (!ok)
    {
      StatusText = $"打开失败：{_channels.GetRuntime(SelectedProfile).LastError}";
    }
    else
    {
      StatusText = "已打开";
    }
  }

  [RelayCommand]
  private async Task CloseAsync()
  {
    if (SelectedProfile is null)
    {
      return;
    }

    await _channels.CloseAsync(SelectedProfile);
    RefreshStatus();
  }

  [RelayCommand]
  private void RefreshPorts() => RefreshSerialPorts();

  private void RefreshSerialPorts()
  {
    SerialPortNames.Clear();
    foreach (var name in SerialPort.GetPortNames())
    {
      SerialPortNames.Add(name);
    }

    if (SerialPortNames.Count == 0)
    {
      SerialPortNames.Add("None");
    }
  }
}
