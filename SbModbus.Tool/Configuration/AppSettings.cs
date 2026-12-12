using SbModbus.Tool.Bridges;
using SbModbus.Tool.Connections;

namespace SbModbus.Tool.Configuration;

/// <summary>配置根对象；schema 与旧版 settings/app.json 不兼容，版本不符时整体丢弃重建。</summary>
public sealed class AppSettings
{
  /// <summary>配置 schema 版本；缺失（旧文件）或与程序支持的版本不符时把旧文件改名为 app.json.old 后用默认值重建。</summary>
  public int? SchemaVersion { get; set; } = 1;

  /// <summary>外观。</summary>
  public AppearanceOptions Appearance { get; set; } = new();

  /// <summary>报文采集与显示。</summary>
  public FrameOptions Frames { get; set; } = new();

  /// <summary>连接通道。</summary>
  public List<ChannelProfile> Channels { get; set; } = CreateDefaultChannels();

  /// <summary>桥接端点；独立于普通通道。</summary>
  public List<BridgeEndpointProfile> BridgeEndpoints { get; set; } = [];

  /// <summary>桥接定义。</summary>
  public List<BridgeProfile> Bridges { get; set; } = [];

  /// <summary>新建通道的默认值。</summary>
  public ConnectionDefaults ConnectionDefaults { get; set; } = new();

  /// <summary>各页面的行为参数。</summary>
  public PageOptions Pages { get; set; } = new();

  /// <summary>默认通道档案：Raw / Modbus RTU 主站 / Modbus TCP 主站各一条，命名与端点默认值照抄 BDT。</summary>
  private static List<ChannelProfile> CreateDefaultChannels() =>
  [
    new ChannelProfile
    {
      Name = "Raw 1",
      Protocol = ChannelProtocol.Raw,
      Transport = new SerialPortConfig { PortName = "COM1", BaudRate = 115200 }
    },
    new ChannelProfile
    {
      Name = "ModbusRtuMaster 1",
      Protocol = ChannelProtocol.ModbusRtuMaster,
      Transport = new SerialPortConfig { PortName = "COM1", BaudRate = 9600 }
    },
    new ChannelProfile
    {
      Name = "ModbusTcpMaster 1",
      Protocol = ChannelProtocol.ModbusTcpMaster,
      Transport = new TcpConfig { Host = "127.0.0.1", Port = 502 }
    }
  ];
}

/// <summary>外观设置。</summary>
public sealed class AppearanceOptions
{
  /// <summary>界面语言。</summary>
  public string Language { get; set; } = "zh-CN";

  /// <summary>主题。</summary>
  public ThemeMode Theme { get; set; } = ThemeMode.System;

  /// <summary>导航是否折叠。</summary>
  public bool NavCollapsed { get; set; }
}

/// <summary>主题模式。</summary>
public enum ThemeMode
{
  /// <summary>跟随系统。</summary>
  System,

  /// <summary>亮色。</summary>
  Light,

  /// <summary>暗色。</summary>
  Dark
}

/// <summary>报文设置。</summary>
public sealed class FrameOptions
{
  /// <summary>是否采集报文。</summary>
  public bool Capture { get; set; } = true;

  /// <summary>是否写入帧日志文件。</summary>
  public bool LogToFile { get; set; } = true;

  /// <summary>帧日志保留天数。</summary>
  public int RetentionDays { get; set; } = 7;

  /// <summary>单个帧日志文件上限（MB）。</summary>
  public int FileMaxMB { get; set; } = 64;

  /// <summary>payload 环形区大小（字节）。</summary>
  public int ArenaBytes { get; set; } = 64 * 1024 * 1024;

  /// <summary>单帧最大字节数，超出截断。</summary>
  public int MaxFrameBytes { get; set; } = 4096;

  /// <summary>每个视图保留的最大行数。</summary>
  public int MaxRows { get; set; } = 20_000;

  /// <summary>视图刷新频率（Hz）。</summary>
  public int UiRefreshHz { get; set; } = 20;

  /// <summary>是否自动滚动到最新。</summary>
  public bool AutoScroll { get; set; } = true;
}

/// <summary>新建通道的默认值。</summary>
public sealed class ConnectionDefaults
{
  /// <summary>读超时（毫秒）。</summary>
  public int ReadTimeoutMs { get; set; } = 2000;

  /// <summary>写超时（毫秒）。</summary>
  public int WriteTimeoutMs { get; set; } = 2000;

  /// <summary>是否自动重连。</summary>
  public bool AutoReconnect { get; set; } = true;
}

/// <summary>各页面的行为参数。</summary>
public sealed class PageOptions
{
  /// <summary>串口助手。</summary>
  public SerialPageOptions Serial { get; set; } = new();

  /// <summary>报文监视。</summary>
  public FramesPageOptions Frames { get; set; } = new();

  /// <summary>Modbus 客户端。</summary>
  public ModbusPageOptions Modbus { get; set; } = new();

  /// <summary>Modbus 服务端。</summary>
  public ModbusServerPageOptions ModbusServer { get; set; } = new();
}

/// <summary>报文监视参数。</summary>
public sealed class FramesPageOptions
{
  /// <summary>报文显示模式：hex 或 text。</summary>
  public string DisplayMode { get; set; } = "hex";

  /// <summary>报文文本编码名。</summary>
  public string DisplayEncoding { get; set; } = "UTF-8";
}

/// <summary>串口助手参数。</summary>
public sealed class SerialPageOptions
{
  /// <summary>输入模式：hex 或 text。</summary>
  public string InputMode { get; set; } = "hex";

  /// <summary>文本编码。</summary>
  public string Encoding { get; set; } = "UTF-8";

  /// <summary>行尾：none/cr/lf/crlf。</summary>
  public string LineEnding { get; set; } = "none";

  /// <summary>循环发送间隔（毫秒）。</summary>
  public int LoopIntervalMs { get; set; } = 1000;

  /// <summary>是否以连续文本流显示接收数据。</summary>
  public bool TextStreamView { get; set; }

  /// <summary>接收区显示模式：hex 或 text。</summary>
  public string DisplayMode { get; set; } = "hex";

  /// <summary>接收区文本编码名。</summary>
  public string DisplayEncoding { get; set; } = "UTF-8";

  /// <summary>发送历史。</summary>
  public List<string> SendHistory { get; set; } = [];

  /// <summary>快捷发送片段。</summary>
  public List<SerialSnippet> Snippets { get; set; } = [];
}

/// <summary>快捷发送片段。</summary>
public sealed class SerialSnippet
{
  /// <summary>名称。</summary>
  public string Name { get; set; } = "";

  /// <summary>内容。</summary>
  public string Content { get; set; } = "";

  /// <summary>内容是否为十六进制。</summary>
  public bool IsHex { get; set; }
}

/// <summary>Modbus 客户端参数。</summary>
public sealed class ModbusPageOptions
{
  /// <summary>站号。</summary>
  public int StationId { get; set; } = 1;

  /// <summary>字节序。</summary>
  public string ByteOrder { get; set; } = "ABCD";

  /// <summary>网络连接是否使用 RTU 帧（串口服务器透传）。</summary>
  public bool RtuFraming { get; set; }

  /// <summary>单次请求超时（毫秒）；与通道的读/写超时相互独立。</summary>
  public int RequestTimeoutMs { get; set; } = 2000;

  /// <summary>上次选中的程序标识；程序内容存在程序目录的 .flow 文件里。</summary>
  public Guid? LastProgramId { get; set; }

  /// <summary>进制。</summary>
  public string NumberBase { get; set; } = "dec";

  /// <summary>读写请求参数。</summary>
  public ModbusRequestOptions Request { get; set; } = new();

  /// <summary>轮询参数。</summary>
  public ModbusPollOptions Poll { get; set; } = new();
}

/// <summary>Modbus 请求参数。</summary>
public sealed class ModbusRequestOptions
{
  /// <summary>读功能码。</summary>
  public int ReadFunction { get; set; } = 3;

  /// <summary>写功能码。</summary>
  public int WriteFunction { get; set; } = 16;

  /// <summary>起始地址。</summary>
  public int Address { get; set; } = 1;

  /// <summary>数量。</summary>
  public int Quantity { get; set; } = 1;

  /// <summary>值类型。</summary>
  public string ValueType { get; set; } = "UInt16";

  /// <summary>写入值。</summary>
  public string Value { get; set; } = "0";
}

/// <summary>Modbus 轮询参数。</summary>
public sealed class ModbusPollOptions
{
  /// <summary>是否启用。</summary>
  public bool Enabled { get; set; }

  /// <summary>周期（毫秒）。</summary>
  public int IntervalMs { get; set; } = 1000;
}

/// <summary>Modbus 服务端参数；字段从旧 Infrastructure.AppSettings.ModbusServerSettings 移植。</summary>
public sealed class ModbusServerPageOptions
{
  /// <summary>协议：RTU / TCP。</summary>
  public string Protocol { get; set; } = "Tcp";

  /// <summary>链路类型：TcpListener / TcpClient / Serial / Udp。</summary>
  public string LinkType { get; set; } = "TcpListener";

  /// <summary>串口名。</summary>
  public string PortName { get; set; } = string.Empty;

  /// <summary>波特率。</summary>
  public int BaudRate { get; set; } = 9600;

  /// <summary>数据位。</summary>
  public int DataBits { get; set; } = 8;

  /// <summary>校验位。</summary>
  public string Parity { get; set; } = "None";

  /// <summary>停止位。</summary>
  public string StopBits { get; set; } = "1";

  /// <summary>流控。</summary>
  public string Handshake { get; set; } = "None";

  /// <summary>监听地址。</summary>
  public string LocalIp { get; set; } = "127.0.0.1";

  /// <summary>监听端口。</summary>
  public ushort LocalPort { get; set; } = 502;

  /// <summary>远端地址（客户端链路）。</summary>
  public string TargetIp { get; set; } = "127.0.0.1";

  /// <summary>远端端口（客户端链路）。</summary>
  public ushort TargetPort { get; set; } = 502;

  /// <summary>从站站号列表。</summary>
  public List<byte> StationIds { get; set; } = [1];

  /// <summary>数据区绑定表。</summary>
  public List<ModbusServerBindingSettings> Bindings { get; set; } = [];
}

/// <summary>数据区绑定的持久化形态。</summary>
public sealed class ModbusServerBindingSettings
{
  /// <summary>区域：HoldingRegister / InputRegister / Coil / DiscreteInput。</summary>
  public string AreaType { get; set; } = "HoldingRegister";

  /// <summary>起始地址。</summary>
  public int Address { get; set; }

  /// <summary>值类型。</summary>
  public string ValueType { get; set; } = "UShort";

  /// <summary>字节序。</summary>
  public string Endian { get; set; } = "ABCD";

  /// <summary>预置值。</summary>
  public string PresetValue { get; set; } = "0";
}
