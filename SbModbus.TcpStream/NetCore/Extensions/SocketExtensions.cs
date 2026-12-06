using System.Net.Sockets;

using SbModbus.Compatibility;

namespace SbModbus.TcpStream.NetCore.Extensions;

internal static class SocketExtensions
{
  /// <summary>设置 TCP KeepAlive 参数</summary>
  internal static void ConfigureKeepAlive(this Socket socket, int interval, int time, int probes)
  {
    socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
#if NETSTANDARD2_0 || NETSTANDARD2_1 || NET462_OR_GREATER
    // 旧 TFM 使用原始字节方式设置 TCP KeepAlive（ns2.0/ns2.1 无 TcpKeepAlive* 选项名）
    var keepAliveValues = new byte[12];
    BitConverter.GetBytes(1).CopyTo(keepAliveValues, 0); // on
    BitConverter.GetBytes((uint)time * 1000).CopyTo(keepAliveValues, 4); // time ms
    BitConverter.GetBytes((uint)interval * 1000).CopyTo(keepAliveValues, 8); // interval ms
    socket.IOControl(IOControlCode.KeepAliveValues, keepAliveValues, null);
#else
    socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, interval);
    socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, time);
    socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, probes);
#endif
  }

  /// <summary>通过 Poll 检查连接状态，不枚举系统 TCP 表</summary>
  internal static bool IsReallyConnected(this Socket? socket)
  {
    if (socket is null)
    {
      return false;
    }

    try
    {
      return !(socket.Poll(0, SelectMode.SelectRead) && socket.Available == 0) && socket.Connected;
    }
    catch (SocketException)
    {
      return false;
    }
    catch (ObjectDisposedException)
    {
      return false;
    }
  }
}
