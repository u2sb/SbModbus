using System.Net;

using Microsoft.Extensions.Logging;

using SbModbus.TcpStream;
using SbModbus.Transports;

namespace SbModbus.Tool.Bridges;

/// <summary>服务端桥接端点：TCP/UDP 监听，按会话收发；发送时广播全部会话。</summary>
internal sealed class ServerBridgeEndpoint : IBridgeEndpoint
{
  private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(3);

  private readonly BridgeEndpointProfile _profile;

  private readonly ILogger _logger;

  private readonly Lock _sync = new();

  private readonly Dictionary<Guid, ITransport> _sessions = [];

  private TcpSessionServer? _tcp;

  private UdpSessionServer? _udp;

  private int _disposed;

  /// <summary>创建服务端端点。</summary>
  /// <param name="profile">端点定义。</param>
  /// <param name="logger">日志。</param>
  public ServerBridgeEndpoint(BridgeEndpointProfile profile, ILogger logger)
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
  public bool IsOpen => _tcp?.IsListening == true || _udp?.IsListening == true;

  /// <inheritdoc />
  public bool HasTargets
  {
    get
    {
      lock (_sync)
      {
        return _sessions.Count > 0;
      }
    }
  }

  /// <inheritdoc />
  public IReadOnlyList<BridgeSessionInfo> Sessions
  {
    get
    {
      lock (_sync)
      {
        return _sessions.Select(pair => new BridgeSessionInfo(pair.Key, RemoteOf(pair.Value))).ToArray();
      }
    }
  }

  /// <inheritdoc />
  public event EventHandler<BridgeDataEventArgs>? DataReceived;

  /// <inheritdoc />
  public event EventHandler<string>? Faulted
  {
    // 服务端监听失败在启动时直接抛出；会话断开不算端点故障，因此这里不派发。
    add { }
    remove { }
  }

  /// <inheritdoc />
  public async Task StartAsync(CancellationToken ct)
  {
    var address = IPAddress.Parse(_profile.BindAddress);
    var port = checked((ushort)_profile.ServerPort);

    if (_profile.Kind == BridgeEndpointKind.TcpServer)
    {
      _tcp = new TcpSessionServer(address, port, new TcpSessionServerOptions
      {
        WriteTimeoutMs = Math.Max(0, _profile.WriteTimeoutMs)
      });
      _tcp.OnSessionConnected += OnSessionConnected;
      _tcp.OnSessionDisconnected += OnSessionDisconnected;
      await _tcp.StartAsync(ct).ConfigureAwait(false);
    }
    else
    {
      _udp = new UdpSessionServer(address, port, new UdpSessionServerOptions
      {
        WriteTimeoutMs = Math.Max(0, _profile.WriteTimeoutMs)
      });
      _udp.OnSessionConnected += OnSessionConnected;
      _udp.OnSessionDisconnected += OnSessionDisconnected;
      await _udp.StartAsync(ct).ConfigureAwait(false);
    }

    _logger.LogInformation("桥接服务端已监听：{Endpoint}（{Summary}）", _profile.Name, _profile.Summary);
  }

  /// <inheritdoc />
  public async ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
  {
    ITransport[] targets;
    lock (_sync)
    {
      targets = _sessions.Values.ToArray();
    }

    foreach (var target in targets)
    {
      try
      {
        using var locked = await target.LockAsync(ct).ConfigureAwait(false);
        await locked.WriteAsync(data, ct).ConfigureAwait(false);
      }
      catch (Exception ex) when (ex is not OperationCanceledException)
      {
        // 单个会话写失败不影响其余会话；会话自身会因断开被移除。
        _logger.LogDebug(ex, "桥接服务端会话写入失败：{Endpoint}", _profile.Name);
      }
    }
  }

  /// <inheritdoc />
  public async ValueTask DisposeAsync()
  {
    if (Interlocked.Exchange(ref _disposed, 1) != 0)
    {
      return;
    }

    if (_tcp is { } tcp)
    {
      _tcp = null;
      tcp.OnSessionConnected -= OnSessionConnected;
      tcp.OnSessionDisconnected -= OnSessionDisconnected;

      try
      {
        await tcp.StopAsync().AsTask().WaitAsync(StopTimeout).ConfigureAwait(false);
      }
      catch (Exception ex)
      {
        _logger.LogDebug(ex, "停止桥接 TCP 服务端失败。");
      }

      tcp.Dispose();
    }

    if (_udp is { } udp)
    {
      _udp = null;
      udp.OnSessionConnected -= OnSessionConnected;
      udp.OnSessionDisconnected -= OnSessionDisconnected;

      try
      {
        await udp.StopAsync().AsTask().WaitAsync(StopTimeout).ConfigureAwait(false);
      }
      catch (Exception ex)
      {
        _logger.LogDebug(ex, "停止桥接 UDP 服务端失败。");
      }

      udp.Dispose();
    }

    lock (_sync)
    {
      foreach (var transport in _sessions.Values)
      {
        transport.OnDataReceived -= OnSessionDataReceived;
      }

      _sessions.Clear();
    }
  }

  private void OnSessionConnected(ITransport transport)
  {
    var id = SessionIdOf(transport);
    if (id == Guid.Empty)
    {
      return;
    }

    transport.OnDataReceived += OnSessionDataReceived;
    lock (_sync)
    {
      _sessions[id] = transport;
    }
  }

  private void OnSessionDisconnected(ITransport transport)
  {
    var id = SessionIdOf(transport);
    if (id == Guid.Empty)
    {
      return;
    }

    transport.OnDataReceived -= OnSessionDataReceived;
    lock (_sync)
    {
      _sessions.Remove(id);
    }
  }

  private void OnSessionDataReceived(ITransport sender, DataReceivedEventArgs e)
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
      SessionIdOf(sender),
      e.RemoteEndPoint?.ToString() ?? RemoteOf(sender),
      e.IsDatagram));
  }

  private static Guid SessionIdOf(ITransport transport) => transport switch
  {
    TcpSessionTransport tcp => tcp.SessionId,
    UdpSessionTransport udp => udp.SessionId,
    _ => Guid.Empty
  };

  private static string RemoteOf(ITransport transport) => transport switch
  {
    TcpSessionTransport tcp => tcp.RemoteEndPoint?.ToString() ?? "TCP",
    UdpSessionTransport udp => udp.RemoteEndPoint?.ToString() ?? "UDP",
    _ => "会话"
  };
}
