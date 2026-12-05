#pragma warning disable IDE0130
using SbModbus.Compatibility;

namespace SbModbus.Transports.NetCore;
#pragma warning restore IDE0130

/// <summary>
///   TCP 连接状态
/// </summary>
internal enum ConnectionState
{
  /// <summary>未连接</summary>
  Disconnected,

  /// <summary>正在连接</summary>
  Connecting,

  /// <summary>已连接</summary>
  Connected,

  /// <summary>正在断开</summary>
  Disconnecting
}
