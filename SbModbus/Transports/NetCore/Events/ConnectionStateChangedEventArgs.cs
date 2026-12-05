using SbModbus.Compatibility;

namespace SbModbus.Transports.NetCore.Events;

/// <summary>
///   连接状态变更事件参数
/// </summary>
internal class ConnectionStateChangedEventArgs : EventArgs
{
  /// <summary>
  ///   初始化状态变更事件参数
  /// </summary>
  public ConnectionStateChangedEventArgs(ConnectionState oldState, ConnectionState newState)
  {
    OldState = oldState;
    NewState = newState;
  }

  /// <summary>旧状态</summary>
  public ConnectionState OldState { get; }

  /// <summary>新状态</summary>
  public ConnectionState NewState { get; }
}
