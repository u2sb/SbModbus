using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

using SbModbus.Compatibility;

namespace SbModbus.TcpStream.NetCore;

/// <summary>监听/客户端 socket 的绑定辅助：统一复用地址策略、端口占用错误翻译、失败回滚。</summary>
/// <remarks>端口占用判据以 <see cref="Socket.Bind" /> 抛出的 <see cref="SocketError.AddressAlreadyInUse" /> 为唯一权威：枚举监听表的预检查存在 TOCTOU（检查到绑定之间可能被抢占），只能用于生成提示，不能用来放行。
/// 地址复用：Windows 上 <c>SO_REUSEADDR</c> 允许两个进程绑定同一端口（静默抢占，连接去向不可预期），监听端必须关闭；*nix 上它只解决 TIME_WAIT（两个 LISTEN 仍需 <c>SO_REUSEPORT</c>），保留可让服务重启更快。</remarks>
internal static class SocketBinder
{
  private static readonly bool IsWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

  /// <summary>创建、绑定并开始监听 TCP socket（失败自动释放并翻译端口占用异常）。</summary>
  internal static Socket BindTcpListener(IPEndPoint endPoint, int backlog)
  {
    var socket = new Socket(endPoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
    try
    {
      ApplyReuseAddress(socket);
      socket.Bind(endPoint);
      socket.Listen(backlog);
      return socket;
    }
    catch (SocketException ex)
    {
      socket.Dispose();
      throw Translate(ex, endPoint, "TCP");
    }
    catch
    {
      socket.Dispose();
      throw;
    }
  }

  /// <summary>创建并绑定 UDP socket（失败自动释放并翻译端口占用异常）。</summary>
  /// <remarks>UDP 不设置 <c>SO_REUSEADDR</c>：UDP 没有 TIME_WAIT，复用端口只会让同端口的多份绑定把单播报文静默分流。</remarks>
  internal static Socket BindUdp(IPEndPoint endPoint)
  {
    var socket = new Socket(endPoint.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
    try
    {
      socket.Bind(endPoint);
      return socket;
    }
    catch (SocketException ex)
    {
      socket.Dispose();
      throw Translate(ex, endPoint, "UDP");
    }
    catch
    {
      socket.Dispose();
      throw;
    }
  }

  /// <summary>创建以目标地址族为准的 UDP 客户端 socket，并绑定本地终结点。</summary>
  /// <param name="family">目标地址族（决定 socket 族与本地绑定地址的族）。</param>
  /// <param name="localEndPoint">本地绑定终结点，地址族必须与 <paramref name="family" /> 一致。</param>
  /// <remarks>IPv6 目标必须绑 <see cref="IPAddress.IPv6Any" />：在 AF_INET6 的 Dgram socket 上绑定 <see cref="IPAddress.Any" /> 会抛 <see cref="SocketException" />。同时开启 <see cref="Socket.DualMode" />，以便也能接收 IPv4 映射报文。</remarks>
  internal static Socket BindUdpClient(AddressFamily family, IPEndPoint localEndPoint)
  {
    if (localEndPoint.AddressFamily != family)
    {
      throw new ArgumentException(
        $"本地终结点地址族（{localEndPoint.AddressFamily}）必须与目标地址族（{family}）一致。",
        nameof(localEndPoint));
    }

    var socket = new Socket(family, SocketType.Dgram, ProtocolType.Udp);
    try
    {
      if (family == AddressFamily.InterNetworkV6)
      {
        socket.DualMode = true;
      }

      socket.Bind(localEndPoint);
      return socket;
    }
    catch (SocketException ex)
    {
      socket.Dispose();
      throw Translate(ex, localEndPoint, "UDP");
    }
    catch
    {
      socket.Dispose();
      throw;
    }
  }

  /// <summary>UDP socket 通用配置。</summary>
  /// <remarks>Windows 上关闭 <c>SIO_UDP_CONNRESET</c>：ICMP 端口不可达不会让后续 Receive 抛 <c>ConnectionReset</c>（UDP 无连接语义）。<paramref name="receiveBufferSize" /> &gt; 0 时设置 <c>SO_RCVBUF</c>，0 表示使用系统默认值。</remarks>
  internal static void ConfigureUdp(Socket socket, int receiveBufferSize, ILogger? logger = null)
  {
    var log = logger ?? SbLogger.Instance.Logger;

    if (receiveBufferSize > 0)
    {
      try
      {
        socket.ReceiveBufferSize = receiveBufferSize;
      }
      catch (Exception ex)
      {
        log.ZLogDebug($"Set UDP ReceiveBufferSize({receiveBufferSize}) failed: {ex.Message}");
      }
    }

    if (!IsWindows)
    {
      return;
    }

    try
    {
      // SIO_UDP_CONNRESET = 0x9800000C；全 0 缓冲 = 关闭该行为
      socket.IOControl(unchecked((int)0x9800000C), new byte[4], null);
    }
    catch (Exception ex)
    {
      // 非管理员/旧系统可能不支持该 IOControl：保持默认行为即可
      log.ZLogDebug($"Disable SIO_UDP_CONNRESET failed: {ex.Message}");
    }
  }

  private static void ApplyReuseAddress(Socket socket)
  {
    if (!IsWindows)
    {
      socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
    }
  }

  private static Exception Translate(SocketException ex, IPEndPoint endPoint, string kind) =>
    ex.SocketErrorCode == SocketError.AddressAlreadyInUse
      ? new InvalidOperationException($"{kind} 端口 {endPoint.Port} 已被占用（{endPoint}）。", ex)
      : ex;
}
