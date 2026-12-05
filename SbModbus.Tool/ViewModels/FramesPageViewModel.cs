using System.Collections.ObjectModel;
using System.IO;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using SbModbus.Tool.Infrastructure;

namespace SbModbus.Tool.ViewModels;

/// <summary>报文监视页：汇总所有通道的收发帧。</summary>
public partial class FramesPageViewModel : ObservableObject, IDisposable
{
  private const int MaxRows = 5000;
  private const string AllChannels = "全部";
  private const string AllDirections = "全部";

  private readonly ChannelManager _channels;
  private readonly AppSettings _settings;
  private readonly List<FrameRecord> _buffer = [];

  public FramesPageViewModel()
  {
    _channels = App.Services.GetRequiredService<ChannelManager>();
    _settings = App.Services.GetRequiredService<AppSettings>();
    _channels.Changed += OnChannelsChanged;
    FrameBus.Instance.FrameArrived += OnFrameArrived;
    RebuildChannelOptions();
  }

  /// <summary>当前显示的帧（已过滤）。</summary>
  public ObservableCollection<FrameRecord> Frames { get; } = [];

  /// <summary>通道过滤选项。</summary>
  public ObservableCollection<string> ChannelOptions { get; } = [AllChannels];

  public string[] DirectionOptions { get; } = [AllDirections, "TX", "RX"];

  [ObservableProperty]
  public partial string ChannelFilter { get; set; } = AllChannels;

  [ObservableProperty]
  public partial string DirectionFilter { get; set; } = AllDirections;

  [ObservableProperty]
  public partial bool UseHex { get; set; } = true;

  [ObservableProperty]
  public partial bool AutoScroll { get; set; } = true;

  [ObservableProperty]
  public partial string StatusText { get; set; } = "就绪";

  /// <summary>帧追加事件（供视图滚动到末尾）。</summary>
  public event Action? FrameAdded;

  public void Dispose()
  {
    _channels.Changed -= OnChannelsChanged;
    FrameBus.Instance.FrameArrived -= OnFrameArrived;
  }

  partial void OnChannelFilterChanged(string value) => RebuildFiltered();
  partial void OnDirectionFilterChanged(string value) => RebuildFiltered();

  private void OnChannelsChanged() => RebuildChannelOptions();

  private void RebuildChannelOptions()
  {
    var current = ChannelFilter;
    ChannelOptions.Clear();
    ChannelOptions.Add(AllChannels);
    foreach (var profile in _channels.Profiles)
    {
      ChannelOptions.Add(profile.Name);
    }

    ChannelFilter = ChannelOptions.Contains(current) ? current : AllChannels;
  }

  private bool Matches(FrameRecord record)
  {
    if (ChannelFilter != AllChannels && !string.Equals(record.Channel, ChannelFilter, StringComparison.Ordinal))
    {
      return false;
    }

    return DirectionFilter == AllDirections ||
           string.Equals(record.Direction, DirectionFilter, StringComparison.Ordinal);
  }

  private void RebuildFiltered()
  {
    Dispatcher.UIThread.Post(() =>
    {
      Frames.Clear();
      foreach (var record in _buffer.Where(Matches))
      {
        Frames.Add(record);
      }

      StatusText = $"共 {_buffer.Count} 帧，显示 {Frames.Count} 帧";
      FrameAdded?.Invoke();
    });
  }

  private void OnFrameArrived(FrameRecord record)
  {
    Dispatcher.UIThread.Post(() =>
    {
      _buffer.Add(record);
      if (_buffer.Count > MaxRows)
      {
        _buffer.RemoveRange(0, _buffer.Count - MaxRows);
      }

      if (Matches(record))
      {
        Frames.Add(record);
        while (Frames.Count > MaxRows)
        {
          Frames.RemoveAt(0);
        }

        FrameAdded?.Invoke();
      }

      StatusText = $"共 {_buffer.Count} 帧，显示 {Frames.Count} 帧";
    });
  }

  [RelayCommand]
  private void Clear()
  {
    _buffer.Clear();
    Frames.Clear();
    StatusText = "已清空";
  }

  /// <summary>导出当前显示帧到日志目录。</summary>
  [RelayCommand]
  private void Export()
  {
    try
    {
      Directory.CreateDirectory(FrameRecorder.LogDirPath);
      var path = Path.Combine(FrameRecorder.LogDirPath, $"frames-export-{DateTime.Now:yyyyMMdd-HHmmss}.log");
      File.WriteAllLines(path, Frames.Select(f => f.ToLogLine()));
      StatusText = $"已导出：{path}";
    }
    catch (Exception ex)
    {
      StatusText = $"导出失败：{ex.Message}";
    }
  }
}
