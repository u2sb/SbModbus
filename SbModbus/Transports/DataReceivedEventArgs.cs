using System.Net;
using Sb.Extensions.System.Buffers;

namespace SbModbus.Transports;

/// <summary>数据接收事件参数：描述本次提交的新增区间。</summary>
///   <remarks>
///   每个传输复用一个实例，<see cref="Data" /> 只在回调期间有效：可能被下一次写入覆盖或被消费者推进，
///   需要跨回调或跨 <c>await</c> 保留时必须复制。收到数据后应尽快消费或复制，长期不消费会被后续写入覆盖。
/// </remarks>
public sealed class DataReceivedEventArgs : EventArgs
{
  internal DataReceivedEventArgs(ITransport transport)
  {
    Transport = transport;
  }

  /// <summary>触发事件的传输。</summary>
  public ITransport Transport { get; private set; }

  /// <summary>本次提交的新增区间（最多两段），不包含历史未消费数据。</summary>
  public RingBufferMemory<byte> Data { get; private set; }

  /// <summary>本次数据是否为独立数据报（UDP）。</summary>
  public bool IsDatagram { get; private set; }

  /// <summary>数据报远端地址；非数据报为 <see langword="null" />。</summary>
  public IPEndPoint? RemoteEndPoint { get; private set; }

  /// <summary>复用实例时重置内容（由传输在派发前调用）。</summary>
  /// <param name="transport">触发事件的传输。</param>
  /// <param name="data">本次新增区间。</param>
  /// <param name="isDatagram">是否为独立数据报。</param>
  /// <param name="remoteEndPoint">数据报远端地址。</param>
  internal void Reset(ITransport transport, in RingBufferMemory<byte> data, bool isDatagram, IPEndPoint? remoteEndPoint)
  {
    Transport = transport;
    Data = data;
    IsDatagram = isDatagram;
    RemoteEndPoint = remoteEndPoint;
  }
}
