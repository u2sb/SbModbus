using Sb.Extensions.System.Buffers;
using SbModbus.Transports;

namespace SbModbus.Tests;

/// <summary>
///   黄金帧测试基座：内存双工传输对（共享 <see cref="CreatePair" />，替代各测试文件里的 private 副本）。
/// </summary>
/// <remarks>
/// 默认短超时 <see cref="ShortTimeoutMs" />=100ms，时序场景不应依赖 2s 级默认值；需要检查线上字节时打开 <see cref="CaptureWritten" /> 读取 <see cref="Written" />。写入通过 <c>Task.Run</c> 异步投递到对端，避免在写调用栈内同步重入协议读路径。
/// </remarks>
internal sealed class LinkTransport : BaseTransport
{
  /// <summary>基座默认短超时（毫秒）：黄金帧回环与时序场景避免长等待。</summary>
  public const int ShortTimeoutMs = 100;

  private readonly List<byte[]> _written = [];

  private volatile bool _connected;
  private LinkTransport? _peer;
  private volatile bool _disposed;

  public override bool IsConnected => _connected && !_disposed;

  /// <summary>是否捕获本端写出的字节（黄金帧检查用；默认关闭，避免无谓分配）。</summary>
  public bool CaptureWritten { get; set; }

  /// <summary>本端写出的字节快照（仅在 <see cref="CaptureWritten" /> 时记录）。</summary>
  public IReadOnlyList<byte[]> Written
  {
    get
    {
      lock (_written)
      {
        return _written.ToArray();
      }
    }
  }

  public override void Init()
  {
  }

  protected override ValueTask<bool> ConnectCoreAsync(CancellationToken ct)
  {
    _connected = true;
    return ValueTask.FromResult(true);
  }

  protected override ValueTask DisconnectCoreAsync(CancellationToken ct)
  {
    _connected = false;
    return ValueTask.CompletedTask;
  }

  protected override ValueTask<bool> ReconnectCoreAsync(CancellationToken ct) => ConnectCoreAsync(ct);

  public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
  {
    var bytes = buffer.ToArray();

    if (CaptureWritten)
    {
      lock (_written)
      {
        _written.Add(bytes);
      }
    }

    var peer = _peer;
    _ = Task.Run(() =>
    {
      if (peer is not null && !peer._disposed)
      {
        peer.ReceiveData(bytes);
      }
    }, CancellationToken.None);

    return ValueTask.CompletedTask;
  }

  /// <summary>把原始字节注入本端接收路径（模拟对端发来，不经过对端的 <see cref="WriteAsync" />）。</summary>
  /// <param name="bytes">原始字节。</param>
  public void Push(ReadOnlySpan<byte> bytes) => ReceiveData(bytes.ToArray());

  /// <summary>创建双向链接的传输对（默认 64KB 环形缓冲 + <see cref="ShortTimeoutMs" /> 短超时）。</summary>
  /// <param name="bufferSize">每端环形缓冲字节数（默认 64KB，支持最大帧）。</param>
  /// <returns>互为对端的传输对。</returns>
  public static (LinkTransport A, LinkTransport B) CreatePair(int bufferSize = 64 * 1024)
  {
    var a = new LinkTransport
    {
      ReceiveCapacity = bufferSize,
      ReadTimeout = ShortTimeoutMs,
      WriteTimeout = ShortTimeoutMs
    };
    var b = new LinkTransport
    {
      ReceiveCapacity = bufferSize,
      ReadTimeout = ShortTimeoutMs,
      WriteTimeout = ShortTimeoutMs
    };
    a._peer = b;
    b._peer = a;

    // 内存双工对在创建后即视为已连接（与旧行为一致）；容量须在连接前设置，故此处再置连接态
    a._connected = true;
    b._connected = true;
    return (a, b);
  }

  protected override void OnDispose() => _disposed = true;
}
