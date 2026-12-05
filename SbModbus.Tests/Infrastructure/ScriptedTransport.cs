using System.Text;

namespace SbModbus.Tests;

/// <summary>按写入内容回放预置应答的脚本化传输（Pull 模式，供协议客户端测试用）。</summary>
/// <remarks>只做字节搬运：写入的命令记录下来，由 <see cref="ReplyFactory" />（文本）或 <see cref="BinaryReplyFactory" />（二进制帧）决定回什么；主动推送走 <see cref="Push" />。</remarks>
internal sealed class ScriptedTransport : BaseTransport
{
  private readonly List<byte[]> _writtenBytes = new();
  private readonly Queue<byte[]> _queuedReplies = new();
  private readonly Lock _sync = new();

  /// <summary>连接状态（默认已连接；置 false 可测未连接分支）。</summary>
  public bool Connected { get; set; } = true;

  /// <summary>是否已连接。</summary>
  public override bool IsConnected => Connected;

  /// <summary>Dispose 调用次数（用于区分“拥有/注入”传输的释放语义）。</summary>
  public int DisposeCount { get; private set; }

  /// <summary>收到命令后生成文本应答；返回 <c>null</c> / 空串表示不应答。</summary>
  public Func<string, string?>? ReplyFactory { get; set; }

  /// <summary>收到命令后生成二进制应答帧；非空时优先于 <see cref="ReplyFactory" />。</summary>
  public Func<byte[], byte[]?>? BinaryReplyFactory { get; set; }

  /// <summary>为 true 时一律不应答（模拟超时）。</summary>
  public bool SuppressReply { get; set; }

  /// <summary>每次写后延迟再应答（毫秒，模拟慢设备）。</summary>
  public int ReplyDelayMs { get; set; }

  /// <summary>已写入次数。</summary>
  public int WriteCount
  {
    get
    {
      lock (_sync)
      {
        return _writtenBytes.Count;
      }
    }
  }

  /// <summary>预置文本应答队列（FIFO；工厂为空时逐条消费）。</summary>
  public void QueueReply(string text) => QueueReplyBytes(Encoding.ASCII.GetBytes(text));

  /// <summary>预置二进制应答队列（FIFO；工厂为空时逐条消费）。</summary>
  public void QueueReplyBytes(byte[] data)
  {
    lock (_sync)
    {
      _queuedReplies.Enqueue(data);
    }
  }

  /// <summary>已写入的命令原文（含 CRLF）。</summary>
  public IReadOnlyList<string> Written
  {
    get
    {
      lock (_sync)
      {
        return _writtenBytes.ConvertAll(Encoding.ASCII.GetString);
      }
    }
  }

  /// <summary>已写入的原始命令字节。</summary>
  public IReadOnlyList<byte[]> WrittenBytes
  {
    get
    {
      lock (_sync)
      {
        return _writtenBytes.ToArray();
      }
    }
  }

  /// <inheritdoc />
  public override void Init()
  {
  }

  /// <inheritdoc />
  protected override ValueTask<bool> ConnectCoreAsync(CancellationToken ct) => ValueTask.FromResult(true);

  /// <inheritdoc />
  protected override ValueTask DisconnectCoreAsync(CancellationToken ct) => ValueTask.CompletedTask;

  /// <inheritdoc />
  protected override ValueTask<bool> ReconnectCoreAsync(CancellationToken ct) => ValueTask.FromResult(true);

  /// <inheritdoc />
  public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
  {
    var bytes = buffer.ToArray();

    lock (_sync)
    {
      _writtenBytes.Add(bytes);
    }

    if (SuppressReply)
    {
      return ValueTask.CompletedTask;
    }

    if (ReplyDelayMs > 0)
    {
      return WriteWithDelayAsync(bytes);
    }

    ReplyCore(bytes);
    return ValueTask.CompletedTask;
  }

  /// <summary>带延迟应答（模拟慢设备/时序场景）。</summary>
  private async ValueTask WriteWithDelayAsync(byte[] commandBytes)
  {
    await Task.Delay(ReplyDelayMs).ConfigureAwait(false);
    ReplyCore(commandBytes);
  }

  /// <summary>按工厂或预置队列产生应答（供延迟路径复用）。</summary>
  private void ReplyCore(byte[] commandBytes)
  {
    if (BinaryReplyFactory is not null)
    {
      var reply = BinaryReplyFactory(commandBytes);

      if (reply is { Length: > 0 })
      {
        ReceiveData(reply);
      }

      return;
    }

    if (ReplyFactory is not null)
    {
      var text = ReplyFactory(Encoding.ASCII.GetString(commandBytes).TrimEnd('\r', '\n'));

      if (!string.IsNullOrEmpty(text))
      {
        ReceiveData(Encoding.ASCII.GetBytes(text));
      }

      return;
    }

    byte[]? queued;

    lock (_sync)
    {
      _queuedReplies.TryDequeue(out queued);
    }

    if (queued is { Length: > 0 })
    {
      ReceiveData(queued);
    }
  }

  /// <summary>主动推送数据（模拟设备的自动上报）。</summary>
  /// <param name="text">要推送的原文。</param>
  public void Push(string text) => ReceiveData(Encoding.ASCII.GetBytes(text));

  /// <summary>主动推送原始字节（模拟二进制帧）。</summary>
  /// <param name="data">要推送的字节。</param>
  public void PushBytes(ReadOnlySpan<byte> data) => ReceiveData(data);

  /// <inheritdoc />
  protected override void OnDispose() => DisposeCount++;
}
