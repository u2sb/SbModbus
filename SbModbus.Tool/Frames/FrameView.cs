using System.Collections.ObjectModel;
using System.Threading.Channels;
using Avalonia.Threading;
using SbModbus.Tool.Configuration;

namespace SbModbus.Tool.Frames;

/// <summary>报文视图：槽位按需增长到上限后循环复用，避免列表里出现空行。</summary>
/// <remarks>
///   通道在传输线程写入，本类只在 UI 线程读取，因此槽位无需加锁。
///   每批最多搬运 <see cref="BatchLimit" /> 条，剩下的留到下一个节拍，避免单次卡住 UI。
/// </remarks>
public sealed class FrameView : IDisposable
{
  private const int BatchLimit = 2000;

  /// <summary>预览保留的字节数；文本显示需要比 HEX 更多的原始字节。</summary>
  private const int PreviewBytes = 128;

  private readonly FrameBus _bus;

  private readonly FrameSubscription _subscription;

  private readonly Func<ushort, string> _channelName;

  private readonly Func<FrameRecord, bool>? _filter;

  private readonly int _capacity;

  private readonly byte[] _payload = new byte[PreviewBytes];

  private FramePreviewFormatter _previewFormatter;

  private int _writeIndex;

  private bool _paused;

  private DispatcherTimer? _timer;

  /// <summary>创建视图。</summary>
  /// <param name="bus">报文总线。</param>
  /// <param name="options">报文配置。</param>
  /// <param name="channelName">通道键到显示名的映射。</param>
  /// <param name="filter">可选的帧过滤（用于只看某个通道）。</param>
  /// <param name="previewFormatter">预览格式化器；为空时按十六进制显示。</param>
  public FrameView(FrameBus bus, FrameOptions options, Func<ushort, string> channelName,
    Func<FrameRecord, bool>? filter = null, FramePreviewFormatter? previewFormatter = null)
    : this(bus, options, channelName, filter, previewFormatter, startTimer: true)
  {
  }

  /// <summary>创建不启动定时器的视图，搬运由 <see cref="Pump" /> 手动驱动（供无 UI 线程的测试使用）。</summary>
  /// <param name="bus">报文总线。</param>
  /// <param name="options">报文配置。</param>
  /// <param name="channelName">通道键到显示名的映射。</param>
  /// <param name="filter">可选的帧过滤。</param>
  /// <param name="previewFormatter">预览格式化器。</param>
  /// <param name="startTimer">是否启动定时器。</param>
  internal FrameView(FrameBus bus, FrameOptions options, Func<ushort, string> channelName,
    Func<FrameRecord, bool>? filter, FramePreviewFormatter? previewFormatter, bool startTimer)
  {
    _bus = bus;
    _channelName = channelName;
    _filter = filter;
    _previewFormatter = previewFormatter ?? FramePreviewFormat.Hex;
    _capacity = Math.Max(1, options.MaxRows);

    _subscription = bus.Subscribe("frames-view", 8192);

    if (startTimer)
    {
      var interval = TimeSpan.FromMilliseconds(1000.0 / Math.Clamp(options.UiRefreshHz, 5, 60));
      _timer = new DispatcherTimer { Interval = interval };
      _timer.Tick += OnTimerTick;
      _timer.Start();
    }
  }

  /// <summary>已使用过的槽位；未收到报文时为空。</summary>
  public ObservableCollection<FrameSlot> Slots { get; } = [];

  /// <summary>视图丢弃帧数。</summary>
  public long Dropped => _subscription.Dropped;

  /// <summary>预览格式化器；替换后已有槽位立即刷新预览。</summary>
  public FramePreviewFormatter PreviewFormatter
  {
    get => _previewFormatter;
    set
    {
      if (ReferenceEquals(_previewFormatter, value))
      {
        return;
      }

      _previewFormatter = value;

      foreach (var slot in Slots)
      {
        slot.UsePreviewFormatter(value);
      }
    }
  }

  /// <summary>统计发生变化。</summary>
  public event EventHandler? StatsChanged;

  /// <summary>读取指定帧的完整 payload（用于详情面板）。</summary>
  /// <param name="slot">帧槽位。</param>
  /// <param name="destination">目标缓冲。</param>
  /// <returns>读取成功返回 <see langword="true" />；payload 已被覆盖时返回 <see langword="false" />。</returns>
  public bool TryCopyPayload(FrameSlot slot, Span<byte> destination) =>
    _bus.Arena.TryCopy(slot.PayloadEnd, slot.PayloadLength, destination);

  /// <summary>暂停或恢复搬运；暂停期间通道仍在接收。</summary>
  public bool IsPaused
  {
    get => _paused;
    set
    {
      if (_paused == value)
      {
        return;
      }

      _paused = value;
      if (_timer is null)
      {
        // 手动驱动模式没有定时器，暂停只记录状态。
        return;
      }

      if (value)
      {
        _timer.Stop();
      }
      else
      {
        _timer.Start();
      }
    }
  }

  /// <summary>搬运订阅里的帧到槽位；每次最多 <see cref="BatchLimit" /> 条，剩下的留到下一次。</summary>
  internal void Pump()
  {
    var arena = _bus.Arena;
    var processed = 0;

    while (processed < BatchLimit && _subscription.Reader.TryRead(out var record))
    {
      processed++;

      if (_filter is not null && !_filter(record))
      {
        continue;
      }

      var copied = Math.Min(record.Length, _payload.Length);
      if (!arena.TryCopy(record.PayloadEnd, copied, _payload))
      {
        continue;
      }

      FrameSlot slot;
      if (Slots.Count < _capacity)
      {
        // 前 capacity 帧逐个补齐槽位；之后就地覆盖，不再增删集合。
        slot = new FrameSlot();
        slot.UsePreviewFormatter(_previewFormatter);
        Slots.Add(slot);
        _writeIndex = Slots.Count % _capacity;
      }
      else
      {
        slot = Slots[_writeIndex];
        _writeIndex = (_writeIndex + 1) % _capacity;
      }

      slot.Update(record, _channelName(record.ChannelKey), _payload.AsSpan(0, copied));
    }

    if (processed > 0)
    {
      StatsChanged?.Invoke(this, EventArgs.Empty);
    }
  }

  /// <summary>清空所有槽位（不影响采集与落盘）。</summary>
  public void Clear()
  {
    while (_subscription.Reader.TryRead(out _))
    {
      // 丢弃积压，清空后从最新帧继续。
    }

    Slots.Clear();
    _writeIndex = 0;
  }

  /// <inheritdoc />
  public void Dispose()
  {
    if (_timer is not null)
    {
      _timer.Stop();
      _timer.Tick -= OnTimerTick;
    }

    _subscription.Dispose();
  }

  private void OnTimerTick(object? sender, EventArgs e) => Pump();
}
