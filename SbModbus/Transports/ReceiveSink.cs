using System.Net;
using Sb.Extensions.System.Buffers;

namespace SbModbus.Transports;

/// <summary>接收写入端点：传输把链路数据写入接收环，并在提交后发布一次接收通知。</summary>
internal interface IReceiveSink
{
  /// <summary>接收环写端。</summary>
  public RingBufferWriter<byte> Writer { get; }

  /// <summary>发布本次提交的新增数据：唤醒主动读取方并派发 <see cref="ITransportIO.OnDataReceived" />。</summary>
  /// <param name="length">本次新增字节数。</param>
  /// <param name="isDatagram">本次数据是否为独立数据报。</param>
  /// <param name="remoteEndPoint">数据报的远端地址；非数据报为 <see langword="null" />。</param>
  public void Publish(int length, bool isDatagram = false, IPEndPoint? remoteEndPoint = null);
}
