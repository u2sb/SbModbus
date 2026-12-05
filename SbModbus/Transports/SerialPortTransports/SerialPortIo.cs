using System.IO.Ports;

using SbModbus.Compatibility;

using CommunityToolkit.HighPerformance;

namespace SbModbus.Transports.SerialPortTransports;

/// <summary>
///   串口 IO 抽象（internal 可测试性 seam）：<see cref="SerialPortTransport" /> 只依赖本接口，
///   测试可用 <c>FakeSerialIo</c> 模拟写阻塞 / 写超时 / 拔插断链 / 关闭失败（ seam 的串口部分）。
/// </summary>
internal interface ISerialPortIo : IDisposable
{
  /// <summary>端口名。</summary>
  public string PortName { get; set; }

  /// <summary>波特率。</summary>
  public int BaudRate { get; set; }

  /// <summary>校验位。</summary>
  public Parity Parity { get; set; }

  /// <summary>数据位。</summary>
  public int DataBits { get; set; }

  /// <summary>停止位。</summary>
  public StopBits StopBits { get; set; }

  /// <summary>流控制。</summary>
  public Handshake Handshake { get; set; }

  /// <summary>读超时（毫秒，-1 = 无限）。</summary>
  public int ReadTimeout { get; set; }

  /// <summary>写超时（毫秒，-1 = 无限）。</summary>
  public int WriteTimeout { get; set; }

  /// <summary>端口是否已打开。</summary>
  public bool IsOpen { get; }

  /// <summary>接收缓冲区可读字节数。</summary>
  public int BytesToRead { get; }

  /// <summary>收到数据事件。</summary>
  public event SerialDataReceivedEventHandler? DataReceived;

  /// <summary>打开端口。</summary>
  public void Open();

  /// <summary>关闭端口。</summary>
  public void Close();

  /// <summary>同步读取（由 DataReceived 处理器调用）。</summary>
  public int Read(byte[] buffer, int offset, int count);

  /// <summary>异步写入。</summary>
  public ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct);

  /// <summary>刷新输出。</summary>
  public ValueTask FlushAsync(CancellationToken ct);
}

/// <summary>默认实现：包装 <see cref="SerialPort" />。</summary>
internal sealed class SerialPortIo : ISerialPortIo
{
  private readonly SerialPort _serialPort = new();

  /// <inheritdoc />
  public string PortName
  {
    get => _serialPort.PortName;
    set => _serialPort.PortName = value;
  }

  /// <inheritdoc />
  public int BaudRate
  {
    get => _serialPort.BaudRate;
    set => _serialPort.BaudRate = value;
  }

  /// <inheritdoc />
  public Parity Parity
  {
    get => _serialPort.Parity;
    set => _serialPort.Parity = value;
  }

  /// <inheritdoc />
  public int DataBits
  {
    get => _serialPort.DataBits;
    set => _serialPort.DataBits = value;
  }

  /// <inheritdoc />
  public StopBits StopBits
  {
    get => _serialPort.StopBits;
    set => _serialPort.StopBits = value;
  }

  /// <inheritdoc />
  public Handshake Handshake
  {
    get => _serialPort.Handshake;
    set => _serialPort.Handshake = value;
  }

  /// <inheritdoc />
  public int ReadTimeout
  {
    get => _serialPort.ReadTimeout;
    set => _serialPort.ReadTimeout = value;
  }

  /// <inheritdoc />
  public int WriteTimeout
  {
    get => _serialPort.WriteTimeout;
    set => _serialPort.WriteTimeout = value;
  }

  /// <inheritdoc />
  public bool IsOpen => _serialPort.IsOpen;

  /// <inheritdoc />
  public int BytesToRead => _serialPort.BytesToRead;

  /// <inheritdoc />
  public event SerialDataReceivedEventHandler? DataReceived
  {
    add => _serialPort.DataReceived += value;
    remove => _serialPort.DataReceived -= value;
  }

  /// <inheritdoc />
  public void Open() => _serialPort.Open();

  /// <inheritdoc />
  public void Close() => _serialPort.Close();

  /// <inheritdoc />
  public int Read(byte[] buffer, int offset, int count) => _serialPort.Read(buffer, offset, count);

  /// <inheritdoc />
  public ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct) =>
#if NETSTANDARD2_0
    new(_serialPort.BaseStream.WriteAsync(buffer.ToArray(), 0, buffer.Length, ct));
#else
    _serialPort.BaseStream.WriteAsync(buffer, ct);
#endif

  /// <inheritdoc />
  public ValueTask FlushAsync(CancellationToken ct) => new(_serialPort.BaseStream.FlushAsync(ct));

  /// <inheritdoc />
  public void Dispose() => _serialPort.Dispose();
}
