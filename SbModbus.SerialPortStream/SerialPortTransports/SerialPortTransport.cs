using System.IO.Ports;
using System.Runtime.InteropServices;
using SbModbus.Transports.Utils;
using CommunityToolkit.Diagnostics;
using CommunityToolkit.HighPerformance.Buffers;

using SbModbus.Compatibility;

namespace SbModbus.SerialPortStream;

/// <summary>
///   串口传输类
/// </summary>
/// <remarks>
///   <para>
///     连接状态标志与"连接清缓冲 / 断开只通知一次"由 <see cref="ConnectedTransportBase" /> 提供；
///     接收仍由 <see cref="System.IO.Ports.SerialPort.DataReceived" /> + 同步 <see cref="SerialPort.Read(byte[], int, int)" />
///     驱动（<c>SerialPort.ReadTimeout</c> 只对同步 API 生效，改成异步读循环会把空闲超时误判为断开）。
///   </para>
///   <para>
///     故障语义：写超时 / 写 IO 异常 / 接收链路 IO 异常后，底层写可能仍在飞行，
///     继续写入会串帧；因此一律"置故障 + 关闭端口 + 拒绝后续写"，并向上抛 <see cref="TimeoutException" />
///     （写超时）或原始 IO 异常。<c>_faulted</c> 参与 <see cref="IsConnected" />，重新 <see cref="BaseTransport.ConnectAsync" />
///     前设备不可用。未连接时的写入抛 <see cref="InvalidOperationException" />（与 TCP 传输一致）。
///   </para>
/// </remarks>
public class SerialPortTransport : ConnectedTransportBase, ITransport
{
  private readonly ISerialPortIo _io;

  // 故障标志：写超时/IO 失败后置位，参与 IsConnected，重新 Connect 时清除
  private volatile bool _faulted;

  /// <summary>创建串口传输（使用真实串口 IO）。</summary>
  public SerialPortTransport() : this(new SerialPortIo())
  {
  }

  /// <summary>注入串口 IO（internal 测试 seam）。</summary>
  /// <param name="io">串口 IO 实现。</param>
  internal SerialPortTransport(ISerialPortIo io)
  {
    Guard.IsNotNull(io);
    _io = io;
  }

  /// <inheritdoc />
  /// <remarks>
  ///   与基类状态标志联合判断：故障 / 已标记断开 / 端口未开 任一成立即为未连接
  ///   （Close 失败时 <c>SerialPort.IsOpen</c> 可能仍为 true，必须由断开标志兜底）。
  /// </remarks>
  public override bool IsConnected => !_faulted && !IsMarkedDisconnected && _io.IsOpen;

  /// <inheritdoc />
  public override void Init()
  {
    ThrowIfConnectionBusy(nameof(Init));

    if (_io.IsOpen)
    {
      TryClose();
      if (_io.IsOpen)
      {
        SbLogger.Instance.Logger?.ZLogWarning(
          $"SerialPort [{Name} {GetTransportInfo()}] close failed before reinit；端口仍占用，参数可能沿用旧值");
      }
    }

    ApplySettings();
    ApplyTimeouts();

    SbLogger.Instance.Logger?.ZLogInformation(
      $"SerialPort [{Name} {GetTransportInfo()}] initialized: {_io.PortName} {BaudRate}bps");
  }

  /// <inheritdoc />
  public override string GetTransportInfo()
  {
    var parity = _io.Parity switch
    {
      Parity.None => 'N',
      Parity.Odd => 'O',
      Parity.Even => 'E',
      Parity.Mark => 'M',
      Parity.Space => 'S',
      _ => '?'
    };

    var stopBits = _io.StopBits switch
    {
      StopBits.None => "0",
      StopBits.One => "1",
      StopBits.Two => "2",
      StopBits.OnePointFive => "1.5",
      _ => "?"
    };

    return $"COM:{_io.PortName}:{_io.BaudRate}-{_io.DataBits}-{parity}-{stopBits}";
  }

  /// <inheritdoc />
  /// <remarks>
  ///   写超时（<see cref="WriteTimeout" /> &gt; 0）经 CTS 强制执行；超时/IO 异常后置故障并关闭端口，
  ///   拒绝后续写入（避免底层在途写与新写串帧）。调用方取消（<paramref name="ct" />）保持
  ///   <see cref="OperationCanceledException" /> 语义且不置故障。
  /// </remarks>
  /// <exception cref="InvalidOperationException">串口未连接或已故障。</exception>
  /// <exception cref="TimeoutException">写超时（链路已置故障并关闭）。</exception>
  public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
  {
    if (_faulted)
    {
      throw new InvalidOperationException(
        $"SerialPort [{Name} {GetTransportInfo()}] 已故障（上次写超时/IO 失败），拒绝继续写入；请重新 Connect。");
    }

    if (!IsConnected)
    {
      throw new InvalidOperationException($"SerialPort [{Name} {GetTransportInfo()}] 未连接，无法写入。");
    }

    var timeoutMs = _writeTimeout;
    using var timeoutCts = timeoutMs > 0
      ? CancellationTokenSource.CreateLinkedTokenSource(ct)
      : null;
    var token = ct;

    if (timeoutCts is not null)
    {
      timeoutCts.CancelAfter(timeoutMs);
      token = timeoutCts.Token;
    }

    try
    {
      await _io.WriteAsync(buffer, token).ConfigureAwait(false);
      await _io.FlushAsync(token).ConfigureAwait(false);
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
      throw; // 调用方取消：不算链路故障
    }
    catch (OperationCanceledException)
    {
      MarkFaulted(null, $"写超时（>{timeoutMs}ms）");
      throw new TimeoutException(
        $"SerialPort [{Name} {GetTransportInfo()}] 写超时（>{timeoutMs}ms）：底层写可能仍在飞行，"
        + "链路已置故障并关闭，拒绝后续写入以避免串帧。");
    }
    catch (TimeoutException ex)
    {
      MarkFaulted(ex, "写超时");
      throw;
    }
    catch (IOException ex)
    {
      MarkFaulted(ex, "写 IO 失败（疑似断链/拔插）");
      throw;
    }
    catch (UnauthorizedAccessException ex)
    {
      MarkFaulted(ex, "写无权限（疑似拔插/驱动异常）");
      throw;
    }

    DataSent(this, buffer);
  }

  /// <summary>把当前属性（端口名与串口参数）应用到串口 IO；端口必须已关闭。</summary>
  private void ApplySettings()
  {
    _io.PortName = PortName ?? string.Empty;
    _io.BaudRate = BaudRate;
    _io.Parity = Parity;
    _io.DataBits = DataBits;
    _io.StopBits = StopBits;
    _io.Handshake = Handshake;
  }

  /// <inheritdoc />
  protected override ValueTask<bool> ConnectCoreAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();

    if (IsConnected)
    {
      return ValueTaskCompat.FromResult(true);
    }

    // 显式重连：清除上次故障
    _faulted = false;

    // 先订阅再 Open，避免"连接即推送"的首帧滞留
    _io.DataReceived -= OnSerialDataReceived;
    _io.DataReceived += OnSerialDataReceived;

    // 打开前应用最新配置：Init 之后属性可能被改（换端口名、换波特率），否则会连到旧端口
    ApplySettings();

    // 打开前应用最新超时设置（Init 之后属性可能被调用方修改）
    ApplyTimeouts();

    try
    {
      _io.Open();
    }
    catch (Exception ex)
    {
      // 连接失败按 bool 契约返回 false，不向调用方抛异常
      _io.DataReceived -= OnSerialDataReceived;
      SbLogger.Instance.Logger?.ZLogError(ex, $"SerialPort [{Name} {GetTransportInfo()}] failed to open {PortName}");
      return ValueTaskCompat.FromResult(false);
    }

    if (_io.IsOpen)
    {
      SbLogger.Instance.Logger?.ZLogInformation(
        $"SerialPort [{Name} {GetTransportInfo()}] connected on {_io.PortName}");
      MarkConnected();
    }
    else
    {
      _io.DataReceived -= OnSerialDataReceived;
    }

    return ValueTaskCompat.FromResult(IsConnected);
  }

  /// <inheritdoc />
  protected override ValueTask DisconnectCoreAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();
    DisconnectCore();
    return ValueTaskCompat.CompletedTask;
  }

  /// <summary>断开并关闭端口（幂等；释放路径复用）。</summary>
  private void DisconnectCore()
  {
    _io.DataReceived -= OnSerialDataReceived;

    if (!IsConnected && !_faulted)
    {
      return;
    }

    _faulted = false;
    TryClose();
    MarkDisconnected();

    SbLogger.Instance.Logger?.ZLogInformation(
      $"SerialPort [{Name} {GetTransportInfo()}] disconnected from {_io.PortName}");
  }

  /// <inheritdoc />
  protected override ValueTask<bool> ReconnectCoreAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();
    return ConnectCoreAsync(ct);
  }

  #region 接收

  /// <summary>
  ///   串口 DataReceived 事件的处理器：把收到的字节写入环形缓冲区（订阅了事件即由基类派发）。
  ///   IO 类异常（拔插/驱动错误）视为链路失效：置故障并断开，避免上层等命令超时才感知。
  /// </summary>
  private void OnSerialDataReceived(object sender, SerialDataReceivedEventArgs e)
  {
    try
    {
      var length = _io.BytesToRead;
      if (length <= 0)
      {
        return;
      }

      using var temp = MemoryOwner<byte>.Allocate(length);
      MemoryMarshal.TryGetArray<byte>(temp.Memory, out var segment);
      var l = _io.Read(segment.Array!, 0, length);
      ReceiveData(temp.Span[..l]);
    }
    catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
    {
      MarkFaultedFromReceive(ex, "接收链路失效（疑似拔插/驱动异常）");
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogError(ex, $"SerialPort [{Name} {GetTransportInfo()}] unexpected error in DataReceived");
    }
  }

  #endregion

  #region 销毁

  /// <inheritdoc />
  protected override void OnDispose()
  {
    DisconnectCore();
    _io.Dispose();
  }

  #endregion

  #region 故障与关闭

  /// <summary>置链路故障：关闭端口（Close 失败也继续），再派发断开通知（只一次）。</summary>
  private void MarkFaulted(Exception? ex, string reason)
  {
    if (!TryMarkFaulted(ex, reason))
    {
      return;
    }

    TryClose();
    MarkDisconnected();
  }

  /// <summary>接收回调线程上的故障处理：只置标志并退订，关闭端口与断开通知交给线程池执行。</summary>
  /// <remarks>
  ///   不能在 <see cref="System.IO.Ports.SerialPort.DataReceived" /> 回调里同步关闭端口：
  ///   <c>SerialPort.Close()</c> 需要等内部事件循环退出，而当前回调正跑在该事件循环上，可能互等卡死。
  /// </remarks>
  private void MarkFaultedFromReceive(Exception? ex, string reason)
  {
    if (!TryMarkFaulted(ex, reason))
    {
      return;
    }

    _ = Task.Run(() =>
    {
      try
      {
        TryClose();
        MarkDisconnected();
      }
      catch (Exception closeEx)
      {
        SbLogger.Instance.Logger?.ZLogError(
          closeEx, $"SerialPort [{Name} {GetTransportInfo()}] 故障收尾失败");
      }
    });
  }

  /// <summary>置位故障标志并退订接收事件（只第一次生效）。</summary>
  /// <returns>本次调用是否为首次置故障。</returns>
  private bool TryMarkFaulted(Exception? ex, string reason)
  {
    if (_faulted)
    {
      return false;
    }

    _faulted = true;
    SbLogger.Instance.Logger?.ZLogError(ex, $"SerialPort [{Name} {GetTransportInfo()}] {reason}：置故障并关闭端口");
    _io.DataReceived -= OnSerialDataReceived;
    return true;
  }

  /// <summary>关闭端口并吞掉关闭异常（Windows 上 Close 可能抛；失败也必须继续断开流程）。</summary>
  private void TryClose()
  {
    try
    {
      if (_io.IsOpen)
      {
        _io.Close();
      }
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogDebug(ex, $"SerialPort [{Name} {GetTransportInfo()}] Close 失败（已忽略）");
    }
  }

  #endregion

  #region 配置项

  /// <summary>
  ///   串口名称（如 COM1、/dev/ttyUSB0）。
  /// </summary>
  public string? PortName { get; set; }

  /// <summary>
  ///   波特率，默认 9600。
  /// </summary>
  public int BaudRate { get; set; } = 9600;

  /// <summary>
  ///   校验位，默认 None。
  /// </summary>
  public Parity Parity { get; set; } = Parity.None;

  /// <summary>
  ///   数据位，默认 8。
  /// </summary>
  public int DataBits { get; set; } = 8;

  /// <summary>
  ///   停止位，默认 One。
  /// </summary>
  public StopBits StopBits { get; set; } = StopBits.One;

  /// <summary>
  ///   流控制，默认 None。
  /// </summary>
  public Handshake Handshake { get; set; } = Handshake.None;

  /// <summary>
  ///   DTR（数据终端就绪）信号。连接前设置时在打开端口后生效。
  /// </summary>
  public bool DtrEnable
  {
    get => _io.DtrEnable;
    set => _io.DtrEnable = value;
  }

  /// <summary>
  ///   RTS（请求发送）信号。连接前设置时在打开端口后生效。
  /// </summary>
  public bool RtsEnable
  {
    get => _io.RtsEnable;
    set => _io.RtsEnable = value;
  }

  /// <summary>
  ///   Break（中断）信号状态。连接前设置时在打开端口后生效。
  /// </summary>
  public bool BreakState
  {
    get => _io.BreakState;
    set => _io.BreakState = value;
  }

  /// <inheritdoc />
  /// <remarks>&lt;= 0 视为无限（-1），与 <see cref="System.IO.Ports.SerialPort" /> 语义对齐。</remarks>
  public override int ReadTimeout
  {
    get => _readTimeout;
    set
    {
      _readTimeout = value;
      if (IsConnected)
      {
        _io.ReadTimeout = value > 0 ? value : Timeout.Infinite;
      }
    }
  }

  /// <inheritdoc />
  /// <remarks>
  ///   &lt;= 0 视为无限（不强制写超时）。超时只对写路径生效；
  ///   超时后链路置故障，必须重新 <see cref="BaseTransport.ConnectAsync" />。
  /// </remarks>
  public override int WriteTimeout
  {
    get => _writeTimeout;
    set
    {
      _writeTimeout = value;
      if (IsConnected)
      {
        _io.WriteTimeout = value > 0 ? value : Timeout.Infinite;
      }
    }
  }

  // 超时自有字段：持有基类默认值 2000ms，端口打开/Init 时应用到串口 IO
  private int _readTimeout = 2000;
  private int _writeTimeout = 2000;

  /// <summary>把自有超时字段应用到串口 IO（&lt;=0 或 -1 表示无限）。</summary>
  private void ApplyTimeouts()
  {
    _io.ReadTimeout = _readTimeout > 0 ? _readTimeout : Timeout.Infinite;
    _io.WriteTimeout = _writeTimeout > 0 ? _writeTimeout : Timeout.Infinite;
  }

  #endregion
}
