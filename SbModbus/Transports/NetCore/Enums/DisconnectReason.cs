#pragma warning disable IDE0130
using SbModbus.Compatibility;

namespace SbModbus.Transports.NetCore;
#pragma warning restore IDE0130

/// <summary>
///   断开连接的原因
/// </summary>
internal enum DisconnectReason
{
  /// <summary>主动断开</summary>
  Normal,

  /// <summary>服务端断开</summary>
  ServerDown,

  /// <summary>连接超时</summary>
  Timeout,

  /// <summary>网络错误</summary>
  NetworkError,

  /// <summary>远端重置连接</summary>
  ResetByPeer,

  /// <summary>未知原因</summary>
  Unknown
}
