using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;

using Avalonia.Input.Platform;
using Avalonia.Threading;

using CommunityToolkit.Mvvm.Input;

using SbModbus.Tool.Configuration;
using SbModbus.Tool.Connections;
using SbModbus.Tool.Frames;
using SbModbus.Tool.Localization;

namespace SbModbus.Tool.ViewModels.Pages;

/// <summary>报文监视：实时帧与帧日志历史（按连接分文件，不打开连接也能看）。</summary>
public sealed partial class FramesPageViewModel : PageViewModelBase, IDisposable
{
  /// <summary>历史模式一次最多加载的行数（保留最新）。</summary>
  private const int HistoryMaxRows = 2000;

  /// <summary>详情多编码只解码前多少字节。</summary>
  private const int DetailEncodingBytes = 1024;

  /// <summary>单种编码的详情文本上限，避免长帧把界面撑大。</summary>
  private const int DetailEncodingChars = 2048;

  private readonly FrameView _view;

  private readonly FrameBus _bus;

  private readonly FrameChannelNames _channelNames;

  private readonly SyntheticFrameSource _source;

  private readonly IChannelManager _channels;

  private readonly FrameHistoryStore _historyStore;

  private readonly SettingsService _settings;

  private readonly byte[] _detailBuffer = new byte[4096];

  private string _stats = string.Empty;

  private string _detailHex = string.Empty;

  private string _detailAscii = string.Empty;

  private string _detailModbus = string.Empty;

  private string _detailInfo = string.Empty;

  private FrameDisplayMode _displayMode;

  private string _selectedDisplayEncoding = TextEncodingCatalog.DefaultName;

  private FramePreviewFormatter _previewFormatter = FramePreviewFormat.Hex;

  private string _exportResult = string.Empty;

  private string _selfTestResult = string.Empty;

  private string _copyStatus = string.Empty;

  private string _historyStatus = string.Empty;

  private bool _isTesting;

  private bool _isHistoryMode;

  private bool _isHistoryLoading;

  private bool _refreshingConnections;

  private int _historyLoadVersion;

  private int _historyRowCount;

  private int _historyFileCount;

  private long _historySkippedLines;

  private IFrameRow? _selectedRow;

  private ConnectionOption? _selectedConnection;

  /// <summary>创建页面。</summary>
  /// <param name="bus">报文总线。</param>
  /// <param name="channelNames">通道名映射。</param>
  /// <param name="channels">通道管理（连接下拉与默认模式判断）。</param>
  /// <param name="historyStore">历史帧存储（按连接读取帧日志）。</param>
  /// <param name="settings">配置服务。</param>
  /// <param name="source">合成帧源。</param>
  public FramesPageViewModel(
    FrameBus bus,
    FrameChannelNames channelNames,
    IChannelManager channels,
    FrameHistoryStore historyStore,
    SettingsService settings,
    SyntheticFrameSource source)
  {
    _bus = bus;
    _channelNames = channelNames;
    _channels = channels;
    _historyStore = historyStore;
    _settings = settings;
    _source = source;

    var page = settings.Settings.Pages.Frames;
    _displayMode = string.Equals(page.DisplayMode, "text", StringComparison.OrdinalIgnoreCase)
      ? FrameDisplayMode.Text
      : FrameDisplayMode.Hex;
    _selectedDisplayEncoding = TextEncodingCatalog.Resolve(page.DisplayEncoding).Name;

    _view = new FrameView(bus, settings.Settings.Frames, channelNames.Resolve);
    ApplyDisplayFormatter();
    _view.StatsChanged += OnStatsChanged;
    _view.Slots.CollectionChanged += OnSlotsChanged;
    HistoryRows.CollectionChanged += OnHistoryRowsChanged;
    FramesLang.Instance.PropertyChanged += OnLanguageChanged;
    _stats = BuildStats();

    RefreshConnections();

    // 默认实时：页面先于连接创建时不会被锁在历史模式；历史模式由用户主动切换。
    _isHistoryMode = false;
    _selectedConnection = Connections.FirstOrDefault();
    OnPropertyChanged(nameof(IsHistoryMode));
    OnPropertyChanged(nameof(IsLiveMode));
    OnPropertyChanged(nameof(SelectedConnection));

    if (_isHistoryMode)
    {
      _ = LoadHistoryAsync();
    }
  }

  /// <inheritdoc />
  public override string Title => FramesLang.Instance.Page_Title;

  /// <inheritdoc />
  public override string Subtitle => FramesLang.Instance.Page_Subtitle;

  /// <summary>实时视图槽位。</summary>
  public IReadOnlyList<FrameSlot> Slots => _view.Slots;

  /// <summary>历史帧行（来自日志文件）。</summary>
  public ObservableCollection<FrameHistoryRow> HistoryRows { get; } = [];

  /// <summary>报文显示编码选项。</summary>
  public IReadOnlyList<string> DisplayEncodingOptions { get; } =
    TextEncodingCatalog.Options.Select(option => option.Name).ToArray();

  /// <summary>是否以十六进制显示报文。</summary>
  public bool IsHexDisplay
  {
    get => _displayMode == FrameDisplayMode.Hex;
    set
    {
      if (value)
      {
        SetDisplayMode(FrameDisplayMode.Hex);
      }
    }
  }

  /// <summary>是否以字符串显示报文。</summary>
  public bool IsTextDisplay
  {
    get => _displayMode == FrameDisplayMode.Text;
    set
    {
      if (value)
      {
        SetDisplayMode(FrameDisplayMode.Text);
      }
    }
  }

  /// <summary>字符串显示使用的编码。</summary>
  public string SelectedDisplayEncoding
  {
    get => _selectedDisplayEncoding;
    set
    {
      if (string.IsNullOrEmpty(value))
      {
        return;
      }

      var name = TextEncodingCatalog.Resolve(value).Name;
      if (string.Equals(_selectedDisplayEncoding, name, StringComparison.Ordinal))
      {
        return;
      }

      _selectedDisplayEncoding = name;
      _settings.Settings.Pages.Frames.DisplayEncoding = name;
      _settings.MarkDirty("frames");
      OnPropertyChanged();
      ApplyDisplayFormatter();
    }
  }

  /// <summary>选中帧在各编码下的解码结果。</summary>
  public ObservableCollection<FrameEncodingResult> EncodingDetails { get; } = [];

  /// <summary>连接下拉项（首项为“全部连接”）。</summary>
  public ObservableCollection<ConnectionOption> Connections { get; } = [];

  /// <summary>是否历史模式。</summary>
  public bool IsHistoryMode
  {
    get => _isHistoryMode;
    set
    {
      if (_isHistoryMode == value)
      {
        return;
      }

      _isHistoryMode = value;
      OnPropertyChanged();
      OnPropertyChanged(nameof(IsLiveMode));
      OnPropertyChanged(nameof(IsLiveControlsVisible));
      OnPropertyChanged(nameof(IsHistoryControlsVisible));
      OnPropertyChanged(nameof(HasSelection));

      if (value)
      {
        RefreshConnections();
        _ = LoadHistoryAsync();
      }
    }
  }

  /// <summary>是否实时模式。</summary>
  public bool IsLiveMode
  {
    get => !_isHistoryMode;
    set
    {
      if (value)
      {
        IsHistoryMode = false;
      }
    }
  }

  /// <summary>是否显示实时工具栏按钮。</summary>
  public bool IsLiveControlsVisible => !_isHistoryMode;

  /// <summary>是否显示历史工具栏（连接、刷新、清空）。</summary>
  public bool IsHistoryControlsVisible => _isHistoryMode;

  /// <summary>是否已有实时帧。</summary>
  public bool HasFrames => _view.Slots.Count > 0;

  /// <summary>是否还没有实时帧（实时空态）。</summary>
  public bool HasNoFrames => !HasFrames;

  /// <summary>是否已加载历史行。</summary>
  public bool HasHistoryRows => HistoryRows.Count > 0;

  /// <summary>是否没有历史行（历史空态）。</summary>
  public bool HasNoHistoryRows => !HasHistoryRows;

  /// <summary>选中的连接；“全部连接”的 Id 为 <see langword="null" />。</summary>
  public ConnectionOption? SelectedConnection
  {
    get => _selectedConnection;
    set
    {
      if (ReferenceEquals(_selectedConnection, value))
      {
        return;
      }

      _selectedConnection = value;
      OnPropertyChanged();

      if (!_refreshingConnections && _isHistoryMode)
      {
        _ = LoadHistoryAsync();
      }
    }
  }

  /// <summary>实时统计文本。</summary>
  public string Stats
  {
    get => _stats;
    private set
    {
      _stats = value;
      OnPropertyChanged();
    }
  }

  /// <summary>历史读取状态（加载中、条数与文件数、坏行数、错误）。</summary>
  public string HistoryStatus
  {
    get => _historyStatus;
    private set
    {
      _historyStatus = value;
      OnPropertyChanged();
    }
  }

  /// <summary>是否正在读取历史。</summary>
  public bool IsHistoryLoading
  {
    get => _isHistoryLoading;
    private set
    {
      _isHistoryLoading = value;
      OnPropertyChanged();
    }
  }

  /// <summary>是否暂停实时刷新。</summary>
  public bool IsPaused
  {
    get => _view.IsPaused;
    set
    {
      _view.IsPaused = value;
      OnPropertyChanged();
      OnPropertyChanged(nameof(PauseLabel));
    }
  }

  /// <summary>暂停/继续按钮文案，随状态与语言变化。</summary>
  public string PauseLabel => IsPaused
    ? FramesLang.Instance.Toolbar_Resume
    : FramesLang.Instance.Toolbar_Pause;

  /// <summary>选中的行（实时槽位或历史行）。</summary>
  public IFrameRow? SelectedRow
  {
    get => _selectedRow;
    set
    {
      if (ReferenceEquals(_selectedRow, value))
      {
        return;
      }

      if (_selectedRow is FrameSlot previousSlot)
      {
        previousSlot.PropertyChanged -= OnSelectedSlotChanged;
      }

      _selectedRow = value;

      if (_selectedRow is FrameSlot currentSlot)
      {
        currentSlot.PropertyChanged += OnSelectedSlotChanged;
      }

      OnPropertyChanged();
      OnPropertyChanged(nameof(HasSelection));
      OnPropertyChanged(nameof(HasNoSelection));
      UpdateDetail();
    }
  }

  /// <summary>是否选中了可查看/复制的帧。</summary>
  public bool HasSelection => _selectedRow is { HasData: true };

  /// <summary>是否没有选中帧（详情空态）。</summary>
  public bool HasNoSelection => !HasSelection;

  /// <summary>详情：十六进制视图。</summary>
  public string DetailHex
  {
    get => _detailHex;
    private set
    {
      _detailHex = value;
      OnPropertyChanged();
    }
  }

  /// <summary>详情：ASCII 视图。</summary>
  public string DetailAscii
  {
    get => _detailAscii;
    private set
    {
      _detailAscii = value;
      OnPropertyChanged();
    }
  }

  /// <summary>详情：Modbus 解析（监听总线时用于识别请求、响应与封装类型）。</summary>
  public string DetailModbus
  {
    get => _detailModbus;
    private set
    {
      _detailModbus = value;
      OnPropertyChanged();
    }
  }

  /// <summary>详情：帧信息。</summary>
  public string DetailInfo
  {
    get => _detailInfo;
    private set
    {
      _detailInfo = value;
      OnPropertyChanged();
    }
  }

  /// <summary>导出结果（文件路径与行数）。</summary>
  public string ExportResult
  {
    get => _exportResult;
    private set
    {
      _exportResult = value;
      OnPropertyChanged();
    }
  }

  /// <summary>性能自检结果。</summary>
  public string SelfTestResult
  {
    get => _selfTestResult;
    private set
    {
      _selfTestResult = value;
      OnPropertyChanged();
    }
  }

  /// <summary>复制结果提示（成功、无选中或失败原因）。</summary>
  public string CopyStatus
  {
    get => _copyStatus;
    private set
    {
      _copyStatus = value;
      OnPropertyChanged();
      OnPropertyChanged(nameof(HasCopyStatus));
    }
  }

  /// <summary>是否有复制结果提示。</summary>
  public bool HasCopyStatus => !string.IsNullOrEmpty(_copyStatus);

  /// <summary>是否正在自检。</summary>
  public bool IsTesting
  {
    get => _isTesting;
    private set
    {
      _isTesting = value;
      OnPropertyChanged();
    }
  }

  /// <summary>导航进入本页：重评默认模式，避免页面先于连接创建时一直停在历史模式。</summary>
  public override void OnNavigatedTo()
  {
    RefreshConnections();

    var hasOpenChannel = _channels.Profiles.Any(profile =>
      _channels.GetState(profile.Id) == ChannelState.Open);
    if (hasOpenChannel && _isHistoryMode)
    {
      IsHistoryMode = false;
    }
  }

  /// <summary>语言切换后刷新标题与状态文本。</summary>
  public override void NotifyLocalization()
  {
    RefreshConnections();
    OnPropertyChanged(nameof(PauseLabel));
    OnPropertyChanged(nameof(Title));
    OnPropertyChanged(nameof(Subtitle));
    Stats = BuildStats();
    HistoryStatus = BuildHistoryStatus();
    UpdateDetail();
  }

  /// <inheritdoc />
  public void Dispose()
  {
    FramesLang.Instance.PropertyChanged -= OnLanguageChanged;
    _view.Slots.CollectionChanged -= OnSlotsChanged;
    _view.StatsChanged -= OnStatsChanged;
    HistoryRows.CollectionChanged -= OnHistoryRowsChanged;

    if (_selectedRow is FrameSlot slot)
    {
      slot.PropertyChanged -= OnSelectedSlotChanged;
    }

    _view.Dispose();
  }

  /// <summary>切换到实时模式。</summary>
  [RelayCommand]
  private void SetLiveMode() => IsHistoryMode = false;

  /// <summary>切换到历史模式。</summary>
  [RelayCommand]
  private void SetHistoryMode() => IsHistoryMode = true;

  /// <summary>重新读取当前连接的历史帧。</summary>
  /// <returns>读取任务。</returns>
  [RelayCommand]
  private Task RefreshHistoryAsync()
  {
    RefreshConnections();
    return LoadHistoryAsync();
  }

  /// <summary>清空历史列表（不删除日志文件）。</summary>
  [RelayCommand]
  private void ClearHistory()
  {
    Interlocked.Increment(ref _historyLoadVersion);
    SelectedRow = null;
    HistoryRows.Clear();
    _historyRowCount = 0;
    _historyFileCount = 0;
    _historySkippedLines = 0;
    HistoryStatus = FramesLang.Instance.History_EmptyTitle;
  }

  /// <summary>复制选中帧：时间、通道、方向、长度与完整 HEX。</summary>
  /// <returns>复制任务。</returns>
  [RelayCommand]
  private async Task CopySelectedAsync()
  {
    if (!TryGetSelectedPayload(out var payload))
    {
      return;
    }

    var row = _selectedRow!;
    var text = FramesLang.Instance.FormatCopy_Line(
      row.TimeText,
      row.ChannelText,
      row.DirectionText,
      row.LengthText,
      FrameExporter.FormatHex(payload));

    await ApplyCopyAsync(text).ConfigureAwait(true);
  }

  /// <summary>复制选中帧的完整 HEX。</summary>
  /// <returns>复制任务。</returns>
  [RelayCommand]
  private async Task CopyDetailHexAsync()
  {
    if (!TryGetSelectedPayload(out var payload))
    {
      return;
    }

    await ApplyCopyAsync(FrameExporter.FormatHex(payload)).ConfigureAwait(true);
  }

  /// <summary>复制一种编码的解码结果。</summary>
  /// <param name="result">解码结果。</param>
  /// <returns>复制任务。</returns>
  [RelayCommand]
  private async Task CopyEncodingAsync(FrameEncodingResult? result)
  {
    if (result is null)
    {
      return;
    }

    await ApplyCopyAsync(result.Text).ConfigureAwait(true);
  }

  /// <summary>导出实时视图到文本文件。</summary>
  [RelayCommand]
  private void Export()
  {
    try
    {
      var directory = new Zio.UPath("/Logs/Exports");
      var fileSystem = Bootstrap.SbZio.FileSystem;
      fileSystem.CreateDirectory(directory);

      var path = directory / $"frames-{DateTime.Now:yyyyMMdd-HHmmss}.txt";
      using (var stream = fileSystem.OpenFile(path, FileMode.Create, FileAccess.Write))
      using (var writer = new StreamWriter(stream, Encoding.UTF8))
      {
        var count = FrameExporter.ExportText(_view, writer, _channelNames.Resolve);
        ExportResult = $"{path} ({count})";
      }
    }
    catch (Exception ex)
    {
      ExportResult = ex.Message;
    }
  }

  /// <summary>打开导出目录。</summary>
  [RelayCommand]
  private void OpenExportFolder()
  {
    var directory = Bootstrap.SbZio.FileSystem.ConvertPathToInternal(new Zio.UPath("/Logs/Exports"));
    Directory.CreateDirectory(directory);
    Process.Start(new ProcessStartInfo("explorer.exe", directory) { UseShellExecute = true });
  }

  /// <summary>运行性能自检：按 5000 帧/s 灌入 10 秒。</summary>
  /// <returns>自检任务。</returns>
  [RelayCommand]
  private async Task RunSelfTestAsync()
  {
    if (IsTesting)
    {
      return;
    }

    IsTesting = true;
    SelfTestResult = string.Empty;

    try
    {
      const int framesPerSecond = 5000;
      const int seconds = 10;

      var beforePublished = _bus.Published;
      var beforeDropped = _view.Dropped;
      var watch = Stopwatch.StartNew();
      var sent = await _source
        .RunAsync(framesPerSecond * seconds, TimeSpan.FromSeconds(seconds), 4)
        .ConfigureAwait(true);
      watch.Stop();

      SelfTestResult =
        $"gen {sent} · published {_bus.Published - beforePublished} · dropped {_view.Dropped - beforeDropped} · " +
        $"{watch.Elapsed.TotalSeconds:F1}s · {sent / Math.Max(0.1, watch.Elapsed.TotalSeconds):F0} fps";
    }
    catch (Exception ex)
    {
      SelfTestResult = ex.Message;
    }
    finally
    {
      IsTesting = false;
    }
  }

  /// <summary>暂停或继续。</summary>
  [RelayCommand]
  private void TogglePause() => IsPaused = !IsPaused;

  /// <summary>清空实时视图（不影响采集与落盘）：先排空订阅积压再清槽位。</summary>
  [RelayCommand]
  private void Clear() => _view.Clear();

  /// <summary>重建连接下拉：全部连接 + 每条通道档案（不需要先打开连接）。</summary>
  private void RefreshConnections()
  {
    var selectedId = _selectedConnection?.Id;

    _refreshingConnections = true;
    try
    {
      Connections.Clear();
      Connections.Add(new ConnectionOption(null, FramesLang.Instance.History_All, ChannelState.Closed));

      foreach (var profile in _channels.Profiles)
      {
        Connections.Add(new ConnectionOption(profile.Id, profile.Name, _channels.GetState(profile.Id)));
      }

      var restored = Connections.FirstOrDefault(item => item.Id == selectedId) ?? Connections.FirstOrDefault();
      _selectedConnection = restored;
      OnPropertyChanged(nameof(SelectedConnection));
    }
    finally
    {
      _refreshingConnections = false;
    }
  }

  /// <summary>读取当前选择的历史帧（后台 IO，结果回 UI 线程）。</summary>
  private async Task LoadHistoryAsync()
  {
    var version = Interlocked.Increment(ref _historyLoadVersion);
    var profileId = _selectedConnection?.Id;

    IsHistoryLoading = true;
    HistoryStatus = FramesLang.Instance.History_Loading;

    try
    {
      var result = await Task.Run(() => _historyStore.Load(profileId, HistoryMaxRows)).ConfigureAwait(true);
      if (version != Volatile.Read(ref _historyLoadVersion))
      {
        return;
      }

      HistoryRows.Clear();
      foreach (var row in result.Rows)
      {
        row.UsePreviewFormatter(_previewFormatter);
        HistoryRows.Add(row);
      }

      if (_selectedRow is FrameHistoryRow && !HistoryRows.Contains((FrameHistoryRow)_selectedRow))
      {
        SelectedRow = null;
      }

      _historyRowCount = result.Rows.Count;
      _historyFileCount = result.FileCount;
      _historySkippedLines = result.SkippedLines;
      HistoryStatus = BuildHistoryStatus();
    }
    catch (Exception ex)
    {
      if (version == Volatile.Read(ref _historyLoadVersion))
      {
        HistoryStatus = FramesLang.Instance.FormatHistory_ReadError(ex.Message);
        _historyRowCount = 0;
        _historyFileCount = 0;
        _historySkippedLines = 0;
      }
    }
    finally
    {
      if (version == Volatile.Read(ref _historyLoadVersion))
      {
        IsHistoryLoading = false;
      }
    }
  }

  private string BuildHistoryStatus()
  {
    var status = _historyFileCount == 0
      ? FramesLang.Instance.History_NoFiles
      : _historyRowCount == 0
        ? FramesLang.Instance.History_EmptyTitle
        : FramesLang.Instance.FormatHistory_Status(_historyRowCount, _historyFileCount);

    if (_historySkippedLines > 0)
    {
      status += " · " + FramesLang.Instance.FormatHistory_Skipped(_historySkippedLines);
    }

    return status;
  }

  private void OnHistoryRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
  {
    OnPropertyChanged(nameof(HasHistoryRows));
    OnPropertyChanged(nameof(HasNoHistoryRows));
  }

  /// <summary>槽位被后续帧复用时刷新详情，保证详情、列表行与复制内容一致。</summary>
  private void OnSelectedSlotChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (string.Equals(e.PropertyName, nameof(FrameSlot.Sequence), StringComparison.Ordinal))
    {
      UpdateDetail();
    }
  }

  /// <summary>把文本写入剪贴板并给出结果提示。</summary>
  private async Task ApplyCopyAsync(string text)
  {
    CopyStatus = await TrySetClipboardAsync(text).ConfigureAwait(true)
      ? FramesLang.Instance.Copy_Done
      : FramesLang.Instance.Copy_Failed;
  }

  /// <summary>写剪贴板；必须在 UI 线程调用。</summary>
  private static async Task<bool> TrySetClipboardAsync(string text)
  {
    try
    {
      var clipboard = Avalonia.Controls.TopLevel.GetTopLevel(
        Avalonia.Application.Current?.ApplicationLifetime is
          Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop
          ? desktop.MainWindow
          : null)?.Clipboard;

      if (clipboard is null)
      {
        return false;
      }

      await clipboard.SetTextAsync(text).ConfigureAwait(true);
      return true;
    }
    catch (Exception)
    {
      return false;
    }
  }

  /// <summary>读取选中帧的完整 payload；无选中时设置提示并返回 false。</summary>
  private bool TryGetSelectedPayload(out byte[] payload)
  {
    if (_selectedRow is not { HasData: true })
    {
      CopyStatus = FramesLang.Instance.Copy_NoSelection;
      payload = [];
      return false;
    }

    if (TryReadSelectedPayload(out payload))
    {
      return true;
    }

    CopyStatus = FramesLang.Instance.Copy_Overwritten;
    return false;
  }

  /// <summary>按行类型读取 payload：实时槽位走环形区，历史行直接取文件解析结果。</summary>
  private bool TryReadSelectedPayload(out byte[] payload)
  {
    switch (_selectedRow)
    {
      case FrameSlot { HasData: true } slot:
        payload = new byte[Math.Max(0, slot.PayloadLength)];
        return _view.TryCopyPayload(slot, payload);

      case FrameHistoryRow row:
        payload = row.Payload;
        return true;

      default:
        payload = [];
        return false;
    }
  }

  private void UpdateDetail()
  {
    if (_selectedRow is not { HasData: true } row || !TryReadSelectedPayload(out var payload))
    {
      DetailHex = string.Empty;
      DetailAscii = string.Empty;
      DetailModbus = string.Empty;
      DetailInfo = string.Empty;
      EncodingDetails.Clear();

      if (_selectedRow is FrameSlot)
      {
        DetailInfo = $"({FramesLang.Instance.Copy_Overwritten})";
      }

      return;
    }

    DetailInfo = FramesLang.Instance.FormatDetail_InfoFormat(
      row.TimeText,
      row.ChannelText,
      row.DirectionText,
      row.LengthText);

    var length = Math.Min(payload.Length, _detailBuffer.Length);
    DetailHex = FormatHex(payload.AsSpan(0, length));
    DetailAscii = FramePreviewFormat.Decode(Encoding.ASCII, payload.AsSpan(0, length));
    DetailModbus = DescribeModbus(payload.AsSpan(0, length));
    UpdateEncodingDetails(payload.AsSpan(0, length));
  }

  /// <summary>把选中帧按 Modbus 解析成一行摘要；不是 Modbus 帧时给出提示。</summary>
  /// <param name="payload">帧字节。</param>
  /// <returns>解析文本。</returns>
  private static string DescribeModbus(ReadOnlySpan<byte> payload)
  {
    var lang = FramesLang.Instance;
    if (ModbusFrameDecoder.TryDecode(payload) is not { } frame)
    {
      return lang.Modbus_Unknown;
    }

    var parts = new List<string>
    {
      frame.Transport == ModbusFrameTransport.Tcp ? lang.Modbus_Tcp : lang.Modbus_Rtu
    };

    if (frame.IsRequest is { } isRequest)
    {
      parts.Add(isRequest ? lang.Modbus_Request : lang.Modbus_Response);
    }

    parts.Add(frame.FunctionCode switch
    {
      0x01 => lang.Modbus_Fn01,
      0x02 => lang.Modbus_Fn02,
      0x03 => lang.Modbus_Fn03,
      0x04 => lang.Modbus_Fn04,
      0x05 => lang.Modbus_Fn05,
      0x06 => lang.Modbus_Fn06,
      0x0F => lang.Modbus_Fn0F,
      0x10 => lang.Modbus_Fn10,
      _ => lang.FormatModbus_FnOther(frame.FunctionCode)
    });

    if (frame.ExceptionCode is { } exceptionCode)
    {
      parts.Add(lang.Modbus_Exception);
      parts.Add(lang.FormatModbus_ExceptionDetail(exceptionCode));
    }

    if (frame.Address is { } address && frame.Quantity is { } quantity)
    {
      parts.Add(lang.FormatModbus_AddressDetail(address, quantity));
    }
    else if (frame.Address is { } writeAddress && frame.Value is { } value)
    {
      parts.Add(lang.FormatModbus_ValueDetail(writeAddress, value));
    }
    else if (frame.ByteCount is { } byteCount)
    {
      parts.Add(lang.FormatModbus_BytesDetail(byteCount));
    }

    if (frame.TransactionId is { } transaction)
    {
      parts.Add(lang.FormatModbus_TransactionDetail(transaction, frame.UnitId));
    }
    else
    {
      parts.Add($"{lang.Modbus_Unit} {frame.UnitId}");
    }

    if (frame.CrcValid is { } crcValid)
    {
      parts.Add(crcValid ? lang.Modbus_CrcOk : lang.Modbus_CrcBad);
    }

    return string.Join(" · ", parts);
  }

  /// <summary>逐项解码选中帧；只取前 1 KB，避免长帧拖慢界面。</summary>
  private void UpdateEncodingDetails(ReadOnlySpan<byte> payload)
  {
    EncodingDetails.Clear();

    var sample = payload.Length > DetailEncodingBytes ? payload[..DetailEncodingBytes] : payload;
    foreach (var option in TextEncodingCatalog.Options)
    {
      var text = FramePreviewFormat.Decode(option.Encoding, sample);
      if (text.Length > DetailEncodingChars)
      {
        text = text[..DetailEncodingChars] + "…";
      }

      EncodingDetails.Add(new FrameEncodingResult(option.Name, text));
    }
  }

  private void SetDisplayMode(FrameDisplayMode mode)
  {
    if (_displayMode == mode)
    {
      return;
    }

    _displayMode = mode;
    _settings.Settings.Pages.Frames.DisplayMode = mode == FrameDisplayMode.Text ? "text" : "hex";
    _settings.MarkDirty("frames");
    OnPropertyChanged(nameof(IsHexDisplay));
    OnPropertyChanged(nameof(IsTextDisplay));
    ApplyDisplayFormatter();
  }

  /// <summary>生成当前显示格式的预览器；已有实时帧与历史行立即按新格式重绘。</summary>
  private void ApplyDisplayFormatter()
  {
    FramePreviewFormatter formatter = _displayMode == FrameDisplayMode.Text
      ? FramePreviewFormat.Text(TextEncodingCatalog.Resolve(_selectedDisplayEncoding).Encoding)
      : FramePreviewFormat.Hex;

    _previewFormatter = formatter;
    _view.PreviewFormatter = formatter;

    foreach (var row in HistoryRows)
    {
      row.UsePreviewFormatter(formatter);
    }
  }

  private static string FormatHex(ReadOnlySpan<byte> data)
  {
    if (data.IsEmpty)
    {
      return string.Empty;
    }

    var builder = new StringBuilder(data.Length * 3);
    for (var row = 0; row < data.Length; row += 16)
    {
      if (row > 0)
      {
        builder.AppendLine();
      }

      builder.Append(row.ToString("X4")).Append("  ");
      for (var i = row; i < Math.Min(row + 16, data.Length); i++)
      {
        builder.Append(data[i].ToString("X2")).Append(' ');
      }
    }

    return builder.ToString();
  }

  private void OnSlotsChanged(object? sender, NotifyCollectionChangedEventArgs e)
  {
    OnPropertyChanged(nameof(HasFrames));
    OnPropertyChanged(nameof(HasNoFrames));
  }

  private void OnStatsChanged(object? sender, EventArgs e)
  {
    if (Dispatcher.UIThread.CheckAccess())
    {
      Stats = BuildStats();
    }
    else
    {
      Dispatcher.UIThread.Post(() => Stats = BuildStats());
    }
  }

  private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
  {
    // 任一文案键都会逐个通知，这里只用首个页面标题键作为“语言已切换”的信号，避免重复刷新。
    if (!string.Equals(e.PropertyName, nameof(FramesLang.Page_Title), StringComparison.Ordinal))
    {
      return;
    }

    NotifyLocalization();
  }

  private string BuildStats() => _view.Dropped == 0
    ? $"{Lang.Instance.Status_Frames} {_bus.Published}"
    : $"{Lang.Instance.Status_Frames} {_bus.Published} · {Lang.Instance.Status_Dropped} {_view.Dropped}";
}

/// <summary>报文页连接下拉项。</summary>
/// <param name="id">通道档案标识；“全部连接”为 <see langword="null" />。</param>
/// <param name="name">显示名。</param>
/// <param name="state">当前通道状态（仅显示用）。</param>
public sealed class ConnectionOption(Guid? id, string name, ChannelState state)
{
  /// <summary>通道档案标识；<see langword="null" /> 表示全部连接。</summary>
  public Guid? Id { get; } = id;

  /// <summary>显示名。</summary>
  public string Name { get; } = name;

  /// <summary>当前状态。</summary>
  public ChannelState State { get; } = state;

  /// <summary>状态字形。</summary>
  public string StateText => State switch
  {
    ChannelState.Open => "●",
    ChannelState.Opening => "◐",
    ChannelState.Faulted => "▲",
    _ => "○"
  };
}
