using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using SbModbus.Tool.Connections;
using SbModbus.Tool.Frames;
using SbModbus.Tool.Localization;
using SbModbus.Tool.ViewModels.Pages.Program;

// 旧编程模块（根命名空间）尚未删除，名称会遮蔽 Pages.Program 下的同名类型。
using ProgramPages = SbModbus.Tool.ViewModels.Pages.Program;

namespace SbModbus.Tool.ViewModels.Pages;

/// <summary>Modbus 帧类型。</summary>
public enum ModbusFraming
{
  /// <summary>RTU（串口或网络透传）。</summary>
  Rtu,

  /// <summary>TCP。</summary>
  Tcp
}

/// <summary>寄存器行：地址与各端序解码值。</summary>
/// <param name="Address">寄存器地址。</param>
/// <param name="Value">原始无符号值。</param>
public sealed class ModbusRegisterRow(int address, ushort value)
{
  /// <summary>地址。</summary>
  public int Address { get; } = address;

  /// <summary>无符号值。</summary>
  public ushort Value { get; } = value;

  /// <summary>有符号十进制。</summary>
  public string SignedText => ((short)Value).ToString(CultureInfo.InvariantCulture);

  /// <summary>无符号十进制。</summary>
  public string UnsignedText => Value.ToString(CultureInfo.InvariantCulture);

  /// <summary>十六进制。</summary>
  public string HexText => Value.ToString("X4", CultureInfo.InvariantCulture);

  /// <summary>字节序 ABCD。</summary>
  public string AbcdText => Value.ToString("X4", CultureInfo.InvariantCulture);

  /// <summary>字节序 DCBA。</summary>
  public string DcbaText => ((ushort)((Value >> 8) | (Value << 8))).ToString("X4", CultureInfo.InvariantCulture);
}

/// <summary>一次读写事务记录。</summary>
/// <param name="Time">时间。</param>
/// <param name="Summary">摘要。</param>
/// <param name="Succeeded">是否成功。</param>
/// <param name="ElapsedMs">耗时毫秒。</param>
public sealed record ModbusTransaction(DateTime Time, string Summary, bool Succeeded, long ElapsedMs)
{
  /// <summary>单行显示文本。</summary>
  public string Display => $"{Time:HH:mm:ss.fff}  {Summary}  ({(Succeeded ? "OK" : "FAIL")}, {ElapsedMs} ms)";
}

/// <summary>Modbus 客户端页：寄存器读写、轮询、事务记录与编程。</summary>
public sealed partial class ModbusClientPageViewModel : PageViewModelBase, IDisposable
{
  /// <summary>事务记录上限。</summary>
  private const int TransactionLimit = 200;

  private readonly IChannelManager _channels;

  private CancellationTokenSource? _pollCts;

  private ChannelItem? _selectedChannel;

  private bool _isRtu = true;

  private int _stationId = 1;

  private int _readFunctionIndex;

  private int _address;

  private int _quantity = 10;

  private bool _isAddressHex;

  private int _writeFunctionIndex;

  private int _writeAddress;

  private int _writeValue;

  private int _pollIntervalMs = 1000;

  private bool _isPolling;

  private string _status = string.Empty;

  /// <summary>创建页面。</summary>
  /// <param name="channels">通道管理。</param>
  public ModbusClientPageViewModel(IChannelManager channels)
  {
    _channels = channels;
    _channels.StateChanged += OnChannelStateChanged;
    ProgramModule = new ProgramPages.ProgramModuleViewModel(() => GetSession()?.Client);
    RefreshChannels();
    ModbusLang.Instance.PropertyChanged += OnLanguageChanged;
  }

  /// <inheritdoc />
  public override string Title => ModbusLang.Instance.Page_Title;

  /// <inheritdoc />
  public override string Subtitle => ModbusLang.Instance.Page_Subtitle;

  /// <summary>编程模块。</summary>
  public ProgramPages.ProgramModuleViewModel ProgramModule { get; }

  /// <summary>可选的 Modbus 主站通道。</summary>
  public ObservableCollection<ChannelItem> Channels { get; } = [];

  /// <summary>读结果行。</summary>
  public ObservableCollection<ModbusRegisterRow> Registers { get; } = [];

  /// <summary>事务记录（最新在前）。</summary>
  public ObservableCollection<ModbusTransaction> Transactions { get; } = [];

  /// <summary>是否 RTU 帧类型。</summary>
  public bool IsRtu
  {
    get => _isRtu;
    set
    {
      if (_isRtu == value)
      {
        return;
      }

      _isRtu = value;
      OnPropertyChanged();
      OnPropertyChanged(nameof(IsTcp));
      RefreshChannels();
    }
  }

  /// <summary>是否 TCP 帧类型。</summary>
  public bool IsTcp
  {
    get => !_isRtu;
    set
    {
      if (value)
      {
        IsRtu = false;
      }
    }
  }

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
      OnPropertyChanged(nameof(StateText));
    }
  }

  /// <summary>通道状态文本。</summary>
  public string StateText => _selectedChannel?.State switch
  {
    ChannelState.Open => Lang.Instance.Connections_StateOpen,
    ChannelState.Opening => Lang.Instance.Connections_StateOpening,
    ChannelState.Faulted => Lang.Instance.Connections_StateFaulted,
    _ => Lang.Instance.Connections_StateClosed
  };

  /// <summary>站号。</summary>
  public int StationId
  {
    get => _stationId;
    set
    {
      _stationId = value;
      OnPropertyChanged();
    }
  }

  /// <summary>读功能码下标。</summary>
  public int ReadFunctionIndex
  {
    get => _readFunctionIndex;
    set
    {
      _readFunctionIndex = value;
      OnPropertyChanged();
    }
  }

  /// <summary>起始地址。</summary>
  public int Address
  {
    get => _address;
    set
    {
      _address = value;
      OnPropertyChanged();
    }
  }

  /// <summary>读取数量。</summary>
  public int Quantity
  {
    get => _quantity;
    set
    {
      _quantity = value;
      OnPropertyChanged();
    }
  }

  /// <summary>地址是否按十六进制输入。</summary>
  public bool IsAddressHex
  {
    get => _isAddressHex;
    set
    {
      _isAddressHex = value;
      OnPropertyChanged();
    }
  }

  /// <summary>写功能码下标。</summary>
  public int WriteFunctionIndex
  {
    get => _writeFunctionIndex;
    set
    {
      _writeFunctionIndex = value;
      OnPropertyChanged();
    }
  }

  /// <summary>写地址。</summary>
  public int WriteAddress
  {
    get => _writeAddress;
    set
    {
      _writeAddress = value;
      OnPropertyChanged();
    }
  }

  /// <summary>写值。</summary>
  public int WriteValue
  {
    get => _writeValue;
    set
    {
      _writeValue = value;
      OnPropertyChanged();
    }
  }

  /// <summary>轮询间隔（毫秒）。</summary>
  public int PollIntervalMs
  {
    get => _pollIntervalMs;
    set
    {
      _pollIntervalMs = value;
      OnPropertyChanged();
    }
  }

  /// <summary>是否正在轮询。</summary>
  public bool IsPolling
  {
    get => _isPolling;
    private set
    {
      _isPolling = value;
      OnPropertyChanged();
      OnPropertyChanged(nameof(PollLabel));
    }
  }

  /// <summary>轮询按钮文案。</summary>
  public string PollLabel => IsPolling ? ModbusLang.Instance.Action_StopPoll : ModbusLang.Instance.Action_StartPoll;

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

  /// <summary>读功能码名列表。</summary>
  public string[] ReadFunctionNames =>
  [
    "FC03 " + ModbusLang.Instance.Function_ReadHoldingRegisters,
    "FC04 " + ModbusLang.Instance.Function_ReadInputRegisters,
    "FC01 " + ModbusLang.Instance.Function_ReadCoils,
    "FC02 " + ModbusLang.Instance.Function_ReadDiscreteInputs
  ];

  /// <summary>写功能码名列表。</summary>
  public string[] WriteFunctionNames =>
    ["FC06", "FC16"];

  /// <summary>刷新通道列表（按当前帧类型过滤）。</summary>
  [RelayCommand]
  private void RefreshChannels()
  {
    var selectedId = _selectedChannel?.Profile.Id;
    var protocol = _isRtu ? ChannelProtocol.ModbusRtuMaster : ChannelProtocol.ModbusTcpMaster;

    Channels.Clear();
    foreach (var profile in _channels.Profiles.Where(profile => profile.Protocol == protocol))
    {
      Channels.Add(new ChannelItem(profile, _channels.GetState(profile.Id)));
    }

    _selectedChannel = Channels.FirstOrDefault(item => item.Profile.Id == selectedId) ?? Channels.FirstOrDefault();
    OnPropertyChanged(nameof(SelectedChannel));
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

    await _channels.OpenAsync(item.Profile.Id, item.Profile.Protocol).ConfigureAwait(true);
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

  /// <summary>读取一次。</summary>
  /// <returns>读取任务。</returns>
  [RelayCommand]
  private async Task ReadAsync()
  {
    var session = GetSession();
    if (session is null)
    {
      Status = ModbusLang.Instance.Error_NoChannel;
      return;
    }

    var watch = System.Diagnostics.Stopwatch.StartNew();
    try
    {
      var values = await session
        .ReadRegistersAsync(_stationId, _address, Math.Max(1, _quantity), _readFunctionIndex == 1)
        .ConfigureAwait(true);

      Registers.Clear();
      for (var i = 0; i < values.Length; i++)
      {
        Registers.Add(new ModbusRegisterRow(_address + i, values[i]));
      }

      watch.Stop();
      Status = string.Empty;
      AddTransaction(BuildReadSummary(values.Length), true, watch.ElapsedMilliseconds);
    }
    catch (Exception ex)
    {
      watch.Stop();
      Status = ex.Message;
      AddTransaction(BuildReadSummary(0), false, watch.ElapsedMilliseconds);
    }
  }

  /// <summary>写入一次。</summary>
  /// <returns>写入任务。</returns>
  [RelayCommand]
  private async Task WriteAsync()
  {
    var session = GetSession();
    if (session is null)
    {
      Status = ModbusLang.Instance.Error_NoChannel;
      return;
    }

    var watch = System.Diagnostics.Stopwatch.StartNew();
    try
    {
      await session.WriteSingleRegisterAsync(_stationId, _writeAddress, checked((ushort)_writeValue))
        .ConfigureAwait(true);
      watch.Stop();
      Status = string.Empty;
      AddTransaction($"FC06 @{_writeAddress} = {_writeValue}", true, watch.ElapsedMilliseconds);
    }
    catch (Exception ex)
    {
      watch.Stop();
      Status = ex.Message;
      AddTransaction($"FC06 @{_writeAddress} = {_writeValue}", false, watch.ElapsedMilliseconds);
    }
  }

  /// <summary>开始或停止轮询。</summary>
  [RelayCommand]
  private void TogglePolling()
  {
    if (IsPolling)
    {
      _pollCts?.Cancel();
      _pollCts?.Dispose();
      _pollCts = null;
      IsPolling = false;
      return;
    }

    if (GetSession() is null)
    {
      Status = ModbusLang.Instance.Error_NoChannel;
      return;
    }

    IsPolling = true;
    _pollCts = new CancellationTokenSource();
    _ = PollAsync(_pollCts.Token);
  }

  /// <summary>清空事务记录。</summary>
  [RelayCommand]
  private void ClearTransactions() => Transactions.Clear();

  /// <summary>语言切换后刷新文案。</summary>
  public override void NotifyLocalization()
  {
    OnPropertyChanged(nameof(Title));
    OnPropertyChanged(nameof(Subtitle));
    OnPropertyChanged(nameof(ReadFunctionNames));
    OnPropertyChanged(nameof(WriteFunctionNames));
    OnPropertyChanged(nameof(PollLabel));
    OnPropertyChanged(nameof(StateText));
    ProgramModule.NotifyLocalization();
  }

  /// <inheritdoc />
  public void Dispose()
  {
    _channels.StateChanged -= OnChannelStateChanged;
    ModbusLang.Instance.PropertyChanged -= OnLanguageChanged;
    _pollCts?.Cancel();
    _pollCts?.Dispose();
    ProgramModule.Dispose();
  }

  private IModbusMasterSession? GetSession() =>
    _selectedChannel is { } item ? _channels.GetModbusMaster(item.Profile.Id) : null;

  private async Task PollAsync(CancellationToken ct)
  {
    try
    {
      while (!ct.IsCancellationRequested)
      {
        await ReadAsync().ConfigureAwait(true);
        await Task.Delay(Math.Max(100, _pollIntervalMs), ct).ConfigureAwait(true);
      }
    }
    catch (OperationCanceledException)
    {
      // 正常停止。
    }
    finally
    {
      IsPolling = false;
    }
  }

  private void AddTransaction(string summary, bool succeeded, long elapsedMs)
  {
    Transactions.Insert(0, new ModbusTransaction(DateTime.Now, summary, succeeded, elapsedMs));
    while (Transactions.Count > TransactionLimit)
    {
      Transactions.RemoveAt(Transactions.Count - 1);
    }
  }

  private string BuildReadSummary(int count) =>
    $"{(_readFunctionIndex == 1 ? "FC04" : "FC03")} @{_address} × {count}";

  private void OnChannelStateChanged(object? sender, ChannelStateChangedEventArgs e)
  {
    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
      var item = Channels.FirstOrDefault(channel => channel.Profile.Id == e.ChannelId);
      item?.RefreshState(e.State, e.Message);
      OnPropertyChanged(nameof(StateText));
    });
  }

  private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (string.Equals(e.PropertyName, nameof(ModbusLang.Page_Title), StringComparison.Ordinal))
    {
      NotifyLocalization();
    }
  }
}
