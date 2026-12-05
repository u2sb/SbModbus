using System.Net;
using System.Net.Sockets;
using CommunityToolkit.Diagnostics;

using SbModbus.Compatibility;

namespace SbModbus.Transports.NetCore;

/// <summary>异步 TCP 服务端：监听端口，为每个接入连接创建 <see cref="TcpSession" />。</summary>
internal sealed class BestTcpServer : BestStreamServer
{
  private readonly IPEndPoint _bindEndPoint;

  internal BestTcpServer(IPEndPoint bindEndPoint, TcpServerOptions options)
    : base(options, $"BestTcpServer[{bindEndPoint}]")
  {
    Guard.IsNotNull(bindEndPoint);
    _bindEndPoint = bindEndPoint;
  }

  /// <inheritdoc />
  protected override Socket CreateAndBindListenSocket() =>
    SocketBinder.BindTcpListener(_bindEndPoint, Options.Backlog);
}
