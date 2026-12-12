using System.IO.Ports;
using SbModbus.Tool.Bridges;
using SbModbus.Tool.Configuration;
using SbModbus.Tool.Connections;
using SbModbus.Tool.Tests.TestSupport;
using Zio;
using Zio.FileSystems;

namespace SbModbus.Tool.Tests.Configuration;

/// <summary>SettingsService 的加载、迁移与持久化测试。</summary>
public sealed class SettingsServiceTests
{
  /// <summary>保存后重新加载，各区块内容一致。</summary>
  [Fact]
  public async Task SaveThenReload_RoundTripsContent()
  {
    using var temp = new TempDirectory();
    using var fileSystem = CreateFileSystem(temp.FullPath);
    var expected = BuildFullSettings();
    var service = new SettingsService(expected, fileSystem);

    await service.FlushAsync();
    Assert.True(fileSystem.FileExists(SettingsService.FilePath));

    var reloaded = SettingsService.Load(fileSystem);

    Assert.Equal(1, reloaded.Settings.SchemaVersion);
    Assert.Equal(ThemeMode.Dark, reloaded.Settings.Appearance.Theme);
    Assert.True(reloaded.Settings.Appearance.NavCollapsed);
    Assert.Equal("en-US", reloaded.Settings.Appearance.Language);
    Assert.Equal(1234, reloaded.Settings.ConnectionDefaults.ReadTimeoutMs);
    Assert.Equal(3, reloaded.Settings.Frames.RetentionDays);
    Assert.Equal("text", reloaded.Settings.Pages.Serial.InputMode);
    Assert.Equal(4, reloaded.Settings.Pages.Modbus.Request.ReadFunction);
    Assert.Equal("TcpListener", reloaded.Settings.Pages.ModbusServer.LinkType);
    Assert.Equal((ushort)1502, reloaded.Settings.Pages.ModbusServer.LocalPort);
    Assert.Equal([1, 3], reloaded.Settings.Pages.ModbusServer.StationIds);

    var binding = Assert.Single(reloaded.Settings.Pages.ModbusServer.Bindings);
    Assert.Equal("Coil", binding.AreaType);
    Assert.Equal(8, binding.Address);
    Assert.Equal("on", binding.PresetValue);

    var endpoint = Assert.Single(reloaded.Settings.BridgeEndpoints);
    Assert.Equal(BridgeEndpointKind.TcpServer, endpoint.Kind);
    Assert.Equal("0.0.0.0", endpoint.BindAddress);
    Assert.Equal(1900, endpoint.ServerPort);

    var bridge = Assert.Single(reloaded.Settings.Bridges);
    Assert.Equal("桥 1", bridge.Name);
    Assert.True(bridge.AutoStart);

    // 每种传输配置按值相等回环
    for (var i = 0; i < expected.Channels.Count; i++)
    {
      Assert.Equal(expected.Channels[i].Name, reloaded.Settings.Channels[i].Name);
      Assert.Equal(expected.Channels[i].Transport, reloaded.Settings.Channels[i].Transport);
    }

    // JSON 含多态鉴别器，证明派生类型经 $type 写盘
    var json = ReadAllText(fileSystem, SettingsService.FilePath);
    Assert.Contains("SerialPort", json);
    Assert.Contains("Tcp", json);
    Assert.Contains("Udp", json);
    Assert.Contains("Uds", json);
    Assert.Contains("NamedPipe", json);
  }

  /// <summary>加载旧 schema 文件：改名为 app.json.old，用默认值重建，通道有 3 个。</summary>
  [Fact]
  public void Load_WithLegacySchemaFile_RenamesAndRebuildsDefaults()
  {
    using var temp = new TempDirectory();
    using var fileSystem = CreateFileSystem(temp.FullPath);
    const string legacyJson = """
      {
        "Theme": "Dark",
        "LogMaxLines": 200,
        "Channels": []
      }
      """;
    WriteAllText(fileSystem, SettingsService.FilePath, legacyJson);

    var service = SettingsService.Load(fileSystem);

    Assert.True(fileSystem.FileExists(new UPath("/settings/app.json.old")));
    Assert.False(fileSystem.FileExists(SettingsService.FilePath));
    Assert.Equal(legacyJson, ReadAllText(fileSystem, new UPath("/settings/app.json.old")));
    Assert.Equal(1, service.Settings.SchemaVersion);
    Assert.Equal(3, service.Settings.Channels.Count);
    Assert.Equal("串口通道 1", service.Settings.Channels[0].Name);
    Assert.Equal(115200, Assert.IsType<SerialPortConfig>(service.Settings.Channels[0].Transport).BaudRate);
    Assert.True(service.NeedsInitialSave);
  }

  /// <summary>加载损坏文件：同样改名重建，得到默认值。</summary>
  [Fact]
  public void Load_WithCorruptFile_RenamesAndRebuildsDefaults()
  {
    using var temp = new TempDirectory();
    using var fileSystem = CreateFileSystem(temp.FullPath);
    WriteAllText(fileSystem, SettingsService.FilePath, "{ not json");

    var service = SettingsService.Load(fileSystem);

    Assert.True(fileSystem.FileExists(new UPath("/settings/app.json.old")));
    Assert.Equal(3, service.Settings.Channels.Count);
    Assert.True(service.NeedsInitialSave);
  }

  /// <summary>每种传输配置派生类型都能经配置文件回环（类型与属性值一致）。</summary>
  [Theory]
  [MemberData(nameof(TransportCases))]
  public async Task TransportConfig_RoundTripsThroughSettingsFile(TransportConfig config, string discriminator)
  {
    using var temp = new TempDirectory();
    using var fileSystem = CreateFileSystem(temp.FullPath);
    var settings = new AppSettings();
    settings.Channels =
    [
      new ChannelProfile { Name = "ch", Protocol = ChannelProtocol.Raw, Transport = config }
    ];
    var service = new SettingsService(settings, fileSystem);

    await service.FlushAsync();

    var json = ReadAllText(fileSystem, SettingsService.FilePath);
    Assert.Contains($"\"$type\": \"{discriminator}\"", json);

    var reloaded = SettingsService.Load(fileSystem);
    var profile = Assert.Single(reloaded.Settings.Channels);
    Assert.NotNull(profile.Transport);
    Assert.Equal(config.GetType(), profile.Transport.GetType());
    Assert.Equal(config, profile.Transport);
  }

  /// <summary>传输配置回环用例：配置实例与其 JSON 鉴别器。</summary>
  public static TheoryData<TransportConfig, string> TransportCases => new()
  {
    {
      new SerialPortConfig
      {
        PortName = "COM3",
        BaudRate = 115200,
        Parity = Parity.Even,
        DataBits = 7,
        StopBits = StopBits.Two,
        Handshake = Handshake.RequestToSend
      },
      "SerialPort"
    },
    { new TcpConfig { Host = "127.0.0.1", Port = 1502 }, "Tcp" },
    { new UdpConfig { Host = "127.0.0.1", Port = 1900 }, "Udp" },
    { new UdsConfig { SocketPath = "/tmp/sbmodbus.sock" }, "Uds" },
    {
      new NamedPipeConfig
      {
        PipeName = "sbmodbus-pipe",
        ServerName = "localhost",
        ConnectTimeoutMs = 1500,
        BufferSize = 8192
      },
      "NamedPipe"
    }
  };

  /// <summary>构造覆盖全部区块的配置。</summary>
  private static AppSettings BuildFullSettings()
  {
    var settings = new AppSettings();
    settings.Appearance.Theme = ThemeMode.Dark;
    settings.Appearance.NavCollapsed = true;
    settings.Appearance.Language = "en-US";
    settings.ConnectionDefaults.ReadTimeoutMs = 1234;
    settings.Frames.RetentionDays = 3;
    settings.Pages.Serial.InputMode = "text";
    settings.Pages.Modbus.Request.ReadFunction = 4;
    settings.Pages.ModbusServer.LinkType = "TcpListener";
    settings.Pages.ModbusServer.LocalPort = 1502;
    settings.Pages.ModbusServer.StationIds = [1, 3];
    settings.Pages.ModbusServer.Bindings =
    [
      new ModbusServerBindingSettings { AreaType = "Coil", Address = 8, PresetValue = "on" }
    ];
    settings.BridgeEndpoints =
    [
      new BridgeEndpointProfile { Kind = BridgeEndpointKind.TcpServer, BindAddress = "0.0.0.0", ServerPort = 1900 }
    ];
    settings.Bridges = [new BridgeProfile { Name = "桥 1", AutoStart = true }];
    settings.Channels =
    [
      new ChannelProfile
      {
        Name = "Raw 1",
        Protocol = ChannelProtocol.Raw,
        Transport = new SerialPortConfig { PortName = "COM2", BaudRate = 115200 }
      },
      new ChannelProfile
      {
        Name = "ModbusRtuMaster 1",
        Protocol = ChannelProtocol.ModbusRtuMaster,
        Transport = new SerialPortConfig { PortName = "COM3", BaudRate = 9600 }
      },
      new ChannelProfile
      {
        Name = "ModbusTcpMaster 1",
        Protocol = ChannelProtocol.ModbusTcpMaster,
        Transport = new TcpConfig { Host = "127.0.0.1", Port = 502 }
      },
      new ChannelProfile
      {
        Name = "Udp 1",
        Protocol = ChannelProtocol.Raw,
        Transport = new UdpConfig { Host = "127.0.0.1", Port = 1900 }
      },
      new ChannelProfile
      {
        Name = "Uds 1",
        Protocol = ChannelProtocol.Raw,
        Transport = new UdsConfig { SocketPath = "/tmp/sbmodbus.sock" }
      },
      new ChannelProfile
      {
        Name = "Pipe 1",
        Protocol = ChannelProtocol.Raw,
        Transport = new NamedPipeConfig { PipeName = "sbmodbus-pipe" }
      }
    ];
    return settings;
  }

  /// <summary>以临时目录为根的物理文件系统（等价 SbZio 的装配方式）。</summary>
  /// <param name="root">临时根目录。</param>
  private static IFileSystem CreateFileSystem(string root)
  {
    var physical = new PhysicalFileSystem();
    return new SubFileSystem(physical, physical.ConvertPathFromInternal(Path.GetFullPath(root)));
  }

  /// <summary>读取文件系统内的文本文件。</summary>
  private static string ReadAllText(IFileSystem fileSystem, UPath path)
  {
    using var stream = fileSystem.OpenFile(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    using var reader = new StreamReader(stream);
    return reader.ReadToEnd();
  }

  /// <summary>向文件系统写入文本文件（自动建父目录）。</summary>
  private static void WriteAllText(IFileSystem fileSystem, UPath path, string content)
  {
    fileSystem.CreateDirectory(path.GetDirectory());
    using var stream = fileSystem.OpenFile(path, FileMode.Create, FileAccess.Write);
    using var writer = new StreamWriter(stream);
    writer.Write(content);
  }
}
