using System.Collections.ObjectModel;
using System.Text;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using SbModbus.Tool.Infrastructure;
using SbModbus.Transports;

namespace SbModbus.Tool.ViewModels;

/// <summary>服务端通道的一条会话。</summary>
public sealed class SessionItem
{
  public SessionItem(ITransport transport)
  {
    Transport = transport;
    Name = transport.Name.Length > 0 ? transport.Name : transport.GetTransportInfo();
  }

  public string Name { get; }

  public ITransport Transport { get; }
}

/// <summary>串口助手：基于原始字节通道的收发调试。</summary>
public partial class SerialAssistantPageViewModel : ObservableObject, IDisposable
{
  private readonly ChannelManager _channels;
  private readonly AppSettings _settings;
  private CancellationTokenSource? _loopCts;

  public SerialAssistantPageViewModel()
  {
    _channels = App.Services.GetRequiredService<ChannelManager>();
    _settings = App.Services.GetRequiredService<AppSettings>();
    _channels.Changed += OnChannelsChanged;
    FrameBus.Instance.FrameArrived += OnFrameArrived;
    RebuildChannels();
    SelectedChannel = Channels.FirstOrDefault();
    LoadSettings();
  }

  /// <summary>可选通道（原始字节类）。</summary>
  public ObservableCollection<ChannelProfile> Channels { get; } = [];

  [ObservableProperty]
  public partial ChannelProfile? SelectedChannel { get; set; }

  [ObservableProperty]
  public partial bool IsOpen { get; set; }

  [ObservableProperty]
  public partial string StatusText { get; set; } = "未打开";

  public ObservableCollection<SessionItem> Sessions { get; } = [];

  [ObservableProperty]
  public partial SessionItem? SelectedSession { get; set; }

  public void Dispose()
  {
    _channels.Changed -= OnChannelsChanged;
    FrameBus.Instance.FrameArrived -= OnFrameArrived;
    StopLoop();
  }

  partial void OnSelectedChannelChanged(ChannelProfile? value) => RefreshState();

  private void OnChannelsChanged()
  {
    RebuildChannels();
    if (SelectedChannel is null || !Channels.Contains(SelectedChannel))
    {
      SelectedChannel = Channels.FirstOrDefault();
    }
  }

  private void RebuildChannels()
  {
    Channels.Clear();
    foreach (var profile in _channels.Profiles.Where(p => !p.IsServerEndpoint))
    {
      Channels.Add(profile);
    }
  }

  private void RefreshState()
  {
    if (SelectedChannel is null)
    {
      IsOpen = false;
      StatusText = "未选择通道";
      Sessions.Clear();
      return;
    }

    var runtime = _channels.GetRuntime(SelectedChannel);
    IsOpen = runtime.IsOpen;
    StatusText = runtime.IsOpen ? "已打开" : runtime.LastError is { Length: > 0 } e ? $"未打开：{e}" : "未打开";
    Sessions.Clear();
    foreach (var session in runtime.Sessions)
    {
      Sessions.Add(new SessionItem(session));
    }

    SelectedSession = Sessions.LastOrDefault();
  }

  #region 打开/关闭

  [RelayCommand]
  private async Task OpenAsync()
  {
    if (SelectedChannel is null)
    {
      return;
    }

    await _channels.OpenAsync(SelectedChannel);
    RefreshState();
  }

  [RelayCommand]
  private async Task CloseAsync()
  {
    if (SelectedChannel is null)
    {
      return;
    }

    await _channels.CloseAsync(SelectedChannel);
    RefreshState();
  }

  [RelayCommand]
  private void RefreshChannels() => RefreshState();

  #endregion

  #region 帧总线

  /// <summary>帧日志。</summary>
  public ObservableCollection<FrameLog> Logs { get; } = [];

  /// <summary>发送字节数。</summary>
  [ObservableProperty]
  public partial long TxBytes { get; set; }

  /// <summary>接收字节数。</summary>
  [ObservableProperty]
  public partial long RxBytes { get; set; }

  private void OnFrameArrived(FrameRecord record)
  {
    if (SelectedChannel is null || !string.Equals(record.Channel, SelectedChannel.Name, StringComparison.Ordinal))
    {
      return;
    }

    Dispatcher.UIThread.Post(() =>
    {
      Logs.Add(new FrameLog(record.Data, record.IsSent, record.Time));
      if (record.IsSent)
      {
        TxBytes += record.Length;
      }
      else
      {
        RxBytes += record.Length;
      }

      while (Logs.Count > _settings.LogMaxLines)
      {
        Logs.RemoveAt(0);
      }
    });
  }

  [RelayCommand]
  private void ClearLogs()
  {
    Logs.Clear();
    TxBytes = 0;
    RxBytes = 0;
  }

  #endregion

  #region 发送

  [ObservableProperty]
  public partial bool UseHex { get; set; } = true;

  [ObservableProperty]
  public partial string InputString { get; set; } = string.Empty;

  [ObservableProperty]
  public partial string OutputPreview { get; set; } = string.Empty;

  public ObservableCollection<string> SendHistory { get; } = [];

  [ObservableProperty]
  public partial string? SelectedHistory { get; set; }

  partial void OnSelectedHistoryChanged(string? value)
  {
    if (value is not null)
    {
      InputString = value;
    }
  }

  [ObservableProperty]
  public partial bool IsLoopSending { get; set; }

  [ObservableProperty]
  public partial int LoopIntervalMs { get; set; } = 1000;

  partial void OnInputStringChanged(string value) => RefreshPreview();

  partial void OnUseHexChanged(bool value) => RefreshPreview();

  private byte[] GetInputBytes()
  {
    if (!UseHex)
    {
      return Encoding.UTF8.GetBytes(InputString);
    }

    var text = InputString.Replace("0x", "", StringComparison.OrdinalIgnoreCase)
      .Replace(" ", "").Replace(",", "").Replace(":", "");
    try
    {
      return Convert.FromHexString(text);
    }
    catch (FormatException)
    {
      return [];
    }
  }

  private void RefreshPreview()
  {
    var bytes = GetInputBytes();
    OutputPreview = bytes.Length == 0 ? string.Empty : FrameLog.FormatHex(bytes);
  }

  [RelayCommand]
  private async Task SendAsync()
  {
    if (SelectedChannel is null || !IsOpen)
    {
      return;
    }

    var bytes = GetInputBytes();
    if (bytes.Length == 0)
    {
      return;
    }

    var runtime = _channels.GetRuntime(SelectedChannel);
    var session = SelectedChannel.IsServerEndpoint ? SelectedSession?.Transport : null;
    await runtime.SendRawAsync(bytes, session);
    PushHistory(InputString);
  }

  [RelayCommand]
  private async Task ToggleLoopAsync()
  {
    if (IsLoopSending)
    {
      StopLoop();
      return;
    }

    if (LoopIntervalMs is < 50 or > 60000)
    {
      StatusText = "循环间隔需在 50 ~ 60000 毫秒之间";
      return;
    }

    IsLoopSending = true;
    _loopCts = new CancellationTokenSource();
    var ct = _loopCts.Token;

    try
    {
      using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(LoopIntervalMs));
      while (!ct.IsCancellationRequested && await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
      {
        if (SelectedChannel is null)
        {
          continue;
        }

        var runtime = _channels.GetRuntime(SelectedChannel);
        if (!runtime.IsOpen)
        {
          continue;
        }

        var bytes = GetInputBytes();
        if (bytes.Length == 0)
        {
          continue;
        }

        await runtime.SendRawAsync(bytes,
          SelectedChannel.IsServerEndpoint ? SelectedSession?.Transport : null);
      }
    }
    catch (OperationCanceledException)
    {
      // 正常停止
    }
    finally
    {
      IsLoopSending = false;
    }
  }

  private void StopLoop()
  {
    _loopCts?.Cancel();
    _loopCts?.Dispose();
    _loopCts = null;
    IsLoopSending = false;
  }

  private void PushHistory(string text)
  {
    if (string.IsNullOrWhiteSpace(text))
    {
      return;
    }

    Dispatcher.UIThread.Post(() =>
    {
      SendHistory.Remove(text);
      SendHistory.Insert(0, text);
      while (SendHistory.Count > 20)
      {
        SendHistory.RemoveAt(SendHistory.Count - 1);
      }
    });
  }

  #endregion

  #region 设置

  private void LoadSettings()
  {
    var s = _settings.SerialAssistant;
    LoopIntervalMs = s.LoopIntervalMs;
    UseHex = s.UseHex;
  }

  private void SaveSettings()
  {
    _settings.SerialAssistant.LoopIntervalMs = LoopIntervalMs;
    _settings.SerialAssistant.UseHex = UseHex;
    _settings.Save();
  }

  partial void OnLoopIntervalMsChanged(int value) => SaveSettings();

  #endregion
}
