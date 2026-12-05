using System.IO.Ports;
using System.Text;
using SbModbus.Transports.SerialPortTransports;

namespace SbModbus.Tests;

/// <summary>串口 IO 假实现：可模拟写阻塞、写超时、写 IO 异常、接收异常、Close 失败，并记录 Open 时是否已订阅 DataReceived。</summary>
internal sealed class FakeSerialIo : ISerialPortIo
{
  private readonly MemoryStream _readBuffer = new();

  public string PortName { get; set; } = "COM-TEST";

  public int BaudRate { get; set; }

  public Parity Parity { get; set; }

  public int DataBits { get; set; }

  public StopBits StopBits { get; set; }

  public Handshake Handshake { get; set; }

  public bool DtrEnable { get; set; }

  public bool RtsEnable { get; set; }

  public bool BreakState { get; set; }

  public int ReadTimeout { get; set; }

  public int WriteTimeout { get; set; }

  public bool IsOpen { get; private set; }

  /// <summary>单次 Read 最多返回的字节数（0 表示不限制，用于模拟分块读取）。</summary>
  public int ReadChunkSize { get; set; }

  public int BytesToRead => (int)(_readBuffer.Length - _readBuffer.Position);

  public event SerialDataReceivedEventHandler? DataReceived;

  /// <summary>Open 被调用时是否已有 DataReceived 订阅者（应在 Open 前订阅）。</summary>
  public bool HadSubscriberAtOpen { get; private set; }

  /// <summary>Open 调用次数。</summary>
  public int OpenCount { get; private set; }

  /// <summary>Open 抛出的异常。</summary>
  public Exception? OpenError { get; set; }

  /// <summary>Close 调用次数。</summary>
  public int CloseCount { get; private set; }

  /// <summary>Close 是否抛异常（模拟 Windows Close 失败）。</summary>
  public bool CloseThrows { get; set; }

  /// <summary>Read 调用次数。</summary>
  public int ReadCalls { get; private set; }

  /// <summary>Read 抛出的异常（模拟拔插后读失败）。</summary>
  public Exception? ReadError { get; set; }

  /// <summary>Write 调用次数，用于验证故障后停止写入。</summary>
  public int WriteCalls { get; private set; }

  /// <summary>Write 抛出的异常（模拟断链/驱动错误）。</summary>
  public Exception? WriteError { get; set; }

  /// <summary>Write 阻塞任务（模拟流控卡死）；配合传输层写超时。</summary>
  public Task? WriteBlock { get; set; }

  /// <summary>成功写入的字节。</summary>
  public List<byte[]> Writes { get; } = new();

  /// <summary>是否已释放。</summary>
  public bool Disposed { get; private set; }

  public void Open()
  {
    OpenCount++;
    HadSubscriberAtOpen = DataReceived is not null;

    if (OpenError is not null)
    {
      throw OpenError;
    }

    IsOpen = true;
  }

  public void Close()
  {
    CloseCount++;

    if (CloseThrows)
    {
      throw new IOException("模拟 Close 失败");
    }

    IsOpen = false;
  }

  public int Read(byte[] buffer, int offset, int count)
  {
    ReadCalls++;

    if (ReadError is not null)
    {
      throw ReadError;
    }

    var available = BytesToRead;
    var limit = ReadChunkSize > 0 ? Math.Min(count, ReadChunkSize) : count;
    var n = Math.Min(limit, available);
    _readBuffer.ReadExactly(buffer, offset, n);

    if (_readBuffer.Position == _readBuffer.Length)
    {
      _readBuffer.SetLength(0); // 读空后复位，避免缓冲无限增长
      _readBuffer.Position = 0; // 显式复位读游标（SetLength 后位置语义依赖实现，不能假设）
    }

    return n;
  }

  public async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct)
  {
    WriteCalls++;

    if (WriteBlock is not null)
    {
      await WriteBlock.WaitAsync(ct).ConfigureAwait(false);
    }

    if (WriteError is not null)
    {
      throw WriteError;
    }

    Writes.Add(buffer.ToArray());
  }

  public ValueTask FlushAsync(CancellationToken ct) => ValueTask.CompletedTask;

  public void Dispose()
  {
    Disposed = true;
    IsOpen = false;
  }

  /// <summary>模拟设备推送数据：把文本累计追加到接收缓冲。</summary>
  /// <remarks>追加到未读数据之后并恢复读游标，使 <see cref="BytesToRead" /> 反映新数据；否则消费方会认为无数据而直接返回。</remarks>
  public void Push(string text)
  {
    var bytes = Encoding.ASCII.GetBytes(text);
    var readPosition = _readBuffer.Position;   // 当前读游标（未读数据起点）
    _readBuffer.Position = _readBuffer.Length; // 追加到未读数据之后
    _readBuffer.Write(bytes, 0, bytes.Length);
    _readBuffer.Position = readPosition;       // 恢复读游标，未读数据仍从原位置开始
  }

  /// <summary>模拟 DataReceived 事件（事件参数未被处理器使用，允许 null）；可先推送一段数据。</summary>
  /// <param name="payload">可选的待推送文本（先 Push 再触发事件）。</param>
  public void RaiseData(string? payload = null)
  {
    if (payload is not null)
    {
      Push(payload);
    }

    DataReceived?.Invoke(this, null!);
  }
}
