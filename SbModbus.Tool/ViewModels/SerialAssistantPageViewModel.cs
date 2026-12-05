using System.Collections.ObjectModel;
using System.IO.Ports;
using System.Net;
using System.Text;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using SbModbus.Tool.Infrastructure;
using SbModbus.Transports;
using SbModbus.Transports.NetTransports;
using SbModbus.Transports.SerialPortTransports;

namespace SbModbus.Tool.ViewModels.Pages;

/// <summary>连接类型。</summary>
public enum SerialLinkType
{
  SerialPort,
  TcpClient,
  TcpServer,
  UdpClient,
  UdpServer
}

/// <summary>服务端模式下的一条客户端会话。</summary>
public sealed class SessionItem
{
  public SessionItem(string name, ITransport transport)
  {
    Name = name;
    Transport = transport;
  }

  public string Name { get; }

  public ITransport Transport { get; }
}

/// <summary>串口助手页：串口 / TCP / UDP 的原始字节收发调试。</summary>
public partial class SerialAssistantPageViewModel : ObservableObject, IDisposable
{
  private readonly AppSettings _settings;
  private readonly FrameRecorder _recorder;

  private ITransport? _transport;
  private TcpSessionServer? _tcpServer;
  private UdpSessionServer? _udpServer;
  private CancellationTokenSource? _loopCts;

  public SerialAssistantPageViewModel()
  {
    _settings = App.Services.GetRequiredService<AppSettings>();
    _recorder = App.Services.GetRequiredService<FrameRecorder>();
    LoadSettings();
  }

  /// <summary>连接类型。</summary>
  [ObservableProperty]
  public partial SerialLinkType LinkType { get; set; } = SerialLinkType.SerialPort;

  /// <summary>是否已连接。</summary>
  [ObservableProperty]
  public partial bool IsConnected { get; set; }

  /// <summary>发送字节数。</summary>
  [ObservableProperty]
  public partial long TxBytes { get; set; }

  /// <summary>接收字节数。</summary>
  [ObservableProperty]
  public partial long RxBytes { get; set; }

  /// <summary>是否正在循环发送。</summary>
  [ObservableProperty]
  public partial bool IsLoopSending { get; set; }

  public void Dispose() => Disconnect();

  partial void OnLinkTypeChanged(SerialLinkType value)
  {
    Disconnect();
    if (value == SerialLinkType.SerialPort)
    {
      RefreshSerialPorts();
    }
  }

  #region 连接与断开

  /// <summary>连接（服务端类型为启动监听）。</summary>
  [RelayCommand]
  private async Task ConnectAsync()
  {
    Disconnect();

    try
    {
      switch (LinkType)
      {
        case SerialLinkType.SerialPort:
          await ConnectSerialAsync();
          break;
        case SerialLinkType.TcpClient:
          await ConnectTcpClientAsync();
          break;
        case SerialLinkType.TcpServer:
          await StartTcpServerAsync();
          break;
        case SerialLinkType.UdpClient:
          await ConnectUdpClientAsync();
          break;
        case SerialLinkType.UdpServer:
          await StartUdpServerAsync();
          break;
      }

      SaveSettings();
    }
    catch (Exception ex)
    {
      AddSystemLog($"连接失败：{ex.Message}");
      Disconnect();
    }
  }

  /// <summary>断开（服务端类型为停止监听）。</summary>
  [RelayCommand]
  private void Disconnect()
  {
    StopLoop();

    if (_transport is not null)
    {
      _transport.OnDataReceived -= OnTransportDataReceived;
      _transport.OnDataSent -= OnTransportDataSent;
      _transport.OnConnectStateChanged -= OnTransportStateChanged;

      if (_transport.IsConnected)
      {
        _ = _transport.DisconnectAsync();
      }

      _transport.Dispose();
      _transport = null;
    }

    if (_tcpServer is not null)
    {
      _tcpServer.OnSessionConnected -= OnServerSessionConnected;
      _tcpServer.OnSessionDisconnected -= OnServerSessionDisconnected;
      _ = _tcpServer.StopAsync();
      _tcpServer.Dispose();
      _tcpServer = null;
    }

    if (_udpServer is not null)
    {
      _udpServer.OnSessionConnected -= OnServerSessionConnected;
      _udpServer.OnSessionDisconnected -= OnServerSessionDisconnected;
      _ = _udpServer.StopAsync();
      _udpServer.Dispose();
      _udpServer = null;
    }

    Sessions.Clear();
    SelectedSession = null;
    IsConnected = false;
    TxBytes = 0;
    RxBytes = 0;
  }

  private async Task ConnectSerialAsync()
  {
    var transport = new SerialPortTransport
    {
      PortName = PortName,
      BaudRate = BaudRate,
      DataBits = DataBits,
      Parity = ParseParity(),
      StopBits = ParseStopBits(),
      Handshake = ParseHandshake(),
      DtrEnable = DtrEnable,
      RtsEnable = RtsEnable,
      ReadTimeout = 2000,
      WriteTimeout = 2000
    };

    await ConnectTransportAsync(transport);
  }

  private async Task ConnectTcpClientAsync()
  {
    if (!IPAddress.TryParse(TargetIp, out var address))
    {
      AddSystemLog("目标地址无效。");
      return;
    }

    var transport = new TcpClientTransport { RemoteAddress = address, RemotePort = (ushort)TargetPort };
    await ConnectTransportAsync(transport);
  }

  private async Task ConnectUdpClientAsync()
  {
    if (!IPAddress.TryParse(TargetIp, out var address))
    {
      AddSystemLog("目标地址无效。");
      return;
    }

    var transport = new UdpClientTransport { RemoteAddress = address, RemotePort = (ushort)TargetPort };
    await ConnectTransportAsync(transport);
  }

  private async Task ConnectTransportAsync(ITransport transport)
  {
    transport.Init();
    transport.OnDataReceived += OnTransportDataReceived;
    transport.OnDataSent += OnTransportDataSent;
    transport.OnConnectStateChanged += OnTransportStateChanged;

    if (!await transport.ConnectAsync())
    {
      AddSystemLog($"{transport.GetTransportInfo()} 连接失败。");
      transport.Dispose();
      return;
    }

    _transport = transport;
    IsConnected = true;
  }

  private async Task StartTcpServerAsync()
  {
    if (!IPAddress.TryParse(LocalIp, out var address))
    {
      AddSystemLog("本地地址无效。");
      return;
    }

    var server = new TcpSessionServer(address, (ushort)Math.Clamp(LocalPort, 0, ushort.MaxValue));
    server.OnSessionConnected += OnServerSessionConnected;
    server.OnSessionDisconnected += OnServerSessionDisconnected;
    await server.StartAsync();

    _tcpServer = server;
    IsConnected = true;
    AddSystemLog($"TCP 监听已启动：{LocalIp}:{LocalPort}");
  }

  private async Task StartUdpServerAsync()
  {
    if (!IPAddress.TryParse(LocalIp, out var address))
    {
      AddSystemLog("本地地址无效。");
      return;
    }

    var server = new UdpSessionServer(address, (ushort)Math.Clamp(LocalPort, 0, ushort.MaxValue));
    server.OnSessionConnected += OnServerSessionConnected;
    server.OnSessionDisconnected += OnServerSessionDisconnected;
    await server.StartAsync();

    _udpServer = server;
    IsConnected = true;
    AddSystemLog($"UDP 监听已启动：{LocalIp}:{LocalPort}");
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

  [ObservableProperty]
  public partial bool DtrEnable { get; set; }

  [ObservableProperty]
  public partial bool RtsEnable { get; set; }

  [ObservableProperty]
  public partial bool BreakState { get; set; }

  public ObservableCollection<string> SerialPortNames { get; } = [];

  public SerialLinkType[] LinkTypes { get; } = [.. Enum.GetValues<SerialLinkType>()];

  public int[] DataBitsValues { get; } = [5, 6, 7, 8];

  public string[] ParityNames { get; } = ["None", "Odd", "Even", "Mark", "Space"];

  public string[] StopBitsNames { get; } = ["None", "1", "2", "1.5"];

  public string[] HandshakeNames { get; } = ["None", "XOnXOff", "RequestToSend", "RequestToSendXOnXOff"];

  [RelayCommand]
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

  #region 网络参数与会话

  [ObservableProperty]
  public partial string TargetIp { get; set; } = "127.0.0.1";

  [ObservableProperty]
  public partial int TargetPort { get; set; } = 13567;

  [ObservableProperty]
  public partial string LocalIp { get; set; } = "0.0.0.0";

  [ObservableProperty]
  public partial int LocalPort { get; set; } = 13567;

  /// <summary>服务端模式下的客户端会话。</summary>
  public ObservableCollection<SessionItem> Sessions { get; } = [];

  [ObservableProperty]
  public partial SessionItem? SelectedSession { get; set; }

  private void OnServerSessionConnected(ITransport transport)
  {
    transport.OnDataReceived += OnServerSessionDataReceived;
    var item = new SessionItem(transport.Name.Length > 0 ? transport.Name : transport.GetTransportInfo(), transport);
    Dispatcher.UIThread.Post(() => Sessions.Add(item));
  }

  private void OnServerSessionDisconnected(ITransport transport)
  {
    transport.OnDataReceived -= OnServerSessionDataReceived;
    Dispatcher.UIThread.Post(() =>
    {
      var item = Sessions.FirstOrDefault(s => ReferenceEquals(s.Transport, transport));
      if (item is not null)
      {
        Sessions.Remove(item);
        if (ReferenceEquals(SelectedSession, item))
        {
          SelectedSession = null;
        }
      }
    });
  }

  private void OnServerSessionDataReceived(ITransport sender, DataReceivedEventArgs e)
  {
    var data = Flatten(e.Data);
    _recorder.Write(data, false);
    AppendLog(data, false);
  }

  #endregion

  #region 收发事件

  private void OnTransportDataReceived(ITransport sender, DataReceivedEventArgs e)
  {
    var data = Flatten(e.Data);
    if (data.Length == 0)
    {
      return;
    }

    _recorder.Write(data, false);
    AppendLog(data, false);
  }

  private void OnTransportDataSent(ITransport sender, ReadOnlyMemory<byte> data)
  {
    if (data.IsEmpty)
    {
      return;
    }

    var bytes = data.ToArray();
    _recorder.Write(bytes, true);
    AppendLog(bytes, true);
  }

  private void OnTransportStateChanged(ITransport sender, bool connected)
  {
    Dispatcher.UIThread.Post(() => IsConnected = connected);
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

  #endregion

  #region 日志

  /// <summary>帧日志。</summary>
  public ObservableCollection<FrameLog> Logs { get; } = [];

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

  private void AddSystemLog(string message)
  {
    Dispatcher.UIThread.Post(() =>
      Logs.Add(new FrameLog(Encoding.UTF8.GetBytes(message), true)));
  }

  [RelayCommand]
  private void ClearLogs() => Logs.Clear();

  #endregion

  #region 发送

  [ObservableProperty]
  public partial bool UseHex { get; set; } = true;

  [ObservableProperty]
  public partial string InputString { get; set; } = string.Empty;

  /// <summary>输入内容的字节预览。</summary>
  [ObservableProperty]
  public partial string OutputPreview { get; set; } = string.Empty;

  /// <summary>发送历史（最近 20 条，去重置顶）；选中即回填输入框。</summary>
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

  /// <summary>循环发送间隔（毫秒）。</summary>
  [ObservableProperty]
  public partial int LoopIntervalMs { get; set; } = 1000;

  partial void OnInputStringChanged(string value) => RefreshPreview();

  partial void OnUseHexChanged(bool value) => RefreshPreview();

  /// <summary>把输入按当前模式解析为字节；HEX 模式容忍空格/逗号/冒号/"0x" 前缀。</summary>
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

  private ITransport? SendTarget =>
    LinkType is SerialLinkType.TcpServer or SerialLinkType.UdpServer ? SelectedSession?.Transport : _transport;

  [RelayCommand]
  private async Task SendAsync()
  {
    var target = SendTarget;
    if (target is not { IsConnected: true })
    {
      return;
    }

    var bytes = GetInputBytes();
    if (bytes.Length == 0)
    {
      return;
    }

    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    using var lt = await target.LockAsync(cts.Token);
    await lt.WriteAsync(bytes, cts.Token);

    PushHistory(InputString);
  }

  /// <summary>开始 / 停止循环发送。</summary>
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
      AddSystemLog("循环发送间隔需在 50 ~ 60000 毫秒之间。");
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
        var target = SendTarget;
        if (target is not { IsConnected: true })
        {
          continue;
        }

        var bytes = GetInputBytes();
        if (bytes.Length == 0)
        {
          continue;
        }

        using var lt = await target.LockAsync(ct);
        await lt.WriteAsync(bytes, ct);
      }
    }
    catch (OperationCanceledException)
    {
      // 正常停止
    }
    catch (Exception ex)
    {
      AddSystemLog($"循环发送异常：{ex.Message}");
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
    LinkType = Enum.TryParse<SerialLinkType>(s.LinkType, out var lt) ? lt : SerialLinkType.SerialPort;
    PortName = s.PortName;
    BaudRate = s.BaudRate;
    DataBits = s.DataBits;
    ParityName = s.Parity;
    StopBitsName = s.StopBits;
    HandshakeName = s.Handshake;
    TargetIp = s.TargetIp;
    TargetPort = s.TargetPort;
    LocalIp = s.LocalIp;
    LocalPort = s.LocalPort;
    RefreshSerialPorts();
  }

  private void SaveSettings()
  {
    var s = _settings.SerialAssistant;
    s.LinkType = LinkType.ToString();
    s.PortName = PortName;
    s.BaudRate = BaudRate;
    s.DataBits = DataBits;
    s.Parity = ParityName;
    s.StopBits = StopBitsName;
    s.Handshake = HandshakeName;
    s.TargetIp = TargetIp;
    s.TargetPort = (ushort)Math.Clamp(TargetPort, 0, ushort.MaxValue);
    s.LocalIp = LocalIp;
    s.LocalPort = (ushort)Math.Clamp(LocalPort, 0, ushort.MaxValue);
    _settings.Save();
  }

  #endregion
}
