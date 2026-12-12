using System.Buffers.Binary;

using SbModbus.Protocol.Modbus.ModbusClient;
using SbModbus.Transports;

namespace SbModbus.Tool.Connections;

/// <summary>Modbus 主站会话：把库客户端的读写收敛成寄存器/线圈两种形态。</summary>
/// <remarks>传输由通道持有并负责连接，客户端只负责成帧与收发；本类不启动读循环，避免抢走客户端的数据。</remarks>
internal sealed class ModbusMasterSession : IModbusMasterSession, IDisposable
{
  private readonly ITransport _transport;

  // 取基类而不是接口：页面请求超时要落到客户端的读/写超时属性，接口没有暴露这两个属性。
  private readonly BaseModbusClient _client;

  /// <summary>页面请求超时要落到客户端每次交换的读等待时间，设置与请求必须成对，不能和轮询交错。</summary>
  private readonly SemaphoreSlim _exchangeGate = new(1, 1);

  private int _requestTimeoutMs;

  /// <summary>创建会话。</summary>
  /// <param name="channelId">通道标识。</param>
  /// <param name="transport">已连接的传输。</param>
  /// <param name="client">库客户端。</param>
  public ModbusMasterSession(Guid channelId, ITransport transport, BaseModbusClient client)
  {
    ChannelId = channelId;
    _transport = transport;
    _client = client;
  }

  /// <inheritdoc />
  public Guid ChannelId { get; }

  /// <inheritdoc />
  public bool IsOpen => _transport.IsConnected;

  /// <inheritdoc />
  public int RequestTimeoutMs
  {
    get => Volatile.Read(ref _requestTimeoutMs);
    set => Volatile.Write(ref _requestTimeoutMs, value);
  }

  /// <inheritdoc />
  public BaseModbusClient Client => _client;

  /// <inheritdoc />
  public async ValueTask<bool[]> ReadBitsAsync(int unitId, int address, int count, bool discreteInputs,
    CancellationToken ct = default)
  {
    var bits = await ExchangeAsync(
      token => discreteInputs
        ? _client.ReadDiscreteInputsAsync(unitId, address, count, token)
        : _client.ReadCoilsAsync(unitId, address, count, token),
      ct).ConfigureAwait(false);

    // 客户端返回位视图（Length 为点数，LSB0），展开成布尔数组。
    var values = new bool[bits.Length];
    for (var i = 0; i < values.Length; i++)
    {
      values[i] = bits[i];
    }

    return values;
  }

  /// <inheritdoc />
  public async ValueTask<ushort[]> ReadRegistersAsync(int unitId, int address, int count, bool inputRegisters,
    CancellationToken ct = default)
  {
    var data = await ExchangeAsync(
      token => inputRegisters
        ? _client.ReadInputRegistersAsync(unitId, address, count, token)
        : _client.ReadHoldingRegistersAsync(unitId, address, count, token),
      ct).ConfigureAwait(false);

    var span = data.Span;
    var values = new ushort[span.Length / 2];
    for (var i = 0; i < values.Length; i++)
    {
      values[i] = BinaryPrimitives.ReadUInt16BigEndian(span.Slice(i * 2, 2));
    }

    return values;
  }

  /// <inheritdoc />
  public ValueTask WriteSingleRegisterAsync(int unitId, int address, ushort value, CancellationToken ct = default) =>
    ExchangeAsync(token => _client.WriteSingleRegisterAsync(unitId, address, value, true, token), ct);

  /// <inheritdoc />
  public ValueTask WriteMultipleRegistersAsync(int unitId, int address, ushort[] values, CancellationToken ct = default)
  {
    var bytes = new byte[values.Length * 2];
    for (var i = 0; i < values.Length; i++)
    {
      BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(i * 2, 2), values[i]);
    }

    return ExchangeAsync(token => _client.WriteMultipleRegistersAsync(unitId, address, bytes, token), ct);
  }

  /// <inheritdoc />
  public ValueTask WriteSingleCoilAsync(int unitId, int address, bool value, CancellationToken ct = default) =>
    ExchangeAsync(token => _client.WriteSingleCoilAsync(unitId, address, value, token), ct);

  /// <inheritdoc />
  public ValueTask WriteMultipleCoilsAsync(int unitId, int address, bool[] values, CancellationToken ct = default)
  {
    // 库要求位打包字节，位序为低地址位在前。
    var packed = new byte[(values.Length + 7) / 8];
    for (var i = 0; i < values.Length; i++)
    {
      if (values[i])
      {
        packed[i / 8] |= (byte)(1 << (i % 8));
      }
    }

    return ExchangeAsync(token => _client.WriteMultipleCoilsAsync(unitId, address, values.Length, packed, token), ct);
  }

  /// <inheritdoc />
  public void Dispose()
  {
    _client.Dispose();
    _exchangeGate.Dispose();
  }

  /// <summary>按页面设定的请求超时执行一次交换；设置与调用在同一把锁内完成。</summary>
  /// <typeparam name="T">交换返回值类型。</typeparam>
  /// <param name="exchange">交换操作。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>交换结果。</returns>
  private async ValueTask<T> ExchangeAsync<T>(Func<CancellationToken, ValueTask<T>> exchange, CancellationToken ct)
  {
    await _exchangeGate.WaitAsync(ct).ConfigureAwait(false);
    try
    {
      ApplyRequestTimeout();
      return await exchange(ct).ConfigureAwait(false);
    }
    finally
    {
      _exchangeGate.Release();
    }
  }

  /// <summary>按页面设定的请求超时执行一次交换；设置与调用在同一把锁内完成。</summary>
  /// <param name="exchange">交换操作。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>交换任务。</returns>
  private async ValueTask ExchangeAsync(Func<CancellationToken, ValueTask> exchange, CancellationToken ct)
  {
    await _exchangeGate.WaitAsync(ct).ConfigureAwait(false);
    try
    {
      ApplyRequestTimeout();
      await exchange(ct).ConfigureAwait(false);
    }
    finally
    {
      _exchangeGate.Release();
    }
  }

  /// <summary>把页面请求超时写进客户端；客户端每次交换都会读取这两个属性。</summary>
  private void ApplyRequestTimeout()
  {
    var timeout = RequestTimeoutMs;
    if (timeout <= 0)
    {
      return;
    }

    _client.ReadTimeout = timeout;
    _client.WriteTimeout = timeout;
  }
}
