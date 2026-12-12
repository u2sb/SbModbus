namespace SbModbus.Tool.Bridges;

/// <summary>桥接端点收到一块数据。</summary>
/// <param name="data">数据副本；接收方拥有所有权。</param>
/// <param name="sessionId">服务端会话标识；单连接端点为 <see langword="null" />。</param>
/// <param name="remote">远端描述。</param>
/// <param name="isDatagram">是否为独立数据报（UDP）。</param>
public sealed class BridgeDataEventArgs(byte[] data, Guid? sessionId, string? remote, bool isDatagram) : EventArgs
{
  /// <summary>数据副本。</summary>
  public byte[] Data { get; } = data;

  /// <summary>服务端会话标识。</summary>
  public Guid? SessionId { get; } = sessionId;

  /// <summary>远端描述。</summary>
  public string? Remote { get; } = remote;

  /// <summary>是否为独立数据报。</summary>
  public bool IsDatagram { get; } = isDatagram;
}
