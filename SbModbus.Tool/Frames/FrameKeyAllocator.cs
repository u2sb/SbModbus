namespace SbModbus.Tool.Frames;

/// <summary>帧通道键分配器：通道与桥接共用，0 保留给应用事件。</summary>
public sealed class FrameKeyAllocator
{
  private int _last;

  /// <summary>分配一个运行期唯一的键。</summary>
  /// <returns>通道键。</returns>
  public ushort Allocate()
  {
    var key = Interlocked.Increment(ref _last);
    return key <= ushort.MaxValue
      ? (ushort)key
      : throw new InvalidOperationException("帧通道键已用尽，无法再分配。");
  }
}
