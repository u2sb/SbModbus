using System.IO.Ports;
using System.Text.Json.Serialization;

namespace SbModbus.Tool.Connections;

/// <summary>通用传输连接配置：JSON 按 <c>$type</c>（取各实现的 <see cref="SerialPortConfig.TypeDiscriminator" /> 等常量）区分实现。</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]
[JsonDerivedType(typeof(SerialPortConfig), SerialPortConfig.TypeDiscriminator)]
[JsonDerivedType(typeof(TcpConfig), TcpConfig.TypeDiscriminator)]
[JsonDerivedType(typeof(UdpConfig), UdpConfig.TypeDiscriminator)]
[JsonDerivedType(typeof(UdsConfig), UdsConfig.TypeDiscriminator)]
[JsonDerivedType(typeof(NamedPipeConfig), NamedPipeConfig.TypeDiscriminator)]
public abstract record TransportConfig
{
  /// <summary>传输名（日志与诊断用；空则用实现默认名）。</summary>
  public string? Name { get; set; }

  /// <summary>读超时（毫秒）。</summary>
  public int ReadTimeout { get; set; } = 2000;

  /// <summary>写超时（毫秒）。</summary>
  public int WriteTimeout { get; set; } = 2000;
}

/// <summary>串口连接。</summary>
public sealed record SerialPortConfig : TransportConfig
{
  /// <summary>JSON <c>$type</c> 鉴别器。</summary>
  public const string TypeDiscriminator = "SerialPort";

  /// <summary>串口名（如 COM1）。</summary>
  public string PortName { get; set; } = "";

  /// <summary>波特率。</summary>
  public int BaudRate { get; set; } = 9600;

  /// <summary>校验位。</summary>
  public Parity Parity { get; set; } = Parity.None;

  /// <summary>数据位。</summary>
  public int DataBits { get; set; } = 8;

  /// <summary>停止位。</summary>
  public StopBits StopBits { get; set; } = StopBits.One;

  /// <summary>流控。</summary>
  public Handshake Handshake { get; set; } = Handshake.None;
}

/// <summary>TCP 客户端连接。</summary>
public sealed record TcpConfig : TransportConfig
{
  /// <summary>JSON <c>$type</c> 鉴别器。</summary>
  public const string TypeDiscriminator = "Tcp";

  /// <summary>主机地址（IP 字面量）。</summary>
  public string Host { get; set; } = "";

  /// <summary>端口。</summary>
  public ushort Port { get; set; }
}

/// <summary>UDP 客户端连接。</summary>
public sealed record UdpConfig : TransportConfig
{
  /// <summary>JSON <c>$type</c> 鉴别器。</summary>
  public const string TypeDiscriminator = "Udp";

  /// <summary>主机地址（IP 字面量）。</summary>
  public string Host { get; set; } = "";

  /// <summary>端口。</summary>
  public ushort Port { get; set; }
}

/// <summary>Unix 域套接字客户端连接。</summary>
public sealed record UdsConfig : TransportConfig
{
  /// <summary>JSON <c>$type</c> 鉴别器。</summary>
  public const string TypeDiscriminator = "Uds";

  /// <summary>套接字路径。</summary>
  public string SocketPath { get; set; } = "";
}

/// <summary>命名管道客户端连接。</summary>
public sealed record NamedPipeConfig : TransportConfig
{
  /// <summary>JSON <c>$type</c> 鉴别器。</summary>
  public const string TypeDiscriminator = "NamedPipe";

  /// <summary>管道名。</summary>
  public string PipeName { get; set; } = "";

  /// <summary>服务端机器名（本机为 <c>.</c>）。</summary>
  public string ServerName { get; set; } = ".";

  /// <summary>连接超时（毫秒）。</summary>
  public int ConnectTimeoutMs { get; set; } = 3000;

  /// <summary>缓冲区大小。</summary>
  public int BufferSize { get; set; } = 4096;
}
