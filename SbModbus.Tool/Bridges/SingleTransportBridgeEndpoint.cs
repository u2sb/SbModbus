using Microsoft.Extensions.Logging;
using SbModbus.PipeStream;
using SbModbus.Tool.Connections;
using SbModbus.Transports;

namespace SbModbus.Tool.Bridges;

/// <summary>单连接桥接端点：串口、TCP 客户端、UDP 客户端、命名管道客户端或服务端。</summary>
internal sealed class SingleTransportBridgeEndpoint : IBridgeEndpoint
{
  private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(2);

  private readonly BridgeEndpointProfile _profile;

  private readonly ILogger _logger;

  private ITransport? _transport;

  private bool _started;

  private int _disposed;

  /// <summary>创建端点。</summary>
  /// <param name="profile">端点定义。</param>
  /// <param name="logger">日志。</param>
  public SingleTransportBridgeEndpoint(BridgeEndpointProfile profile, ILogger logger)
  {
    _profile = profile;
    _logger = logger;
  }

  /// <inheritdoc />
  public Guid ProfileId => _profile.Id;

  /// <inheritdoc />
  public string Name => _profile.Name;

  /// <inheritdoc />
  public BridgeEndpointKind Kind => _profile.Kind;

  /// <inheritdoc />
  public bool IsOpen => _transport is { IsConnected: true };

  /// <inheritdoc />
  public bool HasTargets => IsOpen;

  /// <inheritdoc />
  public IReadOnlyList<BridgeSessionInfo> Sessions => [];

  /// <inheritdoc />
  public event EventHandler<BridgeDataEventArgs>? DataReceived;

  /// <inheritdoc />
  public event EventHandler<string>? Faulted;

  /// <inheritdoc />
  public async Task StartAsync(CancellationToken ct)
  {
    var transport = _profile.Kind == BridgeEndpointKind.PipeServer
      ? new NamedPipeServerTransport
      {
        PipeName = NormalizePipeName(_profile.PipeName),
        MaxServerInstances = 1
      }
      : TransportFactory.Create(CreateConfig(_profile));

    if (transport is BaseTransport baseTransport && _profile.Kind != BridgeEndpointKind.PipeServer)
    {
      // 管道服务端由上面直接构造，TransportFactory 已负责 Init 的传输不再重复初始化。
      baseTransport.Init();
    }
    else if (transport is NamedPipeServerTransport pipeServer)
    {
      pipeServer.Init();
    }

    transport.OnDataReceived += OnDataReceived;
    transport.OnStateChanged += OnStateChanged;
    _transport = transport;

    var connected = await transport.ConnectAsync(ct).ConfigureAwait(false);
    if (!connected && !transport.IsConnected)
    {
      throw new IOException($"端点 {_profile.Name} 连接失败：{_profile.Summary}。");
    }

    _started = true;
    _logger.LogInformation("桥接端点已打开：{Endpoint}（{Summary}）", _profile.Name, _profile.Summary);
  }

  /// <inheritdoc />
  public async ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
  {
    var transport = _transport ?? throw new InvalidOperationException("端点尚未启动。");
    if (!transport.IsConnected)
    {
      throw new IOException("端点未连接。");
    }

    using var locked = await transport.LockAsync(ct).ConfigureAwait(false);
    await locked.WriteAsync(data, ct).ConfigureAwait(false);
  }

  /// <inheritdoc />
  public async ValueTask DisposeAsync()
  {
    if (Interlocked.Exchange(ref _disposed, 1) != 0)
    {
      return;
    }

    var transport = _transport;
    _transport = null;
    _started = false;

    if (transport is null)
    {
      return;
    }

    transport.OnDataReceived -= OnDataReceived;
    transport.OnStateChanged -= OnStateChanged;

    try
    {
      await transport.DisconnectAsync().AsTask().WaitAsync(StopTimeout).ConfigureAwait(false);
    }
    catch (Exception ex) when (ex is not ObjectDisposedException)
    {
      // 断开失败不影响释放，只留痕。
      _logger.LogDebug(ex, "释放桥接端点时断开失败：{Endpoint}", _profile.Name);
    }

    transport.Dispose();
  }

  private void OnDataReceived(ITransport sender, DataReceivedEventArgs e)
  {
    var data = e.Data;
    if (data.IsEmpty)
    {
      return;
    }

    var buffer = new byte[data.Length];
    data.First.Span.CopyTo(buffer);
    if (!data.Second.IsEmpty)
    {
      data.Second.Span.CopyTo(buffer.AsSpan(data.First.Length));
    }

    DataReceived?.Invoke(this, new BridgeDataEventArgs(
      buffer,
      null,
      e.RemoteEndPoint?.ToString() ?? _profile.Summary,
      e.IsDatagram));
  }

  private void OnStateChanged(ITransport sender, TransportState state)
  {
    if (!_started || state is not TransportState.Disconnected)
    {
      return;
    }

    Faulted?.Invoke(this, "端点连接已断开。");
  }

  private static Connections.TransportConfig CreateConfig(BridgeEndpointProfile profile)
  {
    var readTimeout = Math.Max(0, profile.ReadTimeoutMs);
    var writeTimeout = Math.Max(0, profile.WriteTimeoutMs);

    return profile.Kind switch
    {
      BridgeEndpointKind.Serial => new SerialPortConfig
      {
        PortName = profile.PortName,
        BaudRate = profile.BaudRate,
        Parity = profile.Parity,
        DataBits = profile.DataBits,
        StopBits = profile.StopBits,
        Handshake = profile.Handshake,
        ReadTimeout = readTimeout,
        WriteTimeout = writeTimeout
      },
      BridgeEndpointKind.TcpClient => new TcpConfig
      {
        Host = profile.Host,
        Port = checked((ushort)profile.Port),
        ReadTimeout = readTimeout,
        WriteTimeout = writeTimeout
      },
      BridgeEndpointKind.UdpClient => new UdpConfig
      {
        Host = profile.Host,
        Port = checked((ushort)profile.Port),
        ReadTimeout = readTimeout,
        WriteTimeout = writeTimeout
      },
      BridgeEndpointKind.PipeClient => new NamedPipeConfig
      {
        PipeName = NormalizePipeName(profile.PipeName),
        ServerName = ".",
        ConnectTimeoutMs = Math.Max(1000, readTimeout),
        ReadTimeout = readTimeout,
        WriteTimeout = writeTimeout
      },
      _ => throw new NotSupportedException($"不支持的桥接端点类型：{profile.Kind}")
    };
  }

  private static string NormalizePipeName(string name)
  {
    const string prefix = @"\\.\pipe\";
    var value = name.Trim();
    return value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
      ? value[prefix.Length..]
      : value;
  }
}
