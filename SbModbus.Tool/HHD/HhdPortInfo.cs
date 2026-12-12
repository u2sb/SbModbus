namespace SbModbus.Tool.HHD;

/// <summary>HHD 桥接端口信息。</summary>
/// <param name="Port">COM 端口号。</param>
/// <param name="BridgePort">桥接对端端口号；0 表示未配对。</param>
/// <param name="DevicePath">设备路径。</param>
/// <param name="IsVolatile">是否为易失设备。</param>
/// <param name="IsUnlocked">是否已解锁。</param>
public sealed record HhdPortInfo(int Port, int BridgePort, string DevicePath, bool IsVolatile, bool IsUnlocked);
