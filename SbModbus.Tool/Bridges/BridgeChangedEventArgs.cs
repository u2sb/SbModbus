namespace SbModbus.Tool.Bridges;

/// <summary>桥接状态变化。</summary>
/// <param name="BridgeId">桥接标识。</param>
/// <param name="State">新状态。</param>
/// <param name="Message">附加说明。</param>
public sealed record BridgeChangedEventArgs(Guid BridgeId, BridgeState State, string? Message);
