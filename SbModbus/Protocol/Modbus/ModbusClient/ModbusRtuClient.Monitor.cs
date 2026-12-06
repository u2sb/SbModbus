using System.Buffers.Binary;
using System.Threading.Channels;
using Sb.Extensions.System.Buffers;
using SbModbus.Transports;
using SbModbus.Transports.Utils;
using SbModbus.Transports.Utils.Checks;

using SbModbus.Compatibility;

namespace SbModbus.Protocol.Modbus.ModbusClient;

/// <summary>
///   Modbus RTU 客户端（经典族）的监听模式实现（多主站旁听）。
///   监听方法只在 <see cref="ModbusRtuClient" /> 上提供，<see cref="ModbusTcpClient" /> 无此 API。
///   观察帧以协议自己的 <see cref="ModbusResponse" /> 表示：请求方向 Status=Requesting，响应方向 Status=Success。
/// </summary>
/// <remarks>
///   监听资源在 <see cref="StartMonitor" /> 中一次性创建，Active 模式零开销；监听订阅主链路接收事件，在回调内直接在当前事件的只读窗口上增量解析，只把残帧复制到本地
///   carry 缓冲；不改动接收设置、不消费主缓冲，可与主消费者同时工作。
/// </remarks>
public partial class ModbusRtuClient
{
  /// <summary>
  ///   Modbus RTU 协议消息的最大帧长（字节）：读响应约 255，写多寄存器约 255。
  ///   用于监听残帧防护：超过该长度仍无法解析即视为坏帧流（缓冲区防爆上限）。
  /// </summary>
  private const int MaxFrameLength = 256;

  /// <summary>
  ///   停止监听时等待后台循环退出的上限（毫秒）。用轮询式有界等待而非同步
  ///   <see cref="Task.Wait(TimeSpan)" />，避免 .NET 11 上完成/超时竞态抛未处理 IOException。
  /// </summary>
  private const int MonitorLoopStopWaitMs = 2000;

  private Channel<(ObservedDirection Direction, ModbusResponse Response)>? _frameQueue;

  private volatile bool _monitorActive;
  private CancellationTokenSource? _monitorCts;
  private Task? _monitorTask;      // 分发循环（帧队列、过滤、回调 / Channel）。
  private Channel<ModbusResponse>? _observedFramesChannel;

  // 残帧缓冲：只保存未消费尾部（RTU 最大帧 256 字节）
  private readonly byte[] _carry = new byte[MaxFrameLength];

  // 跨段/跨事件拼接缓冲：carry + 当前段头，最多两帧长
  private readonly byte[] _scratch = new byte[MaxFrameLength * 2];

  private int _carryLength;

  // 协议方向推断器（未决请求配对表）
  private Dictionary<(byte StationId, byte FunctionCode), DateTimeOffset>? _pendingRequests;

  /// <summary>
  ///   是否正在监听。
  /// </summary>
  public bool IsMonitoring { get; private set; }

  /// <summary>
  ///   观察帧流（Channel 消费方式）。<see cref="StartMonitor" /> 后非 null；<see cref="StopMonitor" /> 后置空。
  ///   用 <c>await foreach (var r in client.ObservedFrames!.ReadAllAsync(ct))</c> 异步消费。
  /// </summary>
  public ChannelReader<ModbusResponse>? ObservedFrames => _observedFramesChannel?.Reader;

  /// <summary>
  ///   站号过滤：返回 true 才分发（null = 全放行）。对回调与 Channel 两种消费方式统一生效。
  /// </summary>
  public Predicate<ModbusResponse>? StationFilter { get; set; }

  /// <summary>
  ///   未决请求配对的 TTL（毫秒），默认 500。超时条目视为新请求。
  /// </summary>
  public int PendingRequestTtlMs { get; set; } = 500;

  /// <summary>
  ///   是否启用长度特征辅助方向判定（读请求固定 8 字节 vs 读响应可变），默认 true。
  /// </summary>
  public bool UseLengthHint { get; set; } = true;

  /// <summary>
  ///   观察帧回调（所有帧，含 Unknown 方向）。
  /// </summary>
  public event ModbusObservedHandler? OnFrameObserved;

  /// <summary>
  ///   观察帧回调（仅 Request 方向）。
  /// </summary>
  public event ModbusObservedHandler? OnRequestObserved;

  /// <summary>
  ///   观察帧回调（仅 Response 方向）。
  /// </summary>
  public event ModbusObservedHandler? OnResponseObserved;

  /// <summary>
  ///   启动监听：检查启动条件（幂等、已绑定传输），通过后一次性创建监听资源。
  ///   监听订阅主链路接收事件，在回调内直接在当前事件的只读窗口上增量解析，只把残帧复制到本地 carry：
  ///   不消费主缓冲、也不直接读取传输接收环，因此可与主消费者（请求-响应循环、共享连接上的其他客户端）同时工作。
  /// </summary>
  /// <exception cref="InvalidOperationException">未绑定传输。</exception>
  /// <exception cref="ObjectDisposedException">传输已释放。</exception>
  public void StartMonitor()
  {
    // 1. 幂等：已监听直接返回
    if (IsMonitoring)
    {
      return;
    }

    if (ModbusTransport is null)
    {
      throw new InvalidOperationException("Cannot start Monitor: transport is not bound.");
    }

    // ── 条件通过：一次性创建监听资源（此前 Active 模式零分配）──
    _pendingRequests = new Dictionary<(byte, byte), DateTimeOffset>();
    _frameQueue = Channel.CreateUnbounded<(ObservedDirection, ModbusResponse)>();
    _observedFramesChannel = Channel.CreateUnbounded<ModbusResponse>();
    _monitorCts = new CancellationTokenSource();
    _monitorActive = true;
    _carryLength = 0;

    ModbusTransport.OnDataReceived += OnTransportDataReceived;

    var ct = _monitorCts.Token;
    _monitorTask = Task.Run(() => MonitorDispatchLoopAsync(ct));
    IsMonitoring = true;

    SbLogger.Instance.Logger?.ZLogInformation($"ModbusRtuClient monitor started");
  }

  /// <summary>
  ///   停止监听：取消分发循环、退订接收事件、完成 Channel、等待循环退出、释放监听资源。
  /// </summary>
  public void StopMonitor()
  {
    if (!IsMonitoring)
    {
      return;
    }

    _monitorActive = false;
    IsMonitoring = false;

    if (ModbusTransport is not null)
    {
      ModbusTransport.OnDataReceived -= OnTransportDataReceived;
    }

    _monitorCts?.Cancel();

    _frameQueue?.Writer.TryComplete();
    _observedFramesChannel?.Writer.TryComplete();

    WaitMonitorLoop(_monitorTask);

    _monitorCts?.Dispose();
    _monitorCts = null;
    _monitorTask = null;
    _frameQueue = null;
    _observedFramesChannel = null;
    _pendingRequests = null;
    _carryLength = 0;

    OnFrameObserved = null;
    OnRequestObserved = null;
    OnResponseObserved = null;

    SbLogger.Instance.Logger?.ZLogInformation($"ModbusRtuClient monitor stopped");
  }

  private static void WaitMonitorLoop(Task? task)
  {
    if (task is null)
    {
      return;
    }

    // 与 StreamTransportBase.WaitReadLoopForDispose 同因：同步有限 Task.Wait 会向目标任务注册
    // SetOnInvokeMres 完成动作，超时与完成竞态时 .NET 11 可能在完成线程上抛未处理 IOException
    // （句柄无效）并终止进程。复用轮询式有界等待：不注册完成动作、仍最多等 2s。
    if (!TransportDisposeWait.WaitBounded(task, MonitorLoopStopWaitMs))
    {
      SbLogger.Instance.Logger?.ZLogDebug($"Monitor loop exit timed out");
    }
  }

  /// <summary>接收事件回调：把新增区间追加到本地累积缓冲并增量解析（在接收线程内同步完成，不阻塞、不跨 await）。</summary>
  private void OnTransportDataReceived(ITransport sender, DataReceivedEventArgs e)
  {
    if (!_monitorActive || _frameQueue is null || _pendingRequests is null)
    {
      return;
    }

    try
    {
      ProcessSegment(e.Data.First.Span);
      if (!e.Data.Second.IsEmpty)
      {
        ProcessSegment(e.Data.Second.Span);
      }
    }
    catch (Exception ex)
    {
      // 单块解析失败不终止监听：丢弃本地残帧后继续下一块
      _carryLength = 0;
      SbLogger.Instance.Logger?.ZLogError(ex, $"ModbusRtuClient monitor failed to parse a received chunk");
    }
  }

  /// <summary>
  ///   处理一段新增字节：carry 为空时直接在该段上解析（零拷贝）；仅当 carry 非空（跨事件残帧或上一段尾部）
  ///   时把 carry 与段头拼进 scratch，解析出跨边界帧后其余字节继续直读。
  /// </summary>
  private void ProcessSegment(ReadOnlySpan<byte> span)
  {
    while (!span.IsEmpty)
    {
      if (_carryLength == 0)
      {
        ParseObservedSpan(span);
        return;
      }

      var take = Math.Min(span.Length, MaxFrameLength);
      _carry.AsSpan(0, _carryLength).CopyTo(_scratch);
      span[..take].CopyTo(_scratch.AsSpan(_carryLength));
      var joinedLength = _carryLength + take;
      span = span[take..];
      _carryLength = 0;
      ParseObservedSpan(_scratch.AsSpan(0, joinedLength));
    }
  }

  /// <summary>
  ///   在连续窗口上循环解析：成功帧经方向推断转换为协议 Response 后进入内部帧队列；
  ///   未消费尾部写回 carry 等待下一段拼接；坏帧按帧长跳过，超过最大帧长仍不可解析时逐字节重新对齐。
  /// </summary>
  private void ParseObservedSpan(ReadOnlySpan<byte> span)
  {
    var queue = _frameQueue;
    var pending = _pendingRequests;
    if (!_monitorActive || queue is null || pending is null)
    {
      return;
    }

    var remaining = span;

    while (true)
    {
      var before = remaining.Length;
      var parsed = TryParseObservedRtuFrame(ref remaining, out var raw);

      if (parsed)
      {
        var direction = InferDirection(raw, pending);
        if (direction != ObservedDirection.Unknown || raw.IsRequestLike)
        {
          // 请求/响应均投递（ModbusResponse 可承载请求与响应）；Unknown 且不像请求则不投递
          var response = ConvertToResponse(raw, direction);
          queue.Writer.TryWrite((direction, response));
        }

        continue;
      }

      if (remaining.Length < before)
      {
        continue; // 坏帧已跳过，继续解析后续帧
      }

      // 残帧：保留在本地缓冲等待拼接，但不能超过协议最大帧长。
      // 若剩余未消费数据已超过 MaxFrameLength 仍无法解析，说明头部是坏帧流（垃圾或错位），
      // 跳过 1 字节重新对齐（consumed 在循环后统一提交），防止残帧永久占住缓冲导致无界增长。
      if (remaining.Length > MaxFrameLength)
      {
        remaining = remaining[1..];
        continue;
      }

      break; // 正常残帧：保留在本地缓冲，等待下一块拼接
    }

    if (remaining.IsEmpty)
    {
      _carryLength = 0;
      return;
    }

    remaining.CopyTo(_carry);
    _carryLength = remaining.Length;
  }

  /// <summary>
  ///   解析一帧 RTU 帧（双向：请求 / 响应 / 异常响应），CRC 校验失败即坏帧跳过。
  /// </summary>
  private static bool TryParseObservedRtuFrame(ref ReadOnlySpan<byte> buffer, out RawObservedRtuFrame raw)
  {
    raw = default;
    var span = buffer;
    if (span.Length < 4)
    {
      return false; // 数据不足（残帧）
    }

    var slaveId = span[0];
    var rawFc = span[1];
    var isException = (rawFc & 0x80) != 0;
    var fc = (byte)(rawFc & 0x7F);

    int totalLength;
    if (isException)
    {
      totalLength = 5; // 地址 + FC|0x80 + 异常码 + CRC(2)
    }
    else if (IsReadFunction(fc))
    {
      // 读请求 8 字节；读响应为地址 + FC + 字节数 + 数据 + CRC（可变长度）。
      // 无法仅凭头部确定请求还是响应，先按长度试探：
      //   8 字节 = 读请求（地址 + FC + 起始地址 + 数量 + CRC）
      //   不小于 5 字节且第 3 字节为字节数 = 读响应
      if (span.Length < 5)
      {
        return false;
      }

      if (span[2] == 0 && span[3] == 0)
      {
        // 请求：起始地址(2) + 数量(2) + CRC(2)，共 8 字节。
        totalLength = 8;
      }
      else
      {
        // 响应：字节数(1) + 数据 + CRC(2)
        var byteCount = span[2];
        totalLength = 3 + byteCount + 2;
      }
    }
    else if (fc is (byte)ModbusFunctionCode.WriteSingleCoil or (byte)ModbusFunctionCode.WriteSingleRegister)
    {
      // 写单线圈/写单寄存器：请求与响应同为 8 字节（echo）
      totalLength = 8;
    }
    else
    {
      // 写多线圈/写多寄存器（FC15/16）：响应为 8 字节（echo），请求为可变长（地址+FC+起始+数量+字节数+数据+CRC）
      // 先按 8 字节响应试探（CRC 强验证），失败再按 byteCount 解析请求
      if (span.Length >= 8 &&
          ModbusCrc16.CalculateCrc16(span[..6]) == BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(6, 2)))
      {
        totalLength = 8;
      }
      else if (span.Length >= 9)
      {
        var byteCount = span[6];
        totalLength = 7 + byteCount + 2; // 非法 byteCount 由后续 CRC 校验兜底（超长残帧走跳过路径）
      }
      else
      {
        return false; // 数据不足（残帧）
      }
    }

    if (span.Length < totalLength)
    {
      return false; // 数据不足（残帧）
    }

    var frame = span[..totalLength];
    var crc = ModbusCrc16.CalculateCrc16(frame[..(totalLength - 2)]);
    var receivedCrc = BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(totalLength - 2, 2));
    if (crc != receivedCrc)
    {
      // 坏帧：跳过该帧继续解析
      buffer = buffer[totalLength..];
      return false;
    }

    raw = new RawObservedRtuFrame
    {
      SlaveId = slaveId,
      FunctionCode = fc,
      IsExceptionFrame = isException,
      TotalLength = totalLength,
      IsRequestLike = !isException && IsReadFunction(fc) && totalLength == 8,
      Frame = frame.ToArray()
    };

    buffer = buffer[totalLength..];
    return true;
  }

  private static bool IsReadFunction(byte fc) =>
    fc is (byte)ModbusFunctionCode.ReadCoils
      or (byte)ModbusFunctionCode.ReadDiscreteInputs
      or (byte)ModbusFunctionCode.ReadHoldingRegisters
      or (byte)ModbusFunctionCode.ReadInputRegisters;

  /// <summary>方向推断：异常帧为 Response；命中未决请求为 Response；否则为 Request 并记录到未决表。</summary>
  private ObservedDirection InferDirection(in RawObservedRtuFrame raw,
    Dictionary<(byte, byte), DateTimeOffset> pending)
  {
    if (raw.IsExceptionFrame)
    {
      return ObservedDirection.Response;
    }

    var key = (raw.SlaveId, raw.FunctionCode);
    var now = DateTimeOffset.Now;

    // 命中未决请求且未过期：Response。
    if (pending.TryGetValue(key, out var timestamp))
    {
      if (now - timestamp <= TimeSpan.FromMilliseconds(PendingRequestTtlMs))
      {
        pending.Remove(key);
        return ObservedDirection.Response;
      }

      pending.Remove(key); // 过期条目清理
    }

    // 长度特征辅助：读请求固定 8 字节，读响应可变——响应帧直接判 Response（不入表）
    if (UseLengthHint && IsReadFunction(raw.FunctionCode) && !raw.IsRequestLike)
    {
      return ObservedDirection.Response;
    }

    // 否则视为请求，入表（容量上限防恶意流量：满时移除最旧，线性扫描无 LINQ 分配）
    if (pending.Count >= 1024)
    {
      var oldestKey = pending.Keys.First();
      var oldestTime = DateTimeOffset.MaxValue;
      foreach (var kv in pending)
      {
        if (kv.Value < oldestTime)
        {
          oldestTime = kv.Value;
          oldestKey = kv.Key;
        }
      }

      pending.Remove(oldestKey);
    }

    pending[key] = now;
    return ObservedDirection.Request;
  }

  /// <summary>原始帧转协议 Response（请求方向 Status=Requesting，响应方向 Status=Success）。</summary>
  private static ModbusResponse ConvertToResponse(in RawObservedRtuFrame raw, ObservedDirection direction)
  {
    var response = new ModbusResponse
    {
      SlaveId = raw.SlaveId,
      FunctionCode = (ModbusFunctionCode)raw.FunctionCode,
      Status = direction == ObservedDirection.Request
        ? ModbusResponse.ResponseStatus.Requesting
        : ModbusResponse.ResponseStatus.Success
    };

    var frame = raw.Frame.AsSpan();
    // 请求：地址+FC+起始地址(2)+数量(2)/数据(2)+CRC；响应：地址+FC+字节数(1)+数据+CRC；异常：地址+FC|0x80+异常码+CRC
    if (raw.IsExceptionFrame)
    {
      response.ExceptionCode = (ModbusExceptionCode)frame[2];
      response.Message = $"Observed Modbus exception response, code=0x{frame[2]:X2}";
      response.Data = [];
    }
    else if (IsReadFunction(raw.FunctionCode))
    {
      if (raw.TotalLength == 8)
      {
        // 读请求：起始地址(2) + 数量(2)
        response.StartingAddress = BinaryPrimitives.ReadUInt16BigEndian(frame.Slice(2, 2));
        response.Quantity = BinaryPrimitives.ReadUInt16BigEndian(frame.Slice(4, 2));
      }
      else
      {
        // 读响应：字节数(1) + 数据
        var byteCount = frame[2];
        response.Data = frame.Slice(3, byteCount).ToArray();
      }
    }
    else
    {
      // 写帧：FC05/06 请求与响应同为 8 字节 echo（地址+FC+起始+值+CRC）；
      // FC15/16 响应为 8 字节 echo（地址+FC+起始+数量+CRC），请求为可变长（地址+FC+起始+数量+字节数+数据+CRC）
      response.StartingAddress = BinaryPrimitives.ReadUInt16BigEndian(frame.Slice(2, 2));
      if (raw.TotalLength == 8)
      {
        // echo：值（FC05/06）或数量（FC15/16 响应），统一按 Data 承载
        response.Data = frame.Slice(4, 2).ToArray();
      }
      else
      {
        // FC15/16 请求：数量 + 实际数据字节
        response.Quantity = BinaryPrimitives.ReadUInt16BigEndian(frame.Slice(4, 2));
        response.Data = frame.Slice(7, frame[6]).ToArray();
      }
    }

    return response;
  }

  /// <summary>分发循环（后台线程）：从内部帧队列取帧，经站号过滤后写入 Channel，并按方向调用回调。</summary>
  private async Task MonitorDispatchLoopAsync(CancellationToken ct)
  {
    var queue = _frameQueue;
    if (queue is null)
    {
      return;
    }

    await foreach (var (direction, response) in queue.Reader.ReadAllAsync(ct).ConfigureAwait(false))
    {
      if (!_monitorActive)
      {
        break;
      }

      if (StationFilter is not null && !StationFilter(response))
      {
        continue;
      }

      _observedFramesChannel?.Writer.TryWrite(response);

      try
      {
        OnFrameObserved?.Invoke(this, response);
        switch (direction)
        {
          case ObservedDirection.Request:
            OnRequestObserved?.Invoke(this, response);
            break;
          case ObservedDirection.Response:
            OnResponseObserved?.Invoke(this, response);
            break;
        }
      }
      catch (Exception ex)
      {
        SbLogger.Instance.Logger?.ZLogError(ex, $"Observed frame callback threw an exception");
      }
    }
  }

  /// <summary>
  ///   监听方向（内部中间态）：Request / Response / Unknown（写 echo 歧义）。用于分发回调与内部帧队列。
  /// </summary>
  private enum ObservedDirection
  {
    Unknown = 0,
    Request = 1,
    Response = 2
  }

  /// <summary>
  ///   已解析的原始 RTU 帧（内部解析中间态，未定方向）。
  /// </summary>
  private readonly struct RawObservedRtuFrame
  {
    public byte SlaveId { get; init; }
    public byte FunctionCode { get; init; }
    public bool IsExceptionFrame { get; init; }
    public bool IsRequestLike { get; init; }
    public int TotalLength { get; init; }
    public byte[] Frame { get; init; }
  }
}
