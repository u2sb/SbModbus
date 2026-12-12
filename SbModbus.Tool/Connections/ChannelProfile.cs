namespace SbModbus.Tool.Connections;

/// <summary>通道协议身份，决定谁持有收发权。</summary>
public enum ChannelProtocol
{
  /// <summary>原始字节（客户端）。</summary>
  Raw,

  /// <summary>原始字节（服务端，多会话）。</summary>
  RawServer,

  /// <summary>Modbus RTU 主站（可跑在串口或网络透传上）。</summary>
  ModbusRtuMaster,

  /// <summary>Modbus TCP 主站。</summary>
  ModbusTcpMaster
}

/// <summary>服务端端点类型。</summary>
public enum ServerTransportKind
{
  /// <summary>TCP 服务端。</summary>
  Tcp,

  /// <summary>UDP 服务端。</summary>
  Udp,

  /// <summary>串口服务端。</summary>
  Serial
}

/// <summary>通道的可持久化定义。</summary>
public sealed class ChannelProfile
{
  /// <summary>通道标识。</summary>
  public Guid Id { get; set; } = Guid.NewGuid();

  /// <summary>显示名。</summary>
  public string Name { get; set; } = "";

  /// <summary>协议身份。</summary>
  public ChannelProtocol Protocol { get; set; } = ChannelProtocol.Raw;

  /// <summary>启动时自动打开。</summary>
  public bool AutoOpen { get; set; }

  /// <summary>断开后自动重连。</summary>
  public bool AutoReconnect { get; set; } = true;

  /// <summary>客户端端点配置；与服务端端点二选一。</summary>
  public TransportConfig? Transport { get; set; }

  /// <summary>服务端端点配置；与客户端端点二选一。</summary>
  public ServerTransportConfig? ServerTransport { get; set; }
}

/// <summary>服务端端点配置。库只提供客户端传输配置，服务端在此单独描述。</summary>
public sealed class ServerTransportConfig
{
  /// <summary>端点类型。</summary>
  public ServerTransportKind Kind { get; set; } = ServerTransportKind.Tcp;

  /// <summary>绑定地址（Tcp/Udp）。</summary>
  public string BindAddress { get; set; } = "0.0.0.0";

  /// <summary>端口（Tcp/Udp）。</summary>
  public int Port { get; set; } = 502;

  /// <summary>串口名（Serial）。</summary>
  public string PortName { get; set; } = "";

  /// <summary>波特率（Serial）。</summary>
  public int BaudRate { get; set; } = 115200;
}
