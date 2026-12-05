using System.IO.Ports;

using SbModbus.Compatibility;

namespace SbModbus.Transports.SerialPortTransports;

/// <summary>
///   串口传输服务器 — 继承 <see cref="TransportServer{TTransport}" />，预设 RTU 帧解析。
/// </summary>
public class SerialPortTransportServer : TransportServer<SerialPortTransport>
{
  /// <summary>
  ///   创建串口传输服务器
  /// </summary>
  public SerialPortTransportServer()
    : base(new SerialPortTransport(), Protocol.Modbus.FrameParser.TryParseRtu)
  {
  }

  /// <inheritdoc cref="SerialPortTransport.PortName" />
  public string? PortName
  {
    get => Transport.PortName;
    set => Transport.PortName = value;
  }

  /// <inheritdoc cref="SerialPortTransport.BaudRate" />
  public int BaudRate
  {
    get => Transport.BaudRate;
    set => Transport.BaudRate = value;
  }

  /// <inheritdoc cref="SerialPortTransport.Parity" />
  public Parity Parity
  {
    get => Transport.Parity;
    set => Transport.Parity = value;
  }

  /// <inheritdoc cref="SerialPortTransport.DataBits" />
  public int DataBits
  {
    get => Transport.DataBits;
    set => Transport.DataBits = value;
  }

  /// <inheritdoc cref="SerialPortTransport.StopBits" />
  public StopBits StopBits
  {
    get => Transport.StopBits;
    set => Transport.StopBits = value;
  }
}
