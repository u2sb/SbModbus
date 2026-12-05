using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Sb.Extensions.System;
using SbModbus.Protocol.Modbus;
using SbModbus.Protocol.Modbus.ModbusClient;
using SbModbus.Tool.Infrastructure;

namespace SbModbus.Tool.ViewModels;

/// <summary>Modbus 帧类型：RTU / TCP。</summary>
public enum ModbusFraming
{
  Rtu,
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

/// <summary>Modbus 客户端页：基于主站通道的读写调试，内嵌「编程」模块；RTU / TCP 帧类型页内切换。</summary>
public partial class ModbusClientPageViewModel : ObservableObject, IDisposable
{
  private readonly ChannelManager _channels;
  private readonly AppSettings _settings;
  private CancellationTokenSource? _pollCts;

  public ModbusClientPageViewModel(ChannelManager channels, AppSettings settings)
  {
    _channels = channels;
    _settings = settings;
    _channels.Changed += OnChannelsChanged;
    FrameBus.Instance.FrameArrived += OnFrameArrived;
    RebuildChannels();
    SelectedChannel = Channels.FirstOrDefault();
    Program = new ProgramModuleViewModel(GetClient);
    LoadSettings();
  }

  /// <summary>帧类型（RTU / TCP），页面内切换。</summary>
  [ObservableProperty]
  public partial ModbusFraming Framing { get; set; } = ModbusFraming.Tcp;

  /// <summary>帧类型选项。</summary>
  public ModbusFraming[] Framings { get; } = [.. Enum.GetValues<ModbusFraming>()];

  /// <summary>可选通道（客户端型端点；RTU 另含串口/管道/UDS）。</summary>
  public ObservableCollection<ChannelProfile> Channels { get; } = [];

  [ObservableProperty]
  public partial ChannelProfile? SelectedChannel { get; set; }

  partial void OnFramingChanged(ModbusFraming value) => RebuildChannels();

  /// <summary>打开通道时使用的协议身份。</summary>
  private ChannelProtocol OpenProtocol =>
    Framing == ModbusFraming.Tcp ? ChannelProtocol.ModbusTcpMaster : ChannelProtocol.ModbusRtuMaster;

  [ObservableProperty]
  public partial bool IsOpen { get; set; }

  [ObservableProperty]
  public partial bool IsConnected { get; set; }

  [ObservableProperty]
  public partial string StatusText { get; set; } = "未打开";

  [ObservableProperty]
  public partial bool IsPolling { get; set; }

  /// <summary>编程模块。</summary>
  public ProgramModuleViewModel Program { get; }

  public void Dispose()
  {
    _channels.Changed -= OnChannelsChanged;
    FrameBus.Instance.FrameArrived -= OnFrameArrived;
    Program.Dispose();
    StopPolling();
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
    foreach (var profile in _channels.Profiles.Where(p =>
               Framing == ModbusFraming.Tcp
                 ? p.Endpoint is EndpointKind.TcpClient or EndpointKind.UdpClient
                 : p.Endpoint is EndpointKind.Serial or EndpointKind.TcpClient or EndpointKind.UdpClient
                   or EndpointKind.NamedPipeClient or EndpointKind.UdsClient))
    {
      Channels.Add(profile);
    }

    if (SelectedChannel is not null && !Channels.Contains(SelectedChannel))
    {
      SelectedChannel = Channels.FirstOrDefault();
    }
  }

  private void RefreshState()
  {
    if (SelectedChannel is null)
    {
      IsOpen = false;
      IsConnected = false;
      StatusText = "没有可用通道，请先在连接管理中创建";
      return;
    }

    var runtime = _channels.GetRuntime(SelectedChannel);
    IsOpen = runtime.IsOpen;
    IsConnected = runtime.IsOpen && runtime.ModbusClient?.IsConnected == true;
    StatusText = runtime.IsOpen ? "已打开" : runtime.LastError is { Length: > 0 } e ? $"未打开：{e}" : "未打开";
  }

  #region 打开/关闭

  /// <summary>打开通道。</summary>
  [RelayCommand]
  private async Task OpenAsync()
  {
    if (SelectedChannel is null)
    {
      return;
    }

    await _channels.OpenAsync(SelectedChannel, OpenProtocol);
    RefreshState();
  }

  /// <summary>关闭通道。</summary>
  [RelayCommand]
  private async Task CloseAsync()
  {
    if (SelectedChannel is null)
    {
      return;
    }

    StopPolling();
    await _channels.CloseAsync(SelectedChannel);
    RefreshState();
  }

  private IModbusClient? GetClient()
  {
    if (SelectedChannel is null)
    {
      SetStatus("未选择通道");
      return null;
    }

    var client = _channels.GetRuntime(SelectedChannel).ModbusClient;
    if (client is not { IsConnected: true })
    {
      SetStatus("通道未打开");
      return null;
    }

    return client;
  }

  #endregion

  #region 请求参数

  [ObservableProperty]
  public partial byte StationId { get; set; } = 1;

  [ObservableProperty]
  public partial string ReadFunctionName { get; set; } = "ReadHoldingRegisters";

  [ObservableProperty]
  public partial string WriteFunctionName { get; set; } = "WriteMultipleRegisters";

  public string[] ReadFunctionNames { get; } =
    ["ReadCoils", "ReadDiscreteInputs", "ReadHoldingRegisters", "ReadInputRegisters"];

  public string[] WriteFunctionNames { get; } =
    ["WriteSingleCoil", "WriteSingleRegister", "WriteMultipleRegisters"];

  private ModbusFunctionCode ReadFunction => ParseReadFunction(ReadFunctionName);

  private ModbusFunctionCode WriteFunction => WriteFunctionName switch
  {
    "WriteSingleCoil" => ModbusFunctionCode.WriteSingleCoil,
    "WriteSingleRegister" => ModbusFunctionCode.WriteSingleRegister,
    _ => ModbusFunctionCode.WriteMultipleRegisters
  };

  private static ModbusFunctionCode ParseReadFunction(string name) => name switch
  {
    "ReadCoils" => ModbusFunctionCode.ReadCoils,
    "ReadDiscreteInputs" => ModbusFunctionCode.ReadDiscreteInputs,
    "ReadInputRegisters" => ModbusFunctionCode.ReadInputRegisters,
    _ => ModbusFunctionCode.ReadHoldingRegisters
  };

  [ObservableProperty]
  public partial ushort Address { get; set; }

  [ObservableProperty]
  public partial int AddressBase { get; set; }

  [ObservableProperty]
  public partial string AddressString { get; set; } = "0";

  partial void OnAddressStringChanged(string value)
  {
    if (ushort.TryParse(value, AddressBase == 0 ? NumberStyles.None : NumberStyles.HexNumber,
          CultureInfo.InvariantCulture, out var v))
    {
      Address = v;
    }
  }

  partial void OnAddressBaseChanged(int value) => AddressString = Address.ToString(value == 0 ? "D" : "X4");

  [ObservableProperty]
  public partial ushort Quantity { get; set; } = 10;

  [ObservableProperty]
  public partial ModbusValueType ValueType { get; set; } = ModbusValueType.UShort;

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

  [ObservableProperty]
  public partial string EndianName { get; set; } = "ABCD";

  public string[] EndianNames { get; } = ["DCBA", "ABCD", "BADC", "CDAB"];

  private BigAndSmallEndianEncodingMode Endian => EndianName switch
  {
    "DCBA" => BigAndSmallEndianEncodingMode.DCBA,
    "BADC" => BigAndSmallEndianEncodingMode.BADC,
    "CDAB" => BigAndSmallEndianEncodingMode.CDAB,
    _ => BigAndSmallEndianEncodingMode.ABCD
  };

  private ushort ReadQuantity => ValueType switch
  {
    ModbusValueType.Int or ModbusValueType.UInt or ModbusValueType.Float => (ushort)Math.Min(Quantity * 2, 125),
    ModbusValueType.Long or ModbusValueType.ULong or ModbusValueType.Double => (ushort)Math.Min(Quantity * 4, 125),
    _ => Quantity
  };

  [ObservableProperty]
  public partial string ValueString { get; set; } = "0";

  [ObservableProperty]
  public partial int ValueBase { get; set; }

  #endregion

  #region 读写

  /// <summary>读取。</summary>
  [RelayCommand]
  private async Task ReadAsync()
  {
    var client = GetClient();
    if (client is null)
    {
      return;
    }

    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    var request = ModbusRequest.CreateReadRequest(ReadFunction, Address, ReadQuantity, StationId);
    await using var locked = await request.LockAsync(cts.Token);
    var response = await locked.SendAsync(client, cts.Token);

    if (response.IsSucceed && response.Data.Length > 0)
    {
      ShowResult(response.Data, Address);
      SetStatus("读取成功");
    }
    else
    {
      SetStatus($"读取失败：{response.Message}");
    }
  }

  /// <summary>写入。</summary>
  [RelayCommand]
  private async Task WriteAsync()
  {
    var client = GetClient();
    if (client is null)
    {
      return;
    }

    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    var fromBase = ValueBase == 0 ? 10 : 16;

    ModbusRequest? request = WriteFunction switch
    {
      ModbusFunctionCode.WriteSingleCoil => ModbusRequest.CreateWriteSingleCoil(
        Address, ValueString.Trim() is not ("0" or "" or "false"), StationId),
      ModbusFunctionCode.WriteSingleRegister when TryParseValue(ValueString, fromBase, out var single) &&
        single.Length == 2 => ModbusRequest.CreateWriteSingleRegister(Address, single, StationId),
      ModbusFunctionCode.WriteMultipleRegisters => ModbusRequest.CreateWriteMultipleRegisters(
        Address, GetWriteBytes(fromBase), StationId),
      _ => null
    };

    if (request is null)
    {
      SetStatus($"值无效：{ValueString}");
      return;
    }

    await using var locked = await request.LockAsync(cts.Token);
    var response = await locked.SendAsync(client, cts.Token);
    SetStatus(response.IsSucceed ? "写入成功" : $"写入失败：{response.Message}");
  }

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
      bytes = ValueType == ModbusValueType.Short
        ? Convert.ToInt16(text, fromBase).ToByteArray(Endian)
        : Convert.ToUInt16(text, fromBase).ToByteArray(Endian);
      return bytes.Length == 2;
    }
    catch
    {
      return false;
    }
  }

  #endregion

  #region 轮询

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

    if (GetClient() is null)
    {
      return;
    }

    if (PollIntervalMs is < 100 or > 60000)
    {
      SetStatus("轮询间隔需在 100 ~ 60000 毫秒之间");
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
        var client = SelectedChannel is null ? null : _channels.GetRuntime(SelectedChannel).ModbusClient;
        if (client is not { IsConnected: true })
        {
          StopPolling();
          break;
        }

        try
        {
          var request = ModbusRequest.CreateReadRequest(ReadFunction, Address, ReadQuantity, StationId);
          await using var locked = await request.LockAsync(ct);
          var response = await locked.SendAsync(client, ct);
          if (response.IsSucceed && response.Data.Length > 0)
          {
            ShowResult(response.Data, Address);
          }
        }
        catch (OperationCanceledException)
        {
          throw;
        }
        catch (Exception ex)
        {
          SetStatus($"轮询失败：{ex.Message}");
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

  private void ShowResult(byte[] data, ushort startAddress)
  {
    var isCoil = ReadFunction is ModbusFunctionCode.ReadCoils or ModbusFunctionCode.ReadDiscreteInputs;
    Dispatcher.UIThread.Post(() =>
    {
      ResultRows.Clear();
      var count = data.Length / 2;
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

  #region 帧日志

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

  private void SetStatus(string message) => Dispatcher.UIThread.Post(() => StatusText = message);

  #endregion

  #region 设置

  private void LoadSettings()
  {
    var s = _settings.ModbusClient;
    StationId = s.StationId;
    ReadFunctionName = s.ReadFunction;
    WriteFunctionName = s.WriteFunction;
    Address = s.Address;
    AddressString = s.Address.ToString();
    Quantity = s.Quantity;
    ValueType = Enum.TryParse<ModbusValueType>(s.ValueType, out var vt) ? vt : ModbusValueType.UShort;
    ValueTypeName = ValueType.ToString();
    EndianName = s.Endian;
    PollIntervalMs = s.PollIntervalMs;
  }

  private void SaveSettings()
  {
    var s = _settings.ModbusClient;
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
    return new ModbusResultRow(address, $"{raw:X4}", $"{raw:D}",
      Convert.ToString(bytes[1], 2).PadLeft(8, '0'));
  }

  /// <summary>从 2 字节线圈位图构造行。</summary>
  public static ModbusResultRow FromCoilBytes(ushort address, byte[] bytes)
  {
    var raw = BitConverter.ToUInt16(bytes, 0);
    return new ModbusResultRow(address, $"{raw:X4}", $"{raw:D}",
      Convert.ToString(bytes[0], 2).PadLeft(8, '0') + " " +
      Convert.ToString(bytes[1], 2).PadLeft(8, '0'));
  }
}
