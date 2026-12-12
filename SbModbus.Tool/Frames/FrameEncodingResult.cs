namespace SbModbus.Tool.Frames;

/// <summary>一种字符编码对当前帧的解码结果。</summary>
/// <param name="Name">编码名。</param>
/// <param name="Text">解码后的文本；控制字符已转义。</param>
public sealed record FrameEncodingResult(string Name, string Text);
