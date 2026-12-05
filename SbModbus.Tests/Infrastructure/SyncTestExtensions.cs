using SbModbus.Transports;

namespace SbModbus.Tests;

/// <summary>
///   测试基座：把库里的异步入口同步化。
///   库内已删除同步重载，这里只服务既有用例，不要在产品代码里引用。
/// </summary>
internal static class SyncTestExtensions
{
  /// <summary>同步连接（转发 ConnectAsync）。</summary>
  public static bool Connect(this ITransport transport) =>
    transport.ConnectAsync().AsTask().GetAwaiter().GetResult();

  /// <summary>同步断开（转发 DisconnectAsync）。</summary>
  public static bool Disconnect(this ITransport transport)
  {
    transport.DisconnectAsync().AsTask().GetAwaiter().GetResult();
    return true;
  }

  /// <summary>同步重连（转发 ReconnectAsync）。</summary>
  public static bool Reconnect(this ITransport transport) =>
    transport.ReconnectAsync().AsTask().GetAwaiter().GetResult();

  /// <summary>同步启动服务端（转发 StartAsync）。</summary>
  public static void Start(this IModbusTransportServer server) =>
    server.StartAsync().AsTask().GetAwaiter().GetResult();

  /// <summary>同步停止服务端（转发 StopAsync）。</summary>
  public static void Stop(this IModbusTransportServer server) =>
    server.StopAsync().AsTask().GetAwaiter().GetResult();
}
