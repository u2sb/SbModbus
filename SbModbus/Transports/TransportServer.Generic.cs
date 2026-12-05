using SbModbus.Protocol.Modbus;

using SbModbus.Compatibility;

namespace SbModbus.Transports;

/// <summary>强类型传输服务器：暴露具体传输类型，便于派生类转发传输专有属性，并集中提供读取/写入超时转发。</summary>
/// <remarks><see cref="Transport" /> 与基类 <see cref="TransportServer.Transport" /> 指向同一实例。</remarks>
/// <typeparam name="TTransport">底层传输类型。</typeparam>
public class TransportServer<TTransport> : TransportServer
  where TTransport : class, ITransport
{
  /// <summary>创建强类型传输服务器。</summary>
  /// <param name="transport">底层传输实例。</param>
  /// <param name="defaultFrameParser">默认帧解析器；为 <see langword="null" /> 时用 TCP 帧解析。</param>
  public TransportServer(TTransport transport, TryParseFrameDelegate? defaultFrameParser = null)
    : base(transport, defaultFrameParser)
  {
    Transport = transport;
  }

  /// <summary>
  ///   强类型底层传输实例（与基类的 <see cref="TransportServer.Transport" /> 为同一实例）。
  /// </summary>
#if NETSTANDARD2_0 || NETSTANDARD2_1
  public new TTransport Transport { get; }
#else
  public override TTransport Transport { get; }
#endif

  /// <inheritdoc cref="ITransportConnection.ReadTimeout" />
  public int ReadTimeout
  {
    get => Transport.ReadTimeout;
    set => Transport.ReadTimeout = value;
  }

  /// <inheritdoc cref="ITransportConnection.WriteTimeout" />
  public int WriteTimeout
  {
    get => Transport.WriteTimeout;
    set => Transport.WriteTimeout = value;
  }
}
