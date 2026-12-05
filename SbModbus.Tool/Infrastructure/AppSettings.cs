using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SbModbus.Tool.Infrastructure;

/// <summary>数据区绑定的持久化形态。</summary>
public sealed class BindingSettings
{
  public string AreaType { get; set; } = "HoldingRegister";

  public int Address { get; set; }

  public string ValueType { get; set; } = "UShort";

  public string Endian { get; set; } = "ABCD";

  public string PresetValue { get; set; } = "0";
}

/// <summary>应用设置：随程序目录便携存储（settings/app.json）。</summary>
public sealed class AppSettings
{
  private const string SettingsFilePath = "settings/app.json";

  private static readonly JsonSerializerOptions JsonOptions = new()
  {
    WriteIndented = true,
    Converters = { new JsonStringEnumConverter() }
  };

  /// <summary>界面主题：Light / Dark / System。</summary>
  public string Theme { get; set; } = "Light";

  /// <summary>帧日志区最大行数。</summary>
  public int LogMaxLines { get; set; } = 200;

  public SerialAssistantSettings SerialAssistant { get; set; } = new();

  public ModbusClientSettings ModbusClient { get; set; } = new();

  public ModbusServerSettings ModbusServer { get; set; } = new();

  /// <summary>加载设置；文件不存在或损坏时返回默认值。</summary>
  public static AppSettings Load()
  {
    try
    {
      if (!File.Exists(SettingsFilePath))
      {
        return new AppSettings();
      }

      var json = File.ReadAllText(SettingsFilePath);
      return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
    }
    catch
    {
      // 配置损坏时回退默认值，不阻断启动
      return new AppSettings();
    }
  }

  /// <summary>保存设置；失败不抛出（磁盘只读等场景不影响运行）。</summary>
  public void Save()
  {
    try
    {
      Directory.CreateDirectory(Path.GetDirectoryName(SettingsFilePath)!);
      File.WriteAllText(SettingsFilePath, JsonSerializer.Serialize(this, JsonOptions));
    }
    catch
    {
      // 忽略保存失败
    }
  }
}

/// <summary>串口助手页设置。</summary>
public sealed class SerialAssistantSettings
{
  public string LinkType { get; set; } = "SerialPort";

  public string PortName { get; set; } = string.Empty;

  public int BaudRate { get; set; } = 9600;

  public int DataBits { get; set; } = 8;

  public string Parity { get; set; } = "None";

  public string StopBits { get; set; } = "1";

  public string Handshake { get; set; } = "None";

  public string TargetIp { get; set; } = "127.0.0.1";

  public ushort TargetPort { get; set; } = 13567;

  public string LocalIp { get; set; } = "0.0.0.0";

  public ushort LocalPort { get; set; } = 13567;
}

/// <summary>Modbus 客户端页设置。</summary>
public sealed class ModbusClientSettings
{
  public string LinkType { get; set; } = "Tcp";

  public string PortName { get; set; } = string.Empty;

  public int BaudRate { get; set; } = 9600;

  public int DataBits { get; set; } = 8;

  public string Parity { get; set; } = "None";

  public string StopBits { get; set; } = "1";

  public string Handshake { get; set; } = "None";

  public string TargetIp { get; set; } = "127.0.0.1";

  public ushort TargetPort { get; set; } = 502;

  public byte StationId { get; set; } = 1;

  public string ReadFunction { get; set; } = "ReadHoldingRegisters";

  public string WriteFunction { get; set; } = "WriteMultipleRegisters";

  public ushort Address { get; set; } = 0;

  public ushort Quantity { get; set; } = 10;

  public string ValueType { get; set; } = "UShort";

  public string Endian { get; set; } = "ABCD";

  public int PollIntervalMs { get; set; } = 1000;
}

/// <summary>Modbus 服务端页设置。</summary>
public sealed class ModbusServerSettings
{
  public string Protocol { get; set; } = "Tcp";

  public string LinkType { get; set; } = "TcpListener";

  public string PortName { get; set; } = string.Empty;

  public int BaudRate { get; set; } = 9600;

  public int DataBits { get; set; } = 8;

  public string Parity { get; set; } = "None";

  public string StopBits { get; set; } = "1";

  public string Handshake { get; set; } = "None";

  public string LocalIp { get; set; } = "0.0.0.0";

  public ushort LocalPort { get; set; } = 502;

  public string TargetIp { get; set; } = "127.0.0.1";

  public ushort TargetPort { get; set; } = 502;

  public List<byte> StationIds { get; set; } = [1];

  public List<BindingSettings> Bindings { get; set; } = [];
}
