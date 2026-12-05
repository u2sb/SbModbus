using SbModbus.Compatibility;

namespace SbModbus.Transports.NetCore.Events;

/// <summary>
///   断开连接事件参数
/// </summary>
internal class DisconnectedEventArgs : EventArgs
{
  /// <summary>
  ///   初始化断开事件参数
  /// </summary>
  public DisconnectedEventArgs(DisconnectReason reason, Exception? exception = null)
  {
    Reason = reason;
    Exception = exception;
  }

  /// <summary>断开原因</summary>
  public DisconnectReason Reason { get; }

  /// <summary>异常信息（如有）</summary>
  public Exception? Exception { get; }
}
