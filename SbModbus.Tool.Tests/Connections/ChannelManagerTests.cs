using System.Net;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using SbModbus.Protocol.Modbus.ModbusServer;
using SbModbus.Tool.Configuration;
using SbModbus.Tool.Connections;
using SbModbus.Tool.Frames;
using SbModbus.Tool.Tests.TestSupport;
using SbModbus.TcpStream;
using SbModbus.Transports;

using static SbModbus.Tool.Tests.Connections.ConnectionTestSupport;

namespace SbModbus.Tool.Tests.Connections;

/// <summary>ChannelManager 的打开、关闭、故障与协议切换测试（网络全部走回环临时监听）。</summary>
public sealed class ChannelManagerTests
{
  /// <summary>Raw TCP 通道打开后状态为 Open：对端收到 SendAsync 的字节，对端回包以 RX 帧进入总线。</summary>
  [Fact]
  public async Task OpenRawTcpChannel_ExchangesBytesWithPeerAndPublishesRxFrame()
  {
    using var temp = new TempDirectory();
    using var fileSystem = CreateFileSystem(temp.FullPath);
    await using var peer = await StartPeerServerAsync();
    var profile = new ChannelProfile
    {
      Name = "Raw TCP",
      Protocol = ChannelProtocol.Raw,
      AutoReconnect = false,
      Transport = new TcpConfig { Host = "127.0.0.1", Port = peer.Port }
    };
    var frameBus = CreateFrameBus();
    var subscription = frameBus.Subscribe("channel-manager-tests", 256);
    await using var manager = CreateManager(CreateSettings(fileSystem, profile), frameBus);

    await manager.OpenAsync(profile.Id, TestContext.Current.CancellationToken);

    Assert.Equal(ChannelState.Open, manager.GetState(profile.Id));
    var raw = manager.GetRaw(profile.Id);
    Assert.NotNull(raw);

    var payload = new byte[] { 0x01, 0x02, 0x03 };
    await raw.SendAsync(payload, TestContext.Current.CancellationToken);

    var session = await peer.WaitForSessionAsync();
    Assert.Equal(payload, await ReadFromTransportAsync(session, payload.Length));

    var reply = new byte[] { 0x41, 0x42 };
    await SendFromTransportAsync(session, reply);

    var frame = await ReadFrameAsync(subscription,
      record => record.Direction == FrameDirection.Rx && record.Length == reply.Length);
    Assert.Equal(reply, ReadPayload(frameBus, frame));
  }

  /// <summary>关闭通道后状态回到 Closed，GetRaw 返回 null。</summary>
  [Fact]
  public async Task CloseChannel_StateClosedAndRawSessionGone()
  {
    using var temp = new TempDirectory();
    using var fileSystem = CreateFileSystem(temp.FullPath);
    await using var peer = await StartPeerServerAsync();
    var profile = new ChannelProfile
    {
      Name = "Raw TCP",
      Protocol = ChannelProtocol.Raw,
      AutoReconnect = false,
      Transport = new TcpConfig { Host = "127.0.0.1", Port = peer.Port }
    };
    var frameBus = CreateFrameBus();
    await using var manager = CreateManager(CreateSettings(fileSystem, profile), frameBus);

    await manager.OpenAsync(profile.Id, TestContext.Current.CancellationToken);
    Assert.Equal(ChannelState.Open, manager.GetState(profile.Id));

    await manager.CloseAsync(profile.Id, TestContext.Current.CancellationToken);

    Assert.Equal(ChannelState.Closed, manager.GetState(profile.Id));
    Assert.Null(manager.GetRaw(profile.Id));
    Assert.Null(manager.GetProtocol(profile.Id));
  }

  /// <summary>连不上的 TCP：状态 Faulted、带原因说明，总线收到一条 INFO 帧。</summary>
  [Fact]
  public async Task TcpConnectFailure_BecomesFaultedAndPublishesInfoFrame()
  {
    using var temp = new TempDirectory();
    using var fileSystem = CreateFileSystem(temp.FullPath);
    var profile = new ChannelProfile
    {
      Name = "Raw TCP",
      Protocol = ChannelProtocol.Raw,
      AutoReconnect = false,
      Transport = new TcpConfig { Host = "127.0.0.1", Port = GetFreePort() }
    };
    var frameBus = CreateFrameBus();
    var subscription = frameBus.Subscribe("channel-manager-tests", 256);
    await using var manager = CreateManager(CreateSettings(fileSystem, profile), frameBus);

    await manager.OpenAsync(profile.Id, TestContext.Current.CancellationToken);

    Assert.Equal(ChannelState.Faulted, manager.GetState(profile.Id));
    Assert.False(string.IsNullOrEmpty(manager.GetMessage(profile.Id)));
    Assert.Null(manager.GetRaw(profile.Id));

    var info = await ReadFrameAsync(subscription, record => record.Direction == FrameDirection.Info);
    Assert.Contains("TCP", Encoding.UTF8.GetString(ReadPayload(frameBus, info)));
  }

  /// <summary>同一通道先 Raw 后 ModbusTcpMaster：仍为 Open，GetModbusMaster 非空且 GetRaw 变空。</summary>
  [Fact]
  public async Task ReopenWithModbusTcpMaster_StillOpenAndExposesMasterSession()
  {
    using var temp = new TempDirectory();
    using var fileSystem = CreateFileSystem(temp.FullPath);
    await using var server = await StartModbusServerAsync([0x12, 0x34]);
    var profile = new ChannelProfile
    {
      Name = "Modbus TCP",
      Protocol = ChannelProtocol.Raw,
      AutoReconnect = false,
      Transport = new TcpConfig { Host = "127.0.0.1", Port = server.Port }
    };
    var frameBus = CreateFrameBus();
    await using var manager = CreateManager(CreateSettings(fileSystem, profile), frameBus);

    await manager.OpenAsync(profile.Id, TestContext.Current.CancellationToken);
    Assert.Equal(ChannelState.Open, manager.GetState(profile.Id));
    Assert.NotNull(manager.GetRaw(profile.Id));

    await manager.OpenAsync(profile.Id, ChannelProtocol.ModbusTcpMaster, TestContext.Current.CancellationToken);

    Assert.Equal(ChannelState.Open, manager.GetState(profile.Id));
    Assert.Equal(ChannelProtocol.ModbusTcpMaster, manager.GetProtocol(profile.Id));
    Assert.Null(manager.GetRaw(profile.Id));
    Assert.NotNull(manager.GetModbusMaster(profile.Id));
  }

  /// <summary>ModbusTcpMaster 会话经 FC03 读回从站保持寄存器预置值。</summary>
  [Fact]
  public async Task ModbusTcpMasterSession_ReadsHoldingRegistersFromLoopbackSlave()
  {
    using var temp = new TempDirectory();
    using var fileSystem = CreateFileSystem(temp.FullPath);
    await using var server = await StartModbusServerAsync([0x12, 0x34]);
    var profile = new ChannelProfile
    {
      Name = "Modbus TCP",
      Protocol = ChannelProtocol.ModbusTcpMaster,
      AutoReconnect = false,
      Transport = new TcpConfig { Host = "127.0.0.1", Port = server.Port }
    };
    var frameBus = CreateFrameBus();
    await using var manager = CreateManager(CreateSettings(fileSystem, profile), frameBus);

    await manager.OpenAsync(profile.Id, ChannelProtocol.ModbusTcpMaster, TestContext.Current.CancellationToken);
    Assert.Equal(ChannelState.Open, manager.GetState(profile.Id));

    var session = manager.GetModbusMaster(profile.Id);
    Assert.NotNull(session);

    var values = await session.ReadRegistersAsync(1, 0, 1, inputRegisters: false, TestContext.Current.CancellationToken);

    Assert.Equal([0x1234], values);
  }

  /// <summary>创建通道管理器（依赖直接 new，不依赖容器注册）。</summary>
  /// <param name="settings">配置服务。</param>
  /// <param name="frameBus">帧总线。</param>
  /// <returns>通道管理器。</returns>
  private static ChannelManager CreateManager(SettingsService settings, FrameBus frameBus) =>
    new(settings, frameBus, new FrameChannelNames(), new FrameKeyAllocator(),
      NullLogger<ChannelManager>.Instance);

  /// <summary>启动回环 TCP 对端服务器，端口 0 由内核分配。</summary>
  /// <returns>对端夹具。</returns>
  private static async Task<PeerServerFixture> StartPeerServerAsync()
  {
    var peer = new PeerServerFixture();
    await peer.StartAsync();
    return peer;
  }

  /// <summary>启动回环 Modbus TCP 从站：保持寄存器 0 预置原始大端字节。</summary>
  /// <param name="register0">寄存器 0 的原始字节（线路序）。</param>
  /// <returns>从站夹具。</returns>
  private static async Task<ModbusServerFixture> StartModbusServerAsync(byte[] register0)
  {
    var transportServer = new TcpTransportServer(IPAddress.Loopback, 0);
    await transportServer.StartAsync();
    var port = (ushort)transportServer.LocalEndPoint!.Port;

    var server = new ModbusTcpServer();
    using (var locked = server.HoldingRegisters.Lock())
    {
      register0.CopyTo(locked.Data);
    }

    await server.StartAsync(transportServer);
    return new ModbusServerFixture(transportServer, server, port);
  }

  /// <summary>TCP 对端服务器夹具：记录第一个接入的会话。</summary>
  private sealed class PeerServerFixture : IAsyncDisposable
  {
    private readonly TcpSessionServer _server;

    private ITransport? _session;

    /// <summary>创建夹具（监听回环端口 0）。</summary>
    public PeerServerFixture()
    {
      _server = new TcpSessionServer(IPAddress.Loopback, 0);
      _server.OnSessionConnected += transport => Volatile.Write(ref _session, transport);
    }

    /// <summary>监听端口（启动后有效）。</summary>
    public ushort Port { get; private set; }

    /// <summary>启动监听。</summary>
    /// <returns>启动任务。</returns>
    public async Task StartAsync()
    {
      await _server.StartAsync();
      Port = (ushort)_server.ListenEndPoint!.Port;
    }

    /// <summary>等待第一个接入的会话。</summary>
    /// <returns>会话传输。</returns>
    public async Task<ITransport> WaitForSessionAsync()
    {
      await WaitForAsync(() => Volatile.Read(ref _session) is not null);
      return _session!;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
      await _server.StopAsync();
      _server.Dispose();
    }
  }

  /// <summary>回环 Modbus TCP 从站夹具。</summary>
  /// <param name="TransportServer">传输层服务器。</param>
  /// <param name="Server">Modbus 从站。</param>
  /// <param name="Port">监听端口。</param>
  private sealed record ModbusServerFixture(TcpTransportServer TransportServer, ModbusTcpServer Server, ushort Port)
    : IAsyncDisposable
  {
    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
      await Server.StopAsync();
      Server.Dispose();
      await TransportServer.StopAsync();
      TransportServer.Dispose();
    }
  }
}
