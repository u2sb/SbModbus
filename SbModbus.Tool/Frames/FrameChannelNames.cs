using System.Collections.Concurrent;

namespace SbModbus.Tool.Frames;

/// <summary>通道键到显示名/连接档案的映射，供报文视图、帧日志与历史读取共用。</summary>
public sealed class FrameChannelNames
{
  private readonly ConcurrentDictionary<ushort, ChannelEntry> _entries = new();

  /// <summary>登记通道。</summary>
  /// <param name="key">通道键。</param>
  /// <param name="name">显示名。</param>
  /// <param name="profileId">通道档案标识；用于生成稳定的历史文件名。</param>
  public void Register(ushort key, string name, Guid? profileId = null) =>
    _entries[key] = new ChannelEntry(name, profileId);

  /// <summary>移除通道名。</summary>
  /// <param name="key">通道键。</param>
  public void Unregister(ushort key) => _entries.TryRemove(key, out _);

  /// <summary>解析显示名；未登记时回退为通道键。</summary>
  /// <param name="key">通道键。</param>
  /// <returns>显示名。</returns>
  public string Resolve(ushort key) => _entries.TryGetValue(key, out var entry) ? entry.Name : $"CH{key}";

  /// <summary>解析通道档案标识；未登记或合成帧时为空。</summary>
  /// <param name="key">通道键。</param>
  /// <returns>档案标识。</returns>
  public Guid? ResolveProfileId(ushort key) => _entries.TryGetValue(key, out var entry) ? entry.ProfileId : null;

  /// <summary>解析帧日志文件名前缀（净化通道名 + 稳定连接标识）。</summary>
  /// <param name="key">通道键。</param>
  /// <returns>文件名前缀。</returns>
  public string ResolveFilePrefix(ushort key) => _entries.TryGetValue(key, out var entry)
    ? FrameHistoryStore.BuildFilePrefix(entry.Name, entry.ProfileId)
    : FrameHistoryStore.BuildFilePrefix($"CH{key}", null);

  private readonly record struct ChannelEntry(string Name, Guid? ProfileId);
}
