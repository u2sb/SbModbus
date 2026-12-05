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
using SbModbus.Protocol.Modbus.ModbusServer;
using SbModbus.Tool.Infrastructure;
using SbModbus.Transports;
using SbModbus.Transports.NetTransports;
using SbModbus.Transports.SerialPortTransports;

namespace SbModbus.Tool.ViewModels;

/// <summary>服务端协议。</summary>
public enum ModbusServerProtocol
{
  Rtu,
  Tcp
}

/// <summary>服务端传输方式。</summary>
public enum ModbusServerLinkType
{
  SerialPort,
  TcpListener,
  TcpConnector,
  UdpListener
}

/// <summary>Modbus 服务端页：从站模拟与数据区绑定。</summary>
public partial class ModbusServerPageViewModel : ObservableObject, IDisposable
{
  private readonly AppSettings _settings;

  private IModbusServer? _server;
  private IModbusTransportServer? _transportServer;
  private readonly List<ITransport> _sessions = [];

  public ModbusServerPageViewModel()
  {
    _settings = App.Services.GetRequiredService<AppSettings>();
    LoadSettings();
  }

  /// <summary>协议（RTU / TCP）。</summary>
  [ObservableProperty]
  public partial ModbusServerProtocol Protocol { get; set; } = ModbusServerProtocol.Tcp;

  /// <summary>传输方式选项。</summary>
  public ModbusServerLinkType[] LinkTypes { get; } = [.. Enum.GetValues<ModbusServerLinkType>()];

  /// <summary>传输方式。</summary>
  [ObservableProperty]
  public partial ModbusServerLinkType LinkType { get; set; } = ModbusServerLinkType.TcpListener;

  /// <summary>是否正在运行。</summary>
  [ObservableProperty]
  public partial bool IsRunning { get; set; }

  /// <summary>会话数。</summary>
  [ObservableProperty]
  public partial int SessionCount { get; set; }

  /// <summary>状态提示文本（启动/停止/错误）。</summary>
  [ObservableProperty]
  public partial string StatusText { get; set; } = "已停止";

  /// <summary>站号集合（逗号分隔）。</summary>
  [ObservableProperty]
  public partial string StationIds { get; set; } = "1";

  public void Dispose()
  {
    Stop();
    GC.SuppressFinalize(this);
  }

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

  private static Parity ParseParity(string name) => name switch
  {
    "Odd" => Parity.Odd,
    "Even" => Parity.Even,
    "Mark" => Parity.Mark,
    "Space" => Parity.Space,
    _ => Parity.None
  };

  private static StopBits ParseStopBits(string name) => name switch
  {
    "None" => StopBits.None,
    "2" => StopBits.Two,
    "1.5" => StopBits.OnePointFive,
    _ => StopBits.One
  };

  private static Handshake ParseHandshake(string name) => name switch
  {
    "XOnXOff" => Handshake.XOnXOff,
    "RequestToSend" => Handshake.RequestToSend,
    "RequestToSendXOnXOff" => Handshake.RequestToSendXOnXOff,
    _ => Handshake.None
  };

  #endregion

  #region 网络参数

  [ObservableProperty]
  public partial string LocalIp { get; set; } = "0.0.0.0";

  [ObservableProperty]
  public partial int LocalPort { get; set; } = 502;

  [ObservableProperty]
  public partial string TargetIp { get; set; } = "127.0.0.1";

  [ObservableProperty]
  public partial int TargetPort { get; set; } = 502;

  #endregion

  #region 数据区绑定

  /// <summary>数据区绑定列表。</summary>
  public ObservableCollection<ModbusBindingItem> Bindings { get; } = [];

  [RelayCommand]
  private void AddBinding()
  {
    Bindings.Add(new ModbusBindingItem());
    SaveSettings();
  }

  [RelayCommand]
  private void RemoveBinding(ModbusBindingItem item)
  {
    item.Deactivate(_server);
    Bindings.Remove(item);
    SaveSettings();
  }

  /// <summary>把绑定值写入服务端数据区。</summary>
  private void ApplyBindings(IModbusServer server)
  {
    foreach (var binding in Bindings)
    {
      try
      {
        binding.Apply(server);
        binding.Activate(server);
      }
      catch (Exception ex)
      {
        AddLog($"绑定应用失败（{binding.AreaType} @{binding.Address}）：{ex.Message}");
      }
    }
  }

  private void DeactivateBindings()
  {
    foreach (var binding in Bindings)
    {
      binding.Deactivate(_server);
    }
  }

  #endregion

  #region 启动与停止

  /// <summary>启动服务端。</summary>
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
      _server = Protocol == ModbusServerProtocol.Rtu ? new ModbusRtuServer() : new ModbusTcpServer();
      foreach (var id in ParseStationIds())
      {
        _server.UnitIdentifier.Add(id);
      }

      ApplyBindings(_server);

      _transportServer = LinkType switch
      {
        ModbusServerLinkType.SerialPort => CreateSerialServer(),
        ModbusServerLinkType.TcpListener => CreateTcpListener(),
        ModbusServerLinkType.TcpConnector => CreateTcpConnector(),
        ModbusServerLinkType.UdpListener => CreateUdpListener(),
        _ => throw new InvalidOperationException("未知传输方式")
      };

      _transportServer.OnSessionConnected += OnSessionConnected;
      _transportServer.OnSessionDisconnected += OnSessionDisconnected;

      // 先启动传输服务器（监听/打开端口），再启动协议服务器（帧处理循环）
      await _transportServer.StartAsync();

      // 2.x 的 StartAsync 立即返回，处理循环在后台执行
      await _server.StartAsync(_transportServer);
      IsRunning = true;
      AddLog("运行中");
      SaveSettings();
    }
    catch (Exception ex)
    {
      Stop();
      AddLog($"启动失败：{ex.Message}");
    }
  }

  /// <summary>停止服务端。</summary>
  [RelayCommand]
  private void Stop()
  {
    DeactivateBindings();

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
    SetStatus("已停止");
  }

  private IModbusTransportServer CreateSerialServer()
  {
    RefreshSerialPorts();
    return new SerialPortTransportServer
    {
      PortName = PortName,
      BaudRate = BaudRate,
      DataBits = DataBits,
      Parity = ParseParity(ParityName),
      StopBits = ParseStopBits(StopBitsName),
      Transport = { Handshake = ParseHandshake(HandshakeName) }
    };
  }

  private IModbusTransportServer CreateTcpListener()
  {
    if (!IPAddress.TryParse(LocalIp, out var address))
    {
      throw new InvalidOperationException($"本地地址无效：{LocalIp}");
    }

    return new TcpTransportServer(address, (ushort)Math.Clamp(LocalPort, 0, ushort.MaxValue));
  }

  private IModbusTransportServer CreateUdpListener()
  {
    if (!IPAddress.TryParse(LocalIp, out var address))
    {
      throw new InvalidOperationException($"本地地址无效：{LocalIp}");
    }

    return new UdpTransportServer(address, (ushort)Math.Clamp(LocalPort, 0, ushort.MaxValue));
  }

  private IModbusTransportServer CreateTcpConnector()
  {
    if (!IPAddress.TryParse(TargetIp, out var address))
    {
      throw new InvalidOperationException($"目标地址无效：{TargetIp}");
    }

    return new TcpClientTransportServer
    {
      Transport =
      {
        RemoteAddress = address,
        RemotePort = (ushort)Math.Clamp(TargetPort, 0, ushort.MaxValue)
      }
    };
  }

  private IEnumerable<byte> ParseStationIds()
  {
    var parts = StationIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    foreach (var part in parts)
    {
      if (byte.TryParse(part, out var id))
      {
        yield return id;
      }
    }
  }

  #endregion

  #region 会话与帧日志

  /// <summary>帧日志。</summary>
  public ObservableCollection<FrameLog> Logs { get; } = [];

  private void OnSessionConnected(ITransport transport)
  {
    transport.OnDataReceived += OnSessionDataReceived;
    transport.OnDataSent += OnSessionDataSent;
    _sessions.Add(transport);
    Dispatcher.UIThread.Post(() => SessionCount = _sessions.Count);
    AddLog($"会话接入：{transport.GetTransportInfo()}");
  }

  private void OnSessionDisconnected(ITransport transport)
  {
    transport.OnDataReceived -= OnSessionDataReceived;
    transport.OnDataSent -= OnSessionDataSent;
    _sessions.Remove(transport);
    Dispatcher.UIThread.Post(() => SessionCount = _sessions.Count);
    AddLog($"会话断开：{transport.GetTransportInfo()}");
  }

  private void OnSessionDataReceived(ITransport sender, DataReceivedEventArgs e)
  {
    var data = Flatten(e.Data);
    if (data.Length == 0)
    {
      return;
    }

    FrameBus.Instance.Publish("从站", false, data);
    AppendLog(data, false);
  }

  private void OnSessionDataSent(ITransport sender, ReadOnlyMemory<byte> data)
  {
    if (data.IsEmpty)
    {
      return;
    }

    var bytes = data.ToArray();
    FrameBus.Instance.Publish("从站", true, bytes);
    AppendLog(bytes, true);
  }

  /// <summary>把接收环的两段视图复制为连续数组（事件返回后视图即失效）。</summary>
  private static byte[] Flatten(in Sb.Extensions.System.Buffers.RingBufferMemory<byte> window)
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

  private void AppendLog(byte[] content, bool isSent)
  {
    Dispatcher.UIThread.Post(() =>
    {
      Logs.Add(new FrameLog(content, isSent));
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

  [RelayCommand]
  private void ClearLogs() => Logs.Clear();

  #endregion

  #region 设置

  private void LoadSettings()
  {
    var s = _settings.ModbusServer;
    Protocol = Enum.TryParse<ModbusServerProtocol>(s.Protocol, out var p) ? p : ModbusServerProtocol.Tcp;
    LinkType = Enum.TryParse<ModbusServerLinkType>(s.LinkType, out var l) ? l : ModbusServerLinkType.TcpListener;
    PortName = s.PortName;
    BaudRate = s.BaudRate;
    DataBits = s.DataBits;
    ParityName = s.Parity;
    StopBitsName = s.StopBits;
    HandshakeName = s.Handshake;
    LocalIp = s.LocalIp;
    LocalPort = s.LocalPort;
    TargetIp = s.TargetIp;
    TargetPort = s.TargetPort;
    StationIds = string.Join(",", s.StationIds);
    RefreshSerialPorts();

    // 恢复绑定的持久化形态（值由用户重新输入，避免旧数据误写设备）
    foreach (var saved in s.Bindings)
    {
      Bindings.Add(ModbusBindingItem.FromSaved(saved));
    }
  }

  private void SaveSettings()
  {
    var s = _settings.ModbusServer;
    s.Protocol = Protocol.ToString();
    s.LinkType = LinkType.ToString();
    s.PortName = PortName;
    s.BaudRate = BaudRate;
    s.DataBits = DataBits;
    s.Parity = ParityName;
    s.StopBits = StopBitsName;
    s.Handshake = HandshakeName;
    s.LocalIp = LocalIp;
    s.LocalPort = (ushort)Math.Clamp(LocalPort, 0, ushort.MaxValue);
    s.TargetIp = TargetIp;
    s.TargetPort = (ushort)Math.Clamp(TargetPort, 0, ushort.MaxValue);
    s.StationIds = [.. ParseStationIds()];
    s.Bindings = [.. Bindings.Select(b => b.ToSaved())];
    _settings.Save();
  }

  #endregion
}

