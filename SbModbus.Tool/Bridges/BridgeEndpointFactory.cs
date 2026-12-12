using Microsoft.Extensions.Logging;

namespace SbModbus.Tool.Bridges;

/// <summary>按端点定义创建运行期端点。</summary>
internal static class BridgeEndpointFactory
{
  /// <summary>创建端点。</summary>
  /// <param name="profile">端点定义。</param>
  /// <param name="logger">日志。</param>
  /// <returns>端点实例。</returns>
  public static IBridgeEndpoint Create(BridgeEndpointProfile profile, ILogger logger) =>
    profile.Kind is BridgeEndpointKind.TcpServer or BridgeEndpointKind.UdpServer
      ? new ServerBridgeEndpoint(profile, logger)
      : new SingleTransportBridgeEndpoint(profile, logger);
}
