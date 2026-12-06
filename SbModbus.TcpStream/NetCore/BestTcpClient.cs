using System.Net;
using System.Net.Sockets;
using SbModbus.TcpStream.NetCore.Extensions;
using CommunityToolkit.Diagnostics;

using SbModbus.Compatibility;

namespace SbModbus.TcpStream.NetCore;

/// <summary>异步 TCP 客户端：连接、发送与自动接收；接收数据直接写入传输的 ring。</summary>
internal sealed class BestTcpClient : BestStreamClient
{
  private readonly string? _host;
  private readonly ushort _port;
  private IPEndPoint _remoteEndPoint;

  /// <summary>通过终结点创建客户端。</summary>
  internal BestTcpClient(IPEndPoint remoteEndPoint, TcpClientOptions options, IReceiveSink sink)
    : base(options, sink, $"BestTcpClient[{remoteEndPoint}]")
  {
    Guard.IsNotNull(remoteEndPoint);
    _remoteEndPoint = remoteEndPoint;
    _port = (ushort)remoteEndPoint.Port;
  }

  /// <summary>通过 IP 地址与端口创建客户端。</summary>
  internal BestTcpClient(IPAddress address, ushort port, TcpClientOptions options, IReceiveSink sink)
    : this(new IPEndPoint(address, port), options, sink)
  {
  }

  /// <summary>通过主机名创建客户端（首次连接时解析）。</summary>
  internal BestTcpClient(string host, ushort port, TcpClientOptions options, IReceiveSink sink)
    : base(options, sink, $"BestTcpClient[{host}:{port}]")
  {
    Guard.IsNotNullOrWhiteSpace(host);
    _host = host;
    _port = port;
    _remoteEndPoint = new IPEndPoint(IPAddress.None, port);
  }

  /// <inheritdoc />
  protected override string Target =>
    _host is not null ? $"{_host}:{_port}" : _remoteEndPoint.ToString();

  /// <inheritdoc />
  protected override Socket CreateSocket()
  {
    if (_host is not null)
    {
      // 主机名路径优先双栈；主机没有 IPv6 栈时直接用 IPv4，避免建一个永远连不上的 v6 socket。
      if (Socket.OSSupportsIPv6)
      {
        var dual = new Socket(AddressFamily.InterNetworkV6, SocketType.Stream, ProtocolType.Tcp);
        dual.DualMode = true;
        return dual;
      }

      return new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
    }

    return new Socket(_remoteEndPoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
  }

  /// <inheritdoc />
  protected override async ValueTask<Socket> ConnectSocketAsync(Socket socket, CancellationToken ct)
  {
    if (_host is null)
    {
      try
      {
        // 与主机名分支一致：连接前应用 NoDelay / KeepAlive（IP 直连曾漏配，导致 Nagle + 延迟 ACK）。
        ConfigureSocket(socket);
        await socket.ConnectAsync(_remoteEndPoint, ct).ConfigureAwait(false);
        CurrentSocket = socket;
        return socket;
      }
      catch
      {
        socket.Dispose();
        throw;
      }
    }

    // 主机名路径按解析顺序逐个回退；地址族不匹配时新建对应族 socket。
    socket.Dispose();
    var targets = await ResolveAsync(_host, _port, ct).ConfigureAwait(false);
    Exception? lastError = null;
    foreach (var target in targets)
    {
      ct.ThrowIfCancellationRequested();
      var candidate = new Socket(target.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
      try
      {
        ConfigureSocket(candidate);
        await candidate.ConnectAsync(target, ct).ConfigureAwait(false);
        _remoteEndPoint = target;
        CurrentSocket = candidate;
        return candidate;
      }
      catch (OperationCanceledException)
      {
        candidate.Dispose();
        throw;
      }
      catch (SocketException ex)
      {
        candidate.Dispose();
        lastError = ex;
      }
    }

    throw lastError ?? new SocketException((int)SocketError.HostNotFound);
  }

  /// <summary>最近一次成功连接使用的 socket（诊断 / 测试用；断开后可能已释放）。</summary>
  internal Socket? CurrentSocket { get; private set; }

  /// <inheritdoc />
  protected override void AfterConnected() => RemoteEndPoint = _remoteEndPoint;

  /// <summary>配置 TCP 选项（NoDelay、KeepAlive）。</summary>
  private void ConfigureSocket(Socket socket)
  {
    socket.NoDelay = Options.NoDelay;
    if (Options.KeepAlive)
    {
      socket.ConfigureKeepAlive(Options.KeepAliveInterval, Options.KeepAliveTime, Options.KeepAliveProbes);
    }
  }

  private static async Task<List<IPEndPoint>> ResolveAsync(string host, ushort port, CancellationToken ct)
  {
    if (IPAddress.TryParse(host, out var ip))
    {
      return [new IPEndPoint(ip, port)];
    }

#if NETSTANDARD2_0 || NETSTANDARD2_1 || NET462_OR_GREATER
    var entry = await NetStandardPolyfills.GetHostEntryAsync(host).ConfigureAwait(false);
#else
    var entry = await Dns.GetHostEntryAsync(host, ct).ConfigureAwait(false);
#endif

    var supportsV6 = Socket.OSSupportsIPv6;
    var endpoints = new List<IPEndPoint>(entry.AddressList.Length);
    foreach (var address in entry.AddressList)
    {
      if (!supportsV6 && address.AddressFamily == AddressFamily.InterNetworkV6)
      {
        continue;
      }

      endpoints.Add(new IPEndPoint(address, port));
    }

    if (endpoints.Count == 0)
    {
      throw new SocketException((int)SocketError.HostNotFound);
    }

    return endpoints;
  }
}
