using System.Buffers;

using SbModbus.Tool.Frames;
using SbModbus.Transports;

namespace SbModbus.Tool.Connections;

/// <summary>接收帧监听器：订阅传输的接收事件，把本次新增字节作为一帧发布到报文总线。</summary>
/// <remarks>
///   旁路监听：只读事件窗口、不移动接收环头，也不打开主动读取器，因此可与协议客户端的主消费并存。
///   事件窗口只在该回调内有效，跨段时先复制再发布；处理器在接收线程上同步执行，不能阻塞。
/// </remarks>
internal sealed class TransportFrameListener : IDisposable
{
  private readonly FrameBus _frames;

  private readonly ushort _channelKey;

  private ITransport? _transport;

  /// <summary>创建监听器。</summary>
  /// <param name="frames">报文总线。</param>
  /// <param name="channelKey">帧通道键。</param>
  public TransportFrameListener(FrameBus frames, ushort channelKey)
  {
    _frames = frames;
    _channelKey = channelKey;
  }

  /// <summary>订阅一个传输；重复调用会先退订上一个。</summary>
  /// <param name="transport">要监听的传输或会话。</param>
  public void Attach(ITransport transport)
  {
    Detach();
    _transport = transport;
    transport.OnDataReceived += OnDataReceived;
  }

  /// <summary>退订当前传输（幂等）。</summary>
  public void Detach()
  {
    if (_transport is { } transport)
    {
      transport.OnDataReceived -= OnDataReceived;
      _transport = null;
    }
  }

  /// <inheritdoc />
  public void Dispose() => Detach();

  /// <summary>接收事件回调：把本次新增区间作为一帧 RX 发布。</summary>
  /// <param name="sender">触发事件的传输。</param>
  /// <param name="e">接收事件参数。</param>
  private void OnDataReceived(ITransport sender, DataReceivedEventArgs e)
  {
    var data = e.Data;
    if (data.IsEmpty)
    {
      return;
    }

    if (data.Second.IsEmpty)
    {
      _frames.Publish(data.First.Span, FrameDirection.Rx, _channelKey);
      return;
    }

    // 接收环绕圈时窗口分两段：拼成一段再发布，报文页看到的仍是同一次接收。
    var buffer = ArrayPool<byte>.Shared.Rent(data.Length);
    try
    {
      data.First.Span.CopyTo(buffer);
      data.Second.Span.CopyTo(buffer.AsSpan(data.First.Length));
      _frames.Publish(buffer.AsSpan(0, data.Length), FrameDirection.Rx, _channelKey);
    }
    finally
    {
      ArrayPool<byte>.Shared.Return(buffer);
    }
  }
}
