namespace SbModbus.Tool.Bridges;

/// <summary>一条桥接定义：两个桥接端点之间的双向转发与监视。</summary>
public sealed class BridgeProfile
{
  /// <summary>桥接标识。</summary>
  public Guid Id { get; set; } = Guid.NewGuid();

  /// <summary>显示名。</summary>
  public string Name { get; set; } = "";

  /// <summary>端点 A 标识。</summary>
  public Guid EndpointAId { get; set; }

  /// <summary>端点 B 标识。</summary>
  public Guid EndpointBId { get; set; }

  /// <summary>启动应用后自动开始桥接。</summary>
  public bool AutoStart { get; set; }

  /// <summary>监视显示模式：hex 或 text。</summary>
  public string DisplayMode { get; set; } = "hex";

  /// <summary>监视文本编码名。</summary>
  public string DisplayEncoding { get; set; } = "UTF-8";
}

/// <summary>桥接运行状态。</summary>
public enum BridgeState
{
  /// <summary>未启动。</summary>
  Stopped,

  /// <summary>正在启动。</summary>
  Starting,

  /// <summary>运行中。</summary>
  Running,

  /// <summary>启动失败或运行期故障。</summary>
  Faulted
}
