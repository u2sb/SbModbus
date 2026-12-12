namespace SbModbus.Tool.HHD;

/// <summary>本程序创建的 HHD 虚拟串口对配置。</summary>
public sealed class HhdVirtualSerialPair
{
  /// <summary>稳定标识。</summary>
  public Guid Id { get; set; } = Guid.NewGuid();

  /// <summary>应用侧 COM 号。</summary>
  public int AppPort { get; set; }

  /// <summary>外部侧 COM 号。</summary>
  public int ExternalPort { get; set; }

  /// <summary>备注名。</summary>
  public string Alias { get; set; } = string.Empty;

  /// <summary>是否模拟波特率。</summary>
  public bool EmulateBaudrate { get; set; }

  /// <summary>创建时间。</summary>
  public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
}
