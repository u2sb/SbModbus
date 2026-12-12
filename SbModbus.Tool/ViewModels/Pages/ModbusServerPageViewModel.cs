using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO.Ports;
using System.Net;

using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Sb.Extensions.System.Buffers;
using SbModbus.Protocol.Modbus;
using SbModbus.Protocol.Modbus.ModbusServer;
using SbModbus.SerialPortStream;
using SbModbus.TcpStream;
using SbModbus.Tool.Configuration;
using SbModbus.Tool.Frames;
using SbModbus.Tool.Localization;
using SbModbus.Transports;

namespace SbModbus.Tool.ViewModels.Pages;

/// <summary>服务端协议。</summary>
public enum ModbusServerProtocol
{
  /// <summary>RTU。</summary>
  Rtu,

  /// <summary>TCP。</summary>
  Tcp
}

/// <summary>服务端传输方式。</summary>
public enum ModbusServerLinkType
{
  /// <summary>串口。</summary>
  SerialPort,

  /// <summary>TCP 监听。</summary>
  TcpListener,

  /// <summary>TCP 连接（主动连入）。</summary>
  TcpConnector,

  /// <summary>UDP 监听。</summary>
  UdpListener
}

/// <summary>数据区绑定行：区域、地址与预置值。</summary>
public sealed partial class ModbusBindingRow : ObservableObject
{
  /// <summary>数据区。</summary>
  [ObservableProperty]
  public partial string Area { get; set; } = "HoldingRegister";

  /// <summary>起始地址。</summary>
  [ObservableProperty]
  public partial int Address { get; set; }

  /// <summary>预置值（线圈为 on/off，寄存器为十进制或 0x 十六进制）。</summary>
  [ObservableProperty]
  public partial string Preset { get; set; } = "0";

  /// <summary>当前值显示。</summary>
  [ObservableProperty]
  public partial string Current { get; set; } = string.Empty;
}

/// <summary>Modbus 服务端页：从站模拟、数据区绑定与收发记录。</summary>
public sealed partial class ModbusServerPageViewModel : PageViewModelBase, IDisposable
{
  /// <summary>收发记录上限。</summary>
  private const int LogLimit = 200;

  private readonly SettingsService _settings;

  private readonly FrameBus _frames;

  private readonly FrameChannelNames _channelNames;

  private IModbusServer? _server;

  private IModbusTransportServer? _transportServer;

  private readonly List<ITransport> _sessions = [];

  private ushort? _frameKey;

  private bool _isRunning;

  private int _sessionCount;

  private string _status = string.Empty;

  private string _stationIds = "1";

  private ModbusServerProtocol _protocol = ModbusServerProtocol.Tcp;

  private int _linkTypeIndex = 1;

  private string _portName = string.Empty;

  private int _baudRate = 9600;

  private int _dataBits = 8;

  private int _parityIndex;

  private int _stopBitIndex;

  private int _handshakeIndex;

  private string _localIp = "0.0.0.0";

  private int _localPort = 502;

  private string _targetIp = "127.0.0.1";

  private int _targetPort = 502;

  private int _newAreaIndex = 2;

  private int _newAddress;

  private string _newPreset = "0";

  /// <summary>创建页面。</summary>
  /// <param name="settings">配置服务。</param>
  /// <param name="frames">报文总线。</param>
  /// <param name="channelNames">通道名映射。</param>
  public ModbusServerPageViewModel(SettingsService settings, FrameBus frames, FrameChannelNames channelNames)
  {
    _settings = settings;
    _frames = frames;
    _channelNames = channelNames;
    RefreshSerialPorts();
    ModbusServerLang.Instance.PropertyChanged += OnLanguageChanged;
    Status = ModbusServerLang.Instance.Status_Stopped;
  }

  /// <inheritdoc />
  public override string Title => ModbusServerLang.Instance.Page_Title;

  /// <inheritdoc />
  public override string Subtitle => ModbusServerLang.Instance.Page_Subtitle;

  /// <summary>数据区绑定。</summary>
  public ObservableCollection<ModbusBindingRow> Bindings { get; } = [];

  /// <summary>收发记录。</summary>
  public ObservableCollection<string> Logs { get; } = [];

  /// <summary>可选串口。</summary>
  public ObservableCollection<string> SerialPortNames { get; } = [];

  /// <summary>数据位候选。</summary>
  public int[] DataBitOptions { get; } = [5, 6, 7, 8];

  /// <summary>校验位名（与数据区无关，沿用串口参数）。</summary>
  public string[] ParityNames =>
  [
    Lang.Instance.Connections_ParityNone,
    Lang.Instance.Connections_ParityOdd,
    Lang.Instance.Connections_ParityEven,
    Lang.Instance.Connections_ParityMark,
    Lang.Instance.Connections_ParitySpace
  ];

  /// <summary>停止位名。</summary>
  public string[] StopBitNames =>
    [Lang.Instance.Connections_StopOne, Lang.Instance.Connections_StopOnePointFive, Lang.Instance.Connections_StopTwo];

  /// <summary>流控名。</summary>
  public string[] HandshakeNames =>
  [
    Lang.Instance.Connections_HandshakeNone,
    Lang.Instance.Connections_HandshakeXOnXOff,
    Lang.Instance.Connections_HandshakeRts,
    Lang.Instance.Connections_HandshakeRtsXOnXOff
  ];

  /// <summary>传输方式名。</summary>
  public string[] LinkTypeNames =>
  [
    ModbusServerLang.Instance.Transport_Serial,
    ModbusServerLang.Instance.Transport_TcpListener,
    ModbusServerLang.Instance.Transport_TcpConnector,
    ModbusServerLang.Instance.Transport_UdpListener
  ];

  /// <summary>数据区名。</summary>
  public string[] AreaNames =>
  [
    ModbusServerLang.Instance.Binding_AreaCoil,
    ModbusServerLang.Instance.Binding_AreaDiscreteInput,
    ModbusServerLang.Instance.Binding_AreaHoldingRegister,
    ModbusServerLang.Instance.Binding_AreaInputRegister
  ];

  /// <summary>数据区键（与显示名一一对应）。</summary>
  private static readonly string[] AreaKeys = ["Coil", "DiscreteInput", "HoldingRegister", "InputRegister"];

  /// <summary>是否 RTU 协议。</summary>
  public bool IsRtu
  {
    get => _protocol == ModbusServerProtocol.Rtu;
    set
    {
      if (!value)
      {
        return;
      }

      _protocol = ModbusServerProtocol.Rtu;
      OnPropertyChanged();
      OnPropertyChanged(nameof(IsTcp));
    }
  }

  /// <summary>是否 TCP 协议。</summary>
  public bool IsTcp
  {
    get => _protocol == ModbusServerProtocol.Tcp;
    set
    {
      if (!value)
      {
        return;
      }

      _protocol = ModbusServerProtocol.Tcp;
      OnPropertyChanged();
      OnPropertyChanged(nameof(IsRtu));
    }
  }

  /// <summary>传输方式下标。</summary>
  public int LinkTypeIndex
  {
    get => _linkTypeIndex;
    set
    {
      _linkTypeIndex = value;
      OnPropertyChanged();
      RaiseLinkVisibility();
    }
  }

  /// <summary>是否串口传输。</summary>
  public bool IsSerialLink => _linkTypeIndex == 0;

  /// <summary>是否网络监听传输。</summary>
  public bool IsListenerLink => _linkTypeIndex is 1 or 3;

  /// <summary>是否主动连接传输。</summary>
  public bool IsConnectorLink => _linkTypeIndex == 2;

  /// <summary>站号（逗号分隔）。</summary>
  public string StationIds
  {
    get => _stationIds;
    set
    {
      _stationIds = value;
      OnPropertyChanged();
    }
  }

  /// <summary>串口名。</summary>
  public string PortName
  {
    get => _portName;
    set
    {
      _portName = value;
      OnPropertyChanged();
    }
  }

  /// <summary>波特率。</summary>
  public int BaudRate
  {
    get => _baudRate;
    set
    {
      _baudRate = value;
      OnPropertyChanged();
    }
  }

  /// <summary>数据位。</summary>
  public int DataBits
  {
    get => _dataBits;
    set
    {
      _dataBits = value;
      OnPropertyChanged();
    }
  }

  /// <summary>校验位下标。</summary>
  public int ParityIndex
  {
    get => _parityIndex;
    set
    {
      _parityIndex = value;
      OnPropertyChanged();
    }
  }

  /// <summary>停止位下标。</summary>
  public int StopBitIndex
  {
    get => _stopBitIndex;
    set
    {
      _stopBitIndex = value;
      OnPropertyChanged();
    }
  }

  /// <summary>流控下标。</summary>
  public int HandshakeIndex
  {
    get => _handshakeIndex;
    set
    {
      _handshakeIndex = value;
      OnPropertyChanged();
    }
  }

  /// <summary>本地地址。</summary>
  public string LocalIp
  {
    get => _localIp;
    set
    {
      _localIp = value;
      OnPropertyChanged();
    }
  }

  /// <summary>本地端口。</summary>
  public int LocalPort
  {
    get => _localPort;
    set
    {
      _localPort = value;
      OnPropertyChanged();
    }
  }

  /// <summary>目标地址。</summary>
  public string TargetIp
  {
    get => _targetIp;
    set
    {
      _targetIp = value;
      OnPropertyChanged();
    }
  }

  /// <summary>目标端口。</summary>
  public int TargetPort
  {
    get => _targetPort;
    set
    {
      _targetPort = value;
      OnPropertyChanged();
    }
  }

  /// <summary>新绑定的数据区。</summary>
  public int NewAreaIndex
  {
    get => _newAreaIndex;
    set
    {
      _newAreaIndex = value;
      OnPropertyChanged();
    }
  }

  /// <summary>新绑定的地址。</summary>
  public int NewAddress
  {
    get => _newAddress;
    set
    {
      _newAddress = value;
      OnPropertyChanged();
    }
  }

  /// <summary>新绑定的预置值。</summary>
  public string NewPreset
  {
    get => _newPreset;
    set
    {
      _newPreset = value;
      OnPropertyChanged();
    }
  }

  /// <summary>是否正在运行。</summary>
  public bool IsRunning
  {
    get => _isRunning;
    private set
    {
      _isRunning = value;
      OnPropertyChanged();
    }
  }

  /// <summary>会话数。</summary>
  public int SessionCount
  {
    get => _sessionCount;
    private set
    {
      _sessionCount = value;
      OnPropertyChanged();
    }
  }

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

  /// <summary>启动服务端。</summary>
  /// <returns>启动任务。</returns>
  [RelayCommand]
  private async Task StartAsync()
  {
    if (IsRunning)
    {
      return;
    }

    Stop();

    try
    {
      _server = _protocol == ModbusServerProtocol.Rtu ? new ModbusRtuServer() : new ModbusTcpServer();
      foreach (var id in ParseStationIds())
      {
        _server.UnitIdentifier.Add(id);
      }

      ApplyBindings(_server);

      _transportServer = _linkTypeIndex switch
      {
        0 => CreateSerialServer(),
        1 => CreateTcpListener(),
        2 => CreateTcpConnector(),
        _ => CreateUdpListener()
      };

      _transportServer.OnSessionConnected += OnSessionConnected;
      _transportServer.OnSessionDisconnected += OnSessionDisconnected;

      await _transportServer.StartAsync().ConfigureAwait(true);
      await _server.StartAsync(_transportServer).ConfigureAwait(true);

      IsRunning = true;
      Status = ModbusServerLang.Instance.Status_Running;
      AddLog(Status);
    }
    catch (Exception ex)
    {
      Stop();
      Status = ModbusServerLang.Instance.FormatStatus_StartFailed(ex.Message);
      AddLog(Status);
    }
  }

  /// <summary>停止服务端。</summary>
  [RelayCommand]
  private void Stop()
  {
    if (_server is not null)
    {
      _ = _server.StopAsync();
      _server.Dispose();
      _server = null;
    }

    if (_transportServer is not null)
    {
      _transportServer.OnSessionConnected -= OnSessionConnected;
      _transportServer.OnSessionDisconnected -= OnSessionDisconnected;

      foreach (var session in _sessions)
      {
        session.OnDataReceived -= OnSessionDataReceived;
        session.OnDataSent -= OnSessionDataSent;
        session.Dispose();
      }

      _sessions.Clear();
      SessionCount = 0;
      _ = _transportServer.StopAsync();
      _transportServer.Dispose();
      _transportServer = null;
    }

    IsRunning = false;
    Status = ModbusServerLang.Instance.Status_Stopped;
  }

  /// <summary>添加绑定。</summary>
  [RelayCommand]
  private void AddBinding()
  {
    Bindings.Add(new ModbusBindingRow
    {
      Area = AreaKeys[Math.Clamp(_newAreaIndex, 0, AreaKeys.Length - 1)],
      Address = _newAddress,
      Preset = _newPreset
    });
  }

  /// <summary>应用绑定到运行中的数据区。</summary>
  [RelayCommand]
  private void ApplyBinding(ModbusBindingRow? row)
  {
    if (row is null || _server is null)
    {
      return;
    }

    try
    {
      WriteBinding(_server, row);
      row.Current = row.Preset;
    }
    catch (Exception ex)
    {
      AddLog(ModbusServerLang.Instance.FormatBinding_ApplyFailed(ex.Message));
    }
  }

  /// <summary>删除绑定。</summary>
  [RelayCommand]
  private void RemoveBinding(ModbusBindingRow? row)
  {
    if (row is not null)
    {
      Bindings.Remove(row);
    }
  }

  /// <summary>清空收发记录。</summary>
  [RelayCommand]
  private void ClearLogs() => Logs.Clear();

  /// <summary>刷新串口列表。</summary>
  [RelayCommand]
  private void RefreshSerialPorts()
  {
    var current = _portName;
    SerialPortNames.Clear();
    try
    {
      foreach (var name in SerialPort.GetPortNames().OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
      {
        SerialPortNames.Add(name);
      }
    }
    catch (Exception ex) when (ex is PlatformNotSupportedException or IOException)
    {
      // 平台不支持串口枚举时保持空列表。
    }

    if (!string.IsNullOrEmpty(current) && !SerialPortNames.Contains(current))
    {
      SerialPortNames.Add(current);
    }

    if (string.IsNullOrEmpty(_portName))
    {
      _portName = SerialPortNames.FirstOrDefault() ?? string.Empty;
      OnPropertyChanged(nameof(PortName));
    }
  }

  /// <summary>语言切换后刷新文案。</summary>
  public override void NotifyLocalization()
  {
    OnPropertyChanged(nameof(Title));
    OnPropertyChanged(nameof(Subtitle));
    OnPropertyChanged(nameof(LinkTypeNames));
    OnPropertyChanged(nameof(AreaNames));
    OnPropertyChanged(nameof(ParityNames));
    OnPropertyChanged(nameof(StopBitNames));
    OnPropertyChanged(nameof(HandshakeNames));
    Status = IsRunning ? ModbusServerLang.Instance.Status_Running : ModbusServerLang.Instance.Status_Stopped;
  }

  /// <inheritdoc />
  public void Dispose()
  {
    ModbusServerLang.Instance.PropertyChanged -= OnLanguageChanged;
    Stop();
  }

  private void ApplyBindings(IModbusServer server)
  {
    foreach (var binding in Bindings)
    {
      try
      {
        WriteBinding(server, binding);
        binding.Current = binding.Preset;
      }
      catch (Exception ex)
      {
        AddLog(ModbusServerLang.Instance.FormatBinding_ApplyFailed(ex.Message));
      }
    }
  }

  private static void WriteBinding(IModbusServer server, ModbusBindingRow binding)
  {
    var address = Math.Max(0, binding.Address);
    switch (binding.Area)
    {
      case "Coil":
        using (var coils = server.Coils.Lock())
        {
          coils.Data.Set(address, ParseBool(binding.Preset));
        }

        break;
      case "DiscreteInput":
        using (var inputs = server.DiscreteInputs.Lock())
        {
          inputs.Data.Set(address, ParseBool(binding.Preset));
        }

        break;
      case "InputRegister":
        using (var inputs = server.InputRegisters.Lock())
        {
          WriteRegister(inputs.Data, address, binding.Preset);
        }

        break;
      default:
        using (var registers = server.HoldingRegisters.Lock())
        {
          WriteRegister(registers.Data, address, binding.Preset);
        }

        break;
    }
  }

  private static void WriteRegister(Span<byte> data, int address, string preset)
  {
    if (!TryParseUInt16(preset, out var value))
    {
      throw new ArgumentException("预置值无效。");
    }

    var slice = data.Slice(address * 2, 2);
    slice[0] = (byte)(value >> 8);
    slice[1] = (byte)value;
  }

  private static bool ParseBool(string text) => text.Trim() is "1" or "true" or "on";

  private static bool TryParseUInt16(string text, out ushort value)
  {
    text = text.Trim();
    var hex = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
    if (hex)
    {
      text = text[2..];
    }

    return ushort.TryParse(text, hex ? System.Globalization.NumberStyles.HexNumber
      : System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out value);
  }

  private IModbusTransportServer CreateSerialServer() => new SerialPortTransportServer
  {
    PortName = _portName,
    BaudRate = _baudRate,
    DataBits = _dataBits,
    Parity = (Parity)Math.Clamp(_parityIndex, 0, 4),
    StopBits = _stopBitIndex switch
    {
      1 => StopBits.OnePointFive,
      2 => StopBits.Two,
      _ => StopBits.One
    },
    Transport = { Handshake = (Handshake)Math.Clamp(_handshakeIndex, 0, 3) }
  };

  private IModbusTransportServer CreateTcpListener()
  {
    if (!IPAddress.TryParse(_localIp, out var address))
    {
      throw new InvalidOperationException(ModbusServerLang.Instance.Status_InvalidLocalAddress);
    }

    return new TcpTransportServer(address, (ushort)Math.Clamp(_localPort, 0, ushort.MaxValue));
  }

  private IModbusTransportServer CreateUdpListener()
  {
    if (!IPAddress.TryParse(_localIp, out var address))
    {
      throw new InvalidOperationException(ModbusServerLang.Instance.Status_InvalidLocalAddress);
    }

    return new UdpTransportServer(address, (ushort)Math.Clamp(_localPort, 0, ushort.MaxValue));
  }

  private IModbusTransportServer CreateTcpConnector()
  {
    if (!IPAddress.TryParse(_targetIp, out var address))
    {
      throw new InvalidOperationException(ModbusServerLang.Instance.Status_InvalidTargetAddress);
    }

    return new TcpClientTransportServer
    {
      Transport =
      {
        RemoteAddress = address,
        RemotePort = (ushort)Math.Clamp(_targetPort, 0, ushort.MaxValue)
      }
    };
  }

  private IEnumerable<byte> ParseStationIds()
  {
    foreach (var part in _stationIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
      if (byte.TryParse(part, out var id))
      {
        yield return id;
      }
    }
  }

  private void OnSessionConnected(ITransport transport)
  {
    transport.OnDataReceived += OnSessionDataReceived;
    transport.OnDataSent += OnSessionDataSent;
    _sessions.Add(transport);
    Dispatcher.UIThread.Post(() => SessionCount = _sessions.Count);
    AddLog(ModbusServerLang.Instance.FormatStatus_SessionConnected(transport.GetTransportInfo()));
  }

  private void OnSessionDisconnected(ITransport transport)
  {
    transport.OnDataReceived -= OnSessionDataReceived;
    transport.OnDataSent -= OnSessionDataSent;
    _sessions.Remove(transport);
    Dispatcher.UIThread.Post(() => SessionCount = _sessions.Count);
    AddLog(ModbusServerLang.Instance.FormatStatus_SessionDisconnected(transport.GetTransportInfo()));
  }

  private void OnSessionDataReceived(ITransport sender, DataReceivedEventArgs e)
  {
    var data = Flatten(e.Data);
    if (data.Length == 0)
    {
      return;
    }

    Publish(data, FrameDirection.Rx);
    AddLog($"{DateTime.Now:HH:mm:ss.fff}  RX  {FrameExporter.FormatHex(data)}");
  }

  private void OnSessionDataSent(ITransport sender, ReadOnlyMemory<byte> data)
  {
    if (data.IsEmpty)
    {
      return;
    }

    var bytes = data.ToArray();
    Publish(bytes, FrameDirection.Tx);
    AddLog($"{DateTime.Now:HH:mm:ss.fff}  TX  {FrameExporter.FormatHex(bytes)}");
  }

  private void Publish(byte[] data, FrameDirection direction)
  {
    // 从站帧挂到独立通道键，报文监视里可按「Modbus 从站」过滤。
    _frameKey ??= 8000;
    _channelNames.Register(_frameKey.Value, ModbusServerLang.Instance.Page_Title, null);
    _frames.Publish(data, direction, _frameKey.Value);
  }

  private static byte[] Flatten(in RingBufferMemory<byte> window)
  {
    if (window.Second.IsEmpty)
    {
      return window.First.Span.ToArray();
    }

    var result = new byte[window.Length];
    window.First.Span.CopyTo(result);
    window.Second.Span.CopyTo(result.AsSpan(window.First.Length));
    return result;
  }

  private void AddLog(string message)
  {
    Dispatcher.UIThread.Post(() =>
    {
      Logs.Add(message);
      while (Logs.Count > LogLimit)
      {
        Logs.RemoveAt(0);
      }
    });
  }

  private void RaiseLinkVisibility()
  {
    OnPropertyChanged(nameof(IsSerialLink));
    OnPropertyChanged(nameof(IsListenerLink));
    OnPropertyChanged(nameof(IsConnectorLink));
  }

  private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (string.Equals(e.PropertyName, nameof(ModbusServerLang.Page_Title), StringComparison.Ordinal))
    {
      NotifyLocalization();
    }
  }
}
