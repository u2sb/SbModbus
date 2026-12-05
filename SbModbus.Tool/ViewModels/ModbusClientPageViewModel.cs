using System.Collections.ObjectModel;
using System.Globalization;
using System.IO.Ports;
using System.Net;
using System.Text;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Sb.Extensions.System;
using SbModbus.Protocol.Modbus;
using SbModbus.Protocol.Modbus.ModbusClient;
using SbModbus.Tool.Infrastructure;
using SbModbus.Transports;
using SbModbus.Transports.NetTransports;
using SbModbus.Transports.SerialPortTransports;

namespace SbModbus.Tool.ViewModels.Pages;

/// <summary>Modbus 客户端连接类型。</summary>
public enum ModbusClientLinkType
{
  RtuSerial,
  RtuOverTcp,
  RtuOverUdp,
  Tcp
}

/// <summary>Modbus 值类型（决定读写时的字节宽度）。</summary>
public enum ModbusValueType
{
  Bit,
  Short,
  UShort,
  Int,
  UInt,
  Long,
  ULong,
  Float,
  Double
}

/// <summary>Modbus 客户端页：RTU / TCP 主站读写调试。</summary>
public partial class ModbusClientPageViewModel : ObservableObject, IDisposable
{
  private readonly AppSettings _settings;
  private readonly FrameRecorder _recorder;

  private ITransport? _transport;
  private IModbusClient? _client;
  private CancellationTokenSource? _pollCts;

  public ModbusClientPageViewModel()
  {
    _settings = App.Services.GetRequiredService<AppSettings>();
    _recorder = App.Services.GetRequiredService<FrameRecorder>();
    LoadSettings();
  }

  /// <summary>连接类型。</summary>
  [ObservableProperty]
  public partial ModbusClientLinkType LinkType { get; set; } = ModbusClientLinkType.Tcp;

  /// <summary>连接类型选项。</summary>
  public ModbusClientLinkType[] LinkTypes { get; } = [.. Enum.GetValues<ModbusClientLinkType>()];

  /// <summary>是否已连接。</summary>
  [ObservableProperty]
  public partial bool IsConnected { get; set; }

  /// <summary>是否正在轮询。</summary>
  [ObservableProperty]
  public partial bool IsPolling { get; set; }

  /// <summary>是否有连接（用于操作可用性）。</summary>
  public bool CanOperate => IsConnected && !IsPolling;

  /// <summary>状态提示文本（未连接/读取失败等）。</summary>
  [ObservableProperty]
  public partial string StatusText { get; set; } = "未连接";

  public void Dispose() => Disconnect();

  partial void OnIsConnectedChanged(bool value)
  {
    OnPropertyChanged(nameof(CanOperate));
    if (!value)
    {
      StopPolling();
    }
  }

  partial void OnIsPollingChanged(bool value) => OnPropertyChanged(nameof(CanOperate));

  #region 连接

  /// <summary>连接。</summary>
  [RelayCommand]
  private async Task ConnectAsync()
  {
    Disconnect();

    try
    {
      ITransport transport = LinkType switch
      {
        ModbusClientLinkType.RtuSerial => CreateSerialTransport(),
        ModbusClientLinkType.RtuOverTcp => CreateNetworkTransport(),
        ModbusClientLinkType.RtuOverUdp => CreateNetworkTransport(),
        _ => CreateNetworkTransport()
      };

      transport.Init();
      transport.OnStateChanged += OnTransportStateChanged;

      if (!await transport.ConnectAsync())
      {
        AddLog($"连接失败：{transport.GetTransportInfo()}");
        transport.Dispose();
        return;
      }

      _transport = transport;
      _client = LinkType == ModbusClientLinkType.Tcp
        ? new ModbusTcpClient(transport)
        : new ModbusRtuClient(transport);

      _client.OnFrameReceived += OnFrameReceived;
      _client.OnFrameSent += OnFrameSent;
      IsConnected = true;
      SetStatus("已连接");
      SaveSettings();
    }
    catch (Exception ex)
    {
      AddLog($"连接失败：{ex.Message}");
      Disconnect();
    }
  }

  /// <summary>断开。</summary>
  [RelayCommand]
  private void Disconnect()
  {
    StopPolling();

    if (_client is not null)
    {
      _client.OnFrameReceived -= OnFrameReceived;
      _client.OnFrameSent -= OnFrameSent;
      _client.Dispose();
      _client = null;
    }

    if (_transport is not null)
    {
      _transport.OnStateChanged -= OnTransportStateChanged;
      if (_transport.IsConnected)
      {
        _ = _transport.DisconnectAsync();
      }

      _transport.Dispose();
      _transport = null;
    }

    IsConnected = false;
    SetStatus("未连接");
    ResultRows.Clear();
  }

  private ITransport CreateSerialTransport() => new SerialPortTransport
  {
    PortName = PortName,
    BaudRate = BaudRate,
    DataBits = DataBits,
    Parity = ParseParity(),
    StopBits = ParseStopBits(),
    Handshake = ParseHandshake(),
    ReadTimeout = 2000,
    WriteTimeout = 2000
  };

  private ITransport CreateNetworkTransport()
  {
    if (!IPAddress.TryParse(TargetIp, out var address))
    {
      throw new InvalidOperationException($"目标地址无效：{TargetIp}");
    }

    return LinkType == ModbusClientLinkType.RtuOverUdp
      ? new UdpClientTransport { RemoteAddress = address, RemotePort = (ushort)TargetPort }
      : new TcpClientTransport { RemoteAddress = address, RemotePort = (ushort)TargetPort };
  }

  private void OnTransportStateChanged(ITransport sender, TransportState state)
  {
    Dispatcher.UIThread.Post(() =>
      IsConnected = state is TransportState.Connected or TransportState.Connecting);
  }

  private void OnFrameReceived(IModbusClient sender, ReadOnlyMemory<byte> data)
  {
    if (data.IsEmpty)
    {
      return;
    }

    var bytes = data.ToArray();
    _recorder.Write(bytes, false);
    AppendLog(bytes, false);
  }

  private void OnFrameSent(IModbusClient sender, ReadOnlyMemory<byte> data)
  {
    if (data.IsEmpty)
    {
      return;
    }

    var bytes = data.ToArray();
    _recorder.Write(bytes, true);
    AppendLog(bytes, true);
  }

  #endregion

  #region 串口参数

  [ObservableProperty]
  public partial string PortName { get; set; } = string.Empty;

  [ObservableProperty]
  public partial int BaudRate { get; set; } = 9600;

  [ObservableProperty]
  public partial int DataBits { get; set; } = 8;

  [ObservableProperty]
  public partial string ParityName { get; set; } = "None";

  [ObservableProperty]
  public partial string StopBitsName { get; set; } = "1";

  [ObservableProperty]
  public partial string HandshakeName { get; set; } = "None";

  public ObservableCollection<string> SerialPortNames { get; } = [];

  public int[] DataBitsValues { get; } = [5, 6, 7, 8];

  public string[] ParityNames { get; } = ["None", "Odd", "Even", "Mark", "Space"];

  public string[] StopBitsNames { get; } = ["None", "1", "2", "1.5"];

  public string[] HandshakeNames { get; } = ["None", "XOnXOff", "RequestToSend", "RequestToSendXOnXOff"];

  private Parity ParseParity() => ParityName switch
  {
    "Odd" => Parity.Odd,
    "Even" => Parity.Even,
    "Mark" => Parity.Mark,
    "Space" => Parity.Space,
    _ => Parity.None
  };

  private StopBits ParseStopBits() => StopBitsName switch
  {
    "None" => StopBits.None,
    "2" => StopBits.Two,
    "1.5" => StopBits.OnePointFive,
    _ => StopBits.One
  };

  private Handshake ParseHandshake() => HandshakeName switch
  {
    "XOnXOff" => Handshake.XOnXOff,
    "RequestToSend" => Handshake.RequestToSend,
    "RequestToSendXOnXOff" => Handshake.RequestToSendXOnXOff,
    _ => Handshake.None
  };

  #endregion

  #region 网络参数

  [ObservableProperty]
  public partial string TargetIp { get; set; } = "127.0.0.1";

  [ObservableProperty]
  public partial int TargetPort { get; set; } = 502;

  #endregion

  #region 请求参数

  [ObservableProperty]
  public partial byte StationId { get; set; } = 1;

  [ObservableProperty]
  public partial string ReadFunctionName { get; set; } = "ReadHoldingRegisters";

  [ObservableProperty]
  public partial string WriteFunctionName { get; set; } = "WriteMultipleRegisters";

  /// <summary>读取功能码。</summary>
  public ModbusFunctionCode ReadFunction => ParseReadFunction(ReadFunctionName);

  /// <summary>写入功能码。</summary>
  public ModbusFunctionCode WriteFunction => WriteFunctionName switch
  {
    "WriteSingleCoil" => ModbusFunctionCode.WriteSingleCoil,
    "WriteSingleRegister" => ModbusFunctionCode.WriteSingleRegister,
    _ => ModbusFunctionCode.WriteMultipleRegisters
  };

  /// <summary>读取功能码选项。</summary>
  public string[] ReadFunctionNames { get; } =
    ["ReadCoils", "ReadDiscreteInputs", "ReadHoldingRegisters", "ReadInputRegisters"];

  /// <summary>写入功能码选项。</summary>
  public string[] WriteFunctionNames { get; } =
    ["WriteSingleCoil", "WriteSingleRegister", "WriteMultipleRegisters"];

  private static ModbusFunctionCode ParseReadFunction(string name) => name switch
  {
    "ReadCoils" => ModbusFunctionCode.ReadCoils,
    "ReadDiscreteInputs" => ModbusFunctionCode.ReadDiscreteInputs,
    "ReadInputRegisters" => ModbusFunctionCode.ReadInputRegisters,
    _ => ModbusFunctionCode.ReadHoldingRegisters
  };

  [ObservableProperty]
  public partial ushort Address { get; set; }

  /// <summary>地址进制：0 = 十进制，1 = 十六进制。</summary>
  [ObservableProperty]
  public partial int AddressBase { get; set; }

  [ObservableProperty]
  public partial string AddressString { get; set; } = "0";

  partial void OnAddressStringChanged(string value)
  {
    if (ushort.TryParse(value, AddressBase == 0 ? NumberStyles.None : NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v))
    {
      Address = v;
    }
  }

  partial void OnAddressBaseChanged(int value) => AddressString = Address.ToString(value == 0 ? "D" : "X4");

  [ObservableProperty]
  public partial ushort Quantity { get; set; } = 10;

  [ObservableProperty]
  public partial ModbusValueType ValueType { get; set; } = ModbusValueType.UShort;

  /// <summary>值类型名称（与 ValueType 同步，供 ComboBox 绑定）。</summary>
  [ObservableProperty]
  public partial string ValueTypeName { get; set; } = "UShort";

  partial void OnValueTypeNameChanged(string value)
  {
    if (Enum.TryParse<ModbusValueType>(value, out var vt))
    {
      ValueType = vt;
    }
  }

  public string[] ValueTypeNames { get; } =
    ["Bit", "Short", "UShort", "Int", "UInt", "Long", "ULong", "Float", "Double"];

  /// <summary>字节序：DCBA / ABCD / BADC / CDAB。</summary>
  [ObservableProperty]
  public partial string EndianName { get; set; } = "ABCD";

  public static string[] EndianNames { get; } = ["DCBA", "ABCD", "BADC", "CDAB"];

  private BigAndSmallEndianEncodingMode Endian => EndianName switch
  {
    "DCBA" => BigAndSmallEndianEncodingMode.DCBA,
    "BADC" => BigAndSmallEndianEncodingMode.BADC,
    "CDAB" => BigAndSmallEndianEncodingMode.CDAB,
    _ => BigAndSmallEndianEncodingMode.ABCD
  };

  /// <summary>按值类型折算的读取数量（寄存器个数 / 位个数）。</summary>
  public ushort ReadQuantity => ValueType switch
  {
    ModbusValueType.Int or ModbusValueType.UInt or ModbusValueType.Float => (ushort)Math.Min(Quantity * 2, 125),
    ModbusValueType.Long or ModbusValueType.ULong or ModbusValueType.Double => (ushort)Math.Min(Quantity * 4, 125),
    _ => Quantity
  };

  /// <summary>写入值（十进制/十六进制字符串）。</summary>
  [ObservableProperty]
  public partial string ValueString { get; set; } = "0";

  /// <summary>值进制：0 = 十进制，1 = 十六进制。</summary>
  [ObservableProperty]
  public partial int ValueBase { get; set; }

  [RelayCommand]
  private void ClearLogs() => Logs.Clear();

  #endregion

  #region 读写

  /// <summary>读取。</summary>
  [RelayCommand]
  private async Task ReadAsync()
  {
    if (_client is not { IsConnected: true })
    {
      AddLog("未连接。");
      return;
    }

    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    var request = ModbusRequest.CreateReadRequest(ReadFunction, Address, ReadQuantity, StationId);
    await using var locked = await request.LockAsync(cts.Token);
    var response = await locked.SendAsync(_client, cts.Token);

    if (response.IsSucceed && response.Data.Length > 0)
    {
      ShowResult(response.Data, response.ReceivedQuantity, Address);
    }
    else
    {
      AddLog($"读取失败：{response.Message}");
    }
  }

  /// <summary>写入。</summary>
  [RelayCommand]
  private async Task WriteAsync()
  {
    if (_client is not { IsConnected: true })
    {
      AddLog("未连接。");
      return;
    }

    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    var fromBase = ValueBase == 0 ? 10 : 16;

    ModbusRequest? request = WriteFunction switch
    {
      ModbusFunctionCode.WriteSingleCoil => ModbusRequest.CreateWriteSingleCoil(
        Address, ValueString.Trim() is not ("0" or "" or "false"), StationId),
      ModbusFunctionCode.WriteSingleRegister => TryParseValue(ValueString, fromBase, out var single) &&
        single.Length == 2
          ? ModbusRequest.CreateWriteSingleRegister(Address, single, StationId)
          : null,
      ModbusFunctionCode.WriteMultipleRegisters => ModbusRequest.CreateWriteMultipleRegisters(
        Address, GetWriteBytes(fromBase), StationId),
      _ => null
    };

    if (request is null)
    {
      AddLog($"值无效：{ValueString}");
      return;
    }

    await using var locked = await request.LockAsync(cts.Token);
    var response = await locked.SendAsync(_client, cts.Token);
    if (!response.IsSucceed)
    {
      AddLog($"写入失败：{response.Message}");
    }
  }

  /// <summary>按值类型把输入解析为字节序列。</summary>
  private byte[] GetWriteBytes(int fromBase)
  {
    var text = ValueString.Trim();
    if (text.Length == 0)
    {
      return [];
    }

    try
    {
      return ValueType switch
      {
        ModbusValueType.Short => Convert.ToInt16(text, fromBase).ToByteArray(Endian),
        ModbusValueType.UShort => Convert.ToUInt16(text, fromBase).ToByteArray(Endian),
        ModbusValueType.Int => Convert.ToInt32(text, fromBase).ToByteArray(Endian),
        ModbusValueType.UInt => Convert.ToUInt32(text, fromBase).ToByteArray(Endian),
        ModbusValueType.Long => Convert.ToInt64(text, fromBase).ToByteArray(Endian),
        ModbusValueType.ULong => Convert.ToUInt64(text, fromBase).ToByteArray(Endian),
        ModbusValueType.Float => float.Parse(text, CultureInfo.InvariantCulture).ToByteArray(Endian),
        ModbusValueType.Double => double.Parse(text, CultureInfo.InvariantCulture).ToByteArray(Endian),
        _ => []
      };
    }
    catch
    {
      return [];
    }
  }

  private bool TryParseValue(string text, int fromBase, out byte[] bytes)
  {
    bytes = [];
    try
    {
      bytes = ValueType switch
      {
        ModbusValueType.Short => Convert.ToInt16(text, fromBase).ToByteArray(Endian),
        _ => Convert.ToUInt16(text, fromBase).ToByteArray(Endian)
      };
      return bytes.Length == 2;
    }
    catch
    {
      return false;
    }
  }

  #endregion

  #region 轮询

  /// <summary>轮询间隔（毫秒）。</summary>
  [ObservableProperty]
  public partial int PollIntervalMs { get; set; } = 1000;

  /// <summary>开始 / 停止轮询读取。</summary>
  [RelayCommand]
  private async Task TogglePollingAsync()
  {
    if (IsPolling)
    {
      StopPolling();
      return;
    }

    if (!(_client is { IsConnected: true }))
    {
      AddLog("未连接。");
      return;
    }

    if (PollIntervalMs is < 100 or > 60000)
    {
      AddLog("轮询间隔需在 100 ~ 60000 毫秒之间。");
      return;
    }

    IsPolling = true;
    _pollCts = new CancellationTokenSource();
    var ct = _pollCts.Token;

    try
    {
      using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(PollIntervalMs));
      while (!ct.IsCancellationRequested && await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
      {
        if (_client is { IsConnected: true })
        {
          await ReadCoreAsync(ct).ConfigureAwait(false);
        }
        else
        {
          StopPolling();
        }
      }
    }
    catch (OperationCanceledException)
    {
      // 正常停止
    }
    finally
    {
      IsPolling = false;
    }
  }

  private void StopPolling()
  {
    _pollCts?.Cancel();
    _pollCts?.Dispose();
    _pollCts = null;
    IsPolling = false;
  }

  #endregion

  #region 读结果

  /// <summary>读结果行（寄存器：HEX/DEC/位串；线圈：位串）。</summary>
  public ObservableCollection<ModbusResultRow> ResultRows { get; } = [];

  private async Task ReadCoreAsync(CancellationToken ct)
  {
    var request = ModbusRequest.CreateReadRequest(ReadFunction, Address, ReadQuantity, StationId);
    await using var locked = await request.LockAsync(ct);
    var response = await locked.SendAsync(_client!, ct);

    if (response.IsSucceed && response.Data.Length > 0)
    {
      ShowResult(response.Data, response.ReceivedQuantity, Address);
    }
  }

  private void ShowResult(byte[] data, ushort receivedQuantity, ushort startAddress)
  {
    var isCoil = ReadFunction is ModbusFunctionCode.ReadCoils or ModbusFunctionCode.ReadDiscreteInputs;
    Dispatcher.UIThread.Post(() =>
    {
      ResultRows.Clear();
      var count = isCoil ? data.Length / 2 : data.Length / 2;

      for (var i = 0; i < count; i++)
      {
        var bytes = data.AsSpan(i * 2, 2).ToArray();
        var address = (ushort)(startAddress + i);
        ResultRows.Add(isCoil
          ? ModbusResultRow.FromCoilBytes(address, bytes)
          : ModbusResultRow.FromRegisterBytes(address, bytes));
      }
    });
  }

  #endregion

  #region 帧日志与设置

  /// <summary>帧日志。</summary>
  public ObservableCollection<FrameLog> Logs { get; } = [];

  /// <summary>发送字节数。</summary>
  [ObservableProperty]
  public partial long TxBytes { get; set; }

  /// <summary>接收字节数。</summary>
  [ObservableProperty]
  public partial long RxBytes { get; set; }

  private void AppendLog(byte[] content, bool isSent)
  {
    Dispatcher.UIThread.Post(() =>
    {
      Logs.Add(new FrameLog(content, isSent));
      if (isSent)
      {
        TxBytes += content.Length;
      }
      else
      {
        RxBytes += content.Length;
      }

      while (Logs.Count > _settings.LogMaxLines)
      {
        Logs.RemoveAt(0);
      }
    });
  }

  private void AddLog(string message) => SetStatus(message);

  /// <summary>更新状态提示（线程安全）。</summary>
  private void SetStatus(string message) =>
    Dispatcher.UIThread.Post(() => StatusText = message);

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

    if (!SerialPortNames.Contains(PortName))
    {
      PortName = SerialPortNames[0];
    }
  }

  private void LoadSettings()
  {
    var s = _settings.ModbusClient;
    LinkType = Enum.TryParse<ModbusClientLinkType>(s.LinkType, out var lt) ? lt : ModbusClientLinkType.Tcp;
    PortName = s.PortName;
    BaudRate = s.BaudRate;
    DataBits = s.DataBits;
    ParityName = s.Parity;
    StopBitsName = s.StopBits;
    HandshakeName = s.Handshake;
    TargetIp = s.TargetIp;
    TargetPort = s.TargetPort;
    StationId = s.StationId;
    ReadFunctionName = s.ReadFunction;
    WriteFunctionName = s.WriteFunction;
    Address = s.Address;
    AddressString = s.Address.ToString();
    Quantity = s.Quantity;
    ValueType = Enum.TryParse<ModbusValueType>(s.ValueType, out var vt) ? vt : ModbusValueType.UShort;
    EndianName = s.Endian;
    PollIntervalMs = s.PollIntervalMs;
    RefreshSerialPorts();
  }

  private void SaveSettings()
  {
    var s = _settings.ModbusClient;
    s.LinkType = LinkType.ToString();
    s.PortName = PortName;
    s.BaudRate = BaudRate;
    s.DataBits = DataBits;
    s.Parity = ParityName;
    s.StopBits = StopBitsName;
    s.Handshake = HandshakeName;
    s.TargetIp = TargetIp;
    s.TargetPort = (ushort)Math.Clamp(TargetPort, 0, ushort.MaxValue);
    s.StationId = StationId;
    s.ReadFunction = ReadFunctionName;
    s.WriteFunction = WriteFunctionName;
    s.Address = Address;
    s.Quantity = Quantity;
    s.ValueType = ValueType.ToString();
    s.Endian = EndianName;
    s.PollIntervalMs = PollIntervalMs;
    _settings.Save();
  }

  #endregion
}

/// <summary>读结果表的一行。</summary>
public sealed class ModbusResultRow
{
  private ModbusResultRow(ushort address, string hex, string dec, string bits)
  {
    Address = address;
    Hex = hex;
    Dec = dec;
    Bits = bits;
  }

  /// <summary>寄存器地址。</summary>
  public ushort Address { get; }

  /// <summary>十六进制值。</summary>
  public string Hex { get; }

  /// <summary>十进制值。</summary>
  public string Dec { get; }

  /// <summary>低位字节 8 位位串。</summary>
  public string Bits { get; }

  /// <summary>从 2 字节寄存器数据构造行（线上字节为大端）。</summary>
  public static ModbusResultRow FromRegisterBytes(ushort address, byte[] bytes)
  {
    var raw = bytes.AsSpan().ToUInt16(true);
    var hex = $"{raw:X4}";
    var dec = $"{raw:D}";
    var bits = Convert.ToString(bytes[1], 2).PadLeft(8, '0');
    return new ModbusResultRow(address, hex, dec, bits);
  }

  /// <summary>从 2 字节线圈位图构造行（LSB0 位串）。</summary>
  public static ModbusResultRow FromCoilBytes(ushort address, byte[] bytes)
  {
    var raw = BitConverter.ToUInt16(bytes, 0);
    var bits = Convert.ToString(bytes[0], 2).PadLeft(8, '0') + " " +
      Convert.ToString(bytes[1], 2).PadLeft(8, '0');
    return new ModbusResultRow(address, $"{raw:X4}", $"{raw:D}", bits);
  }
}
