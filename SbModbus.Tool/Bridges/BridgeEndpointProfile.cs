using System.IO.Ports;

using CommunityToolkit.Mvvm.ComponentModel;

namespace SbModbus.Tool.Bridges;

/// <summary>桥接端点类型。</summary>
public enum BridgeEndpointKind
{
  /// <summary>串口（真实或虚拟）。</summary>
  Serial,

  /// <summary>TCP 客户端。</summary>
  TcpClient,

  /// <summary>UDP 客户端。</summary>
  UdpClient,

  /// <summary>TCP 服务端。</summary>
  TcpServer,

  /// <summary>UDP 服务端。</summary>
  UdpServer,

  /// <summary>命名管道客户端；连接 HHD PipePort 创建的管道。</summary>
  PipeClient,

  /// <summary>命名管道服务端；创建管道供 HHD PipePort 连接。</summary>
  PipeServer
}

/// <summary>桥接端点定义；与普通通道分开管理，只供桥接使用。</summary>
public sealed class BridgeEndpointProfile : ObservableObject
{
  private BridgeEndpointKind _kind = BridgeEndpointKind.Serial;

  /// <summary>端点标识。</summary>
  public Guid Id { get; set; } = Guid.NewGuid();

  /// <summary>显示名。</summary>
  public string Name { get; set; } = "";

  /// <summary>端点类型；变化时刷新按类型显示的参数块。</summary>
  public BridgeEndpointKind Kind
  {
    get => _kind;
    set
    {
      if (!SetProperty(ref _kind, value))
      {
        return;
      }

      OnPropertyChanged(nameof(IsSerial));
      OnPropertyChanged(nameof(IsClient));
      OnPropertyChanged(nameof(IsServer));
      OnPropertyChanged(nameof(IsPipe));
      OnPropertyChanged(nameof(Summary));
    }
  }

  /// <summary>是否串口端点。</summary>
  public bool IsSerial => _kind == BridgeEndpointKind.Serial;

  /// <summary>是否网络客户端端点。</summary>
  public bool IsClient => _kind is BridgeEndpointKind.TcpClient or BridgeEndpointKind.UdpClient;

  /// <summary>是否网络服务端端点。</summary>
  public bool IsServer => _kind is BridgeEndpointKind.TcpServer or BridgeEndpointKind.UdpServer;

  /// <summary>是否命名管道端点。</summary>
  public bool IsPipe => _kind is BridgeEndpointKind.PipeClient or BridgeEndpointKind.PipeServer;

  /// <summary>串口名。</summary>
  public string PortName { get; set; } = "COM1";

  /// <summary>波特率。</summary>
  public int BaudRate { get; set; } = 115200;

  /// <summary>校验位。</summary>
  public Parity Parity { get; set; } = Parity.None;

  /// <summary>数据位。</summary>
  public int DataBits { get; set; } = 8;

  /// <summary>停止位。</summary>
  public StopBits StopBits { get; set; } = StopBits.One;

  /// <summary>流控。</summary>
  public Handshake Handshake { get; set; } = Handshake.None;

  /// <summary>命名管道名，不含 <c>\\.\pipe\</c> 前缀。</summary>
  public string PipeName { get; set; } = "Best.DebugTools";

  /// <summary>远端地址（客户端）。</summary>
  public string Host { get; set; } = "127.0.0.1";

  /// <summary>远端端口（客户端）。</summary>
  public int Port { get; set; } = 9000;

  /// <summary>绑定地址（服务端）。</summary>
  public string BindAddress { get; set; } = "0.0.0.0";

  /// <summary>监听端口（服务端）。</summary>
  public int ServerPort { get; set; } = 9000;

  /// <summary>读超时（毫秒）。</summary>
  public int ReadTimeoutMs { get; set; } = 2000;

  /// <summary>写超时（毫秒）。</summary>
  public int WriteTimeoutMs { get; set; } = 2000;

  /// <summary>端点摘要，用于列表显示。</summary>
  public string Summary => Kind switch
  {
    BridgeEndpointKind.Serial => $"{PortName} {BaudRate}",
    BridgeEndpointKind.TcpClient => $"TCP {Host}:{Port}",
    BridgeEndpointKind.UdpClient => $"UDP {Host}:{Port}",
    BridgeEndpointKind.TcpServer => $"TCP {BindAddress}:{ServerPort}",
    BridgeEndpointKind.UdpServer => $"UDP {BindAddress}:{ServerPort}",
    BridgeEndpointKind.PipeClient => $"Pipe 客户端 {PipeName}",
    BridgeEndpointKind.PipeServer => $"Pipe 服务端 {PipeName}",
    _ => string.Empty
  };
}
