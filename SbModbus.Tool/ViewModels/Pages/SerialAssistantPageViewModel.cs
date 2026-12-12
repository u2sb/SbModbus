using System.ComponentModel;
using System.Globalization;
using System.Text;

using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using SbModbus.Tool.Configuration;
using SbModbus.Tool.Connections;
using SbModbus.Tool.Frames;
using SbModbus.Tool.Localization;

namespace SbModbus.Tool.ViewModels.Pages;

/// <summary>串口助手页：绑定原始字节通道收发，帧记录走报文总线。</summary>
public sealed partial class SerialAssistantPageViewModel : PageViewModelBase, IDisposable
{
  /// <summary>循环间隔下限（毫秒）。</summary>
  private const int MinIntervalMs = 50;

  /// <summary>循环间隔上限（毫秒）。</summary>
  private const int MaxIntervalMs = 60000;

  /// <summary>发送历史上限。</summary>
  private const int HistoryLimit = 50;

  private readonly IChannelManager _channels;

  private readonly FrameView _view;

  private readonly SettingsService _settings;

  private CancellationTokenSource? _loopCts;

  private ChannelItem? _selectedChannel;

  private string _sendText = string.Empty;

  private bool _isHexMode = true;

  private int _lineEndingIndex;

  private int _intervalMs = 1000;

  private bool _isLooping;

  private string _status = string.Empty;

  private long _txBytes;

  private long _rxBytes;

  /// <summary>创建页面。</summary>
  /// <param name="channels">通道管理。</param>
  /// <param name="bus">报文总线。</param>
  /// <param name="channelNames">通道名映射。</param>
  /// <param name="settings">配置服务。</param>
  public SerialAssistantPageViewModel(
    IChannelManager channels,
    FrameBus bus,
    FrameChannelNames channelNames,
    SettingsService settings)
  {
    _channels = channels;
    _settings = settings;
    _channels.StateChanged += OnChannelStateChanged;

    _view = new FrameView(bus, settings.Settings.Frames, channelNames.Resolve);
    _view.StatsChanged += OnStatsChanged;
    _view.Slots.CollectionChanged += OnSlotsChanged;

    var page = settings.Settings.Pages.Serial;
    _isHexMode = !string.Equals(page.InputMode, "text", StringComparison.OrdinalIgnoreCase);
    _lineEndingIndex = page.LineEnding switch
    {
      "cr" => 1,
      "lf" => 2,
      "crlf" => 3,
      _ => 0
    };

    RefreshChannels();
    SerialLang.Instance.PropertyChanged += OnLanguageChanged;
  }

  /// <inheritdoc />
  public override string Title => SerialLang.Instance.Page_Title;

  /// <inheritdoc />
  public override string Subtitle => SerialLang.Instance.Page_Subtitle;

  /// <summary>可选的原始字节通道。</summary>
  public System.Collections.ObjectModel.ObservableCollection<ChannelItem> Channels { get; } = [];

  /// <summary>帧记录槽位。</summary>
  public IReadOnlyList<FrameSlot> Slots => _view.Slots;

  /// <summary>发送历史。</summary>
  public System.Collections.ObjectModel.ObservableCollection<string> History { get; } = [];

  /// <summary>选中的通道。</summary>
  public ChannelItem? SelectedChannel
  {
    get => _selectedChannel;
    set
    {
      if (ReferenceEquals(_selectedChannel, value))
      {
        return;
      }

      _selectedChannel = value;
      OnPropertyChanged();
      OnPropertyChanged(nameof(CanSend));
      OnPropertyChanged(nameof(StateText));
    }
  }

  /// <summary>是否可以发送。</summary>
  public bool CanSend => _selectedChannel is not null && _selectedChannel.State == ChannelState.Open;

  /// <summary>通道状态文本。</summary>
  public string StateText => _selectedChannel?.State switch
  {
    ChannelState.Open => Lang.Instance.Connections_StateOpen,
    ChannelState.Opening => Lang.Instance.Connections_StateOpening,
    ChannelState.Faulted => Lang.Instance.Connections_StateFaulted,
    _ => Lang.Instance.Connections_StateClosed
  };

  /// <summary>发送内容。</summary>
  public string SendText
  {
    get => _sendText;
    set
    {
      _sendText = value;
      OnPropertyChanged();
    }
  }

  /// <summary>是否按十六进制解析发送内容。</summary>
  public bool IsHexMode
  {
    get => _isHexMode;
    set
    {
      if (_isHexMode == value)
      {
        return;
      }

      _isHexMode = value;
      _settings.Settings.Pages.Serial.InputMode = value ? "hex" : "text";
      _settings.MarkDirty("serial");
      OnPropertyChanged();
      OnPropertyChanged(nameof(IsTextMode));
    }
  }

  /// <summary>是否按文本发送。</summary>
  public bool IsTextMode
  {
    get => !_isHexMode;
    set
    {
      if (value)
      {
        IsHexMode = false;
      }
    }
  }

  /// <summary>行尾下标：无 / CR / LF / CRLF。</summary>
  public int LineEndingIndex
  {
    get => _lineEndingIndex;
    set
    {
      if (_lineEndingIndex == value)
      {
        return;
      }

      _lineEndingIndex = value;
      _settings.Settings.Pages.Serial.LineEnding = value switch
      {
        1 => "cr",
        2 => "lf",
        3 => "crlf",
        _ => "none"
      };
      _settings.MarkDirty("serial");
      OnPropertyChanged();
    }
  }

  /// <summary>循环发送间隔（毫秒）。</summary>
  public int IntervalMs
  {
    get => _intervalMs;
    set
    {
      _intervalMs = value;
      OnPropertyChanged();
    }
  }

  /// <summary>是否在循环发送。</summary>
  public bool IsLooping
  {
    get => _isLooping;
    private set
    {
      _isLooping = value;
      OnPropertyChanged();
      OnPropertyChanged(nameof(LoopLabel));
    }
  }

  /// <summary>循环按钮文案。</summary>
  public string LoopLabel => IsLooping ? SerialLang.Instance.Loop_Stop : SerialLang.Instance.Loop_Start;

  /// <summary>状态提示。</summary>
  public string Status
  {
    get => _status;
    private set
    {
      _status = value;
      OnPropertyChanged();
    }
  }

  /// <summary>已发送字节数。</summary>
  public long TxBytes
  {
    get => _txBytes;
    private set
    {
      _txBytes = value;
      OnPropertyChanged();
    }
  }

  /// <summary>已接收字节数。</summary>
  public long RxBytes
  {
    get => _rxBytes;
    private set
    {
      _rxBytes = value;
      OnPropertyChanged();
    }
  }

  /// <summary>刷新通道列表（只保留原始字节客户端通道）。</summary>
  [RelayCommand]
  private void RefreshChannels()
  {
    var selectedId = _selectedChannel?.Profile.Id;

    Channels.Clear();
    foreach (var profile in _channels.Profiles.Where(profile =>
               profile.Protocol == ChannelProtocol.Raw && profile.Transport is not null))
    {
      Channels.Add(new ChannelItem(profile, _channels.GetState(profile.Id)));
    }

    var restored = Channels.FirstOrDefault(item => item.Profile.Id == selectedId) ?? Channels.FirstOrDefault();
    _selectedChannel = restored;
    OnPropertyChanged(nameof(SelectedChannel));
    OnPropertyChanged(nameof(CanSend));
    OnPropertyChanged(nameof(StateText));
  }

  /// <summary>打开选中通道。</summary>
  /// <returns>打开任务。</returns>
  [RelayCommand]
  private async Task OpenAsync()
  {
    if (_selectedChannel is not { } item)
    {
      return;
    }

    await _channels.OpenAsync(item.Profile.Id, ChannelProtocol.Raw).ConfigureAwait(true);
    Status = StateText;
    RefreshChannels();
  }

  /// <summary>关闭选中通道。</summary>
  /// <returns>关闭任务。</returns>
  [RelayCommand]
  private async Task CloseAsync()
  {
    if (_selectedChannel is not { } item)
    {
      return;
    }

    await _channels.CloseAsync(item.Profile.Id).ConfigureAwait(true);
    Status = StateText;
    RefreshChannels();
  }

  /// <summary>发送一次。</summary>
  /// <returns>发送任务。</returns>
  [RelayCommand]
  private async Task SendAsync()
  {
    if (_selectedChannel is not { } item)
    {
      return;
    }

    var session = _channels.GetRaw(item.Profile.Id);
    if (session is not { IsOpen: true })
    {
      Status = SerialLang.Instance.Send_NotReady;
      return;
    }

    if (!TryBuildPayload(out var payload))
    {
      return;
    }

    try
    {
      await session.SendAsync(payload).ConfigureAwait(true);
      TxBytes += payload.Length;
      RememberSend(SendText);
      Status = string.Empty;
    }
    catch (Exception ex)
    {
      Status = ex.Message;
    }
  }

  /// <summary>开始或停止循环发送。</summary>
  [RelayCommand]
  private void ToggleLoop()
  {
    if (IsLooping)
    {
      _loopCts?.Cancel();
      _loopCts?.Dispose();
      _loopCts = null;
      IsLooping = false;
      return;
    }

    if (_selectedChannel is not { } item)
    {
      return;
    }

    if (IntervalMs is < MinIntervalMs or > MaxIntervalMs)
    {
      Status = SerialLang.Instance.Loop_IntervalHint;
      return;
    }

    if (!TryBuildPayload(out var payload))
    {
      return;
    }

    var session = _channels.GetRaw(item.Profile.Id);
    if (session is not { IsOpen: true })
    {
      Status = SerialLang.Instance.Send_NotReady;
      return;
    }

    IsLooping = true;
    _loopCts = new CancellationTokenSource();
    _ = LoopAsync(session, payload, _loopCts.Token);
  }

  /// <summary>清空帧记录（不影响采集与落盘）。</summary>
  [RelayCommand]
  private void ClearRecording()
  {
    _view.Clear();
    TxBytes = 0;
    RxBytes = 0;
  }

  /// <summary>清空发送历史。</summary>
  [RelayCommand]
  private void ClearHistory() => History.Clear();

  /// <summary>语言切换后刷新文案。</summary>
  public override void NotifyLocalization()
  {
    OnPropertyChanged(nameof(Title));
    OnPropertyChanged(nameof(Subtitle));
    OnPropertyChanged(nameof(StateText));
    OnPropertyChanged(nameof(LoopLabel));
  }

  /// <inheritdoc />
  public void Dispose()
  {
    _channels.StateChanged -= OnChannelStateChanged;
    SerialLang.Instance.PropertyChanged -= OnLanguageChanged;
    _view.StatsChanged -= OnStatsChanged;
    _view.Slots.CollectionChanged -= OnSlotsChanged;
    _loopCts?.Cancel();
    _loopCts?.Dispose();
    _view.Dispose();
  }

  private async Task LoopAsync(IRawSession session, byte[] payload, CancellationToken ct)
  {
    try
    {
      while (!ct.IsCancellationRequested)
      {
        await session.SendAsync(payload, ct).ConfigureAwait(true);
        Dispatcher.UIThread.Post(() => TxBytes += payload.Length);
        await Task.Delay(Math.Max(IntervalMs, MinIntervalMs), ct).ConfigureAwait(true);
      }
    }
    catch (OperationCanceledException)
    {
      // 正常停止。
    }
    catch (Exception ex)
    {
      Dispatcher.UIThread.Post(() => Status = ex.Message);
    }
    finally
    {
      Dispatcher.UIThread.Post(() => IsLooping = false);
    }
  }

  /// <summary>按当前模式与行尾生成待发送字节。</summary>
  private bool TryBuildPayload(out byte[] payload)
  {
    payload = [];

    if (_isHexMode)
    {
      if (!TryParseHex(SendText, out payload))
      {
        Status = SerialLang.Instance.Send_InvalidHex;
        return false;
      }

      return true;
    }

    var text = SendText + LineEndingIndex switch
    {
      1 => "\r",
      2 => "\n",
      3 => "\r\n",
      _ => string.Empty
    };

    payload = Encoding.UTF8.GetBytes(text);
    return true;
  }

  /// <summary>解析十六进制文本：容忍空格、逗号、分号、冒号、连字符与 0x 前缀。</summary>
  private static bool TryParseHex(string text, out byte[] payload)
  {
    var compact = new StringBuilder(text.Length);
    var index = 0;
    while (index < text.Length)
    {
      var ch = text[index];
      if (ch == '0' && index + 1 < text.Length && (text[index + 1] is 'x' or 'X'))
      {
        index += 2;
        continue;
      }

      if (ch is ' ' or ',' or ';' or ':' or '-' or '\r' or '\n' or '\t')
      {
        index++;
        continue;
      }

      if (!Uri.IsHexDigit(ch))
      {
        payload = [];
        return false;
      }

      compact.Append(ch);
      index++;
    }

    if (compact.Length == 0)
    {
      payload = [];
      return false;
    }

    if (compact.Length % 2 != 0)
    {
      payload = [];
      return false;
    }

    payload = Convert.FromHexString(compact.ToString());
    return true;
  }

  private void RememberSend(string text)
  {
    if (string.IsNullOrWhiteSpace(text))
    {
      return;
    }

    History.Remove(text);
    History.Insert(0, text);
    while (History.Count > HistoryLimit)
    {
      History.RemoveAt(History.Count - 1);
    }
  }

  private void OnChannelStateChanged(object? sender, ChannelStateChangedEventArgs e)
  {
    Dispatcher.UIThread.Post(() =>
    {
      var item = Channels.FirstOrDefault(channel => channel.Profile.Id == e.ChannelId);
      item?.RefreshState(e.State, e.Message);
      OnPropertyChanged(nameof(CanSend));
      OnPropertyChanged(nameof(StateText));
    });
  }

  private void OnStatsChanged(object? sender, EventArgs e)
  {
    if (Dispatcher.UIThread.CheckAccess())
    {
      RefreshCounters();
    }
    else
    {
      Dispatcher.UIThread.Post(RefreshCounters);
    }
  }

  private void RefreshCounters()
  {
    long received = 0;
    foreach (var slot in _view.Slots)
    {
      if (slot.HasData && slot.Direction == FrameDirection.Rx)
      {
        received += slot.PayloadLength;
      }
    }

    RxBytes = received;
  }

  private void OnSlotsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
  {
    OnPropertyChanged(nameof(HasFrames));
  }

  /// <summary>是否有帧记录。</summary>
  public bool HasFrames => _view.Slots.Count > 0;

  private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (string.Equals(e.PropertyName, nameof(SerialLang.Page_Title), StringComparison.Ordinal))
    {
      NotifyLocalization();
    }
  }
}
