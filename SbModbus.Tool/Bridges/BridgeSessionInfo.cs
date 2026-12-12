namespace SbModbus.Tool.Bridges;

/// <summary>桥接端点的一个会话（仅服务端端点使用）。</summary>
/// <param name="Id">会话标识。</param>
/// <param name="Remote">远端描述。</param>
public readonly record struct BridgeSessionInfo(Guid Id, string Remote);
