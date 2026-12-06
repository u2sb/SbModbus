using System.Collections.Concurrent;
using System.Threading.Channels;
using SbModbus.Protocol.Modbus;
using SbModbus.Transports.Internal;
using SbModbus.Transports.Utils;
using CommunityToolkit.Diagnostics;

using SbModbus.Compatibility;

namespace SbModbus.Transports;

/// <summary>通用传输服务器：将任意 <see cref="ITransport" /> 包装为 <see cref="IModbusTransportServer" />，单会话（Sessions 只有 0 或 1 个元素），按 StationId 把解析后的帧路由到注册的 Channel。</summary>
/// <remarks>会话数据由服务器自己的主动读取循环消费（Peek/Advance）；未注册站号时不解析、不消费，字节留在环里，注册后从当前 Head 无缝续接。</remarks>
public class TransportServer : IModbusTransportServer
{
  private readonly ConcurrentDictionary<byte, ChannelWriter<ModbusFrameMessage>> _stationWriters = new();
  private TryParseFrameDelegate _frameParser;

  private volatile bool _isDisposed;

  // Dispose 门闩：并发调用只允许一个进入清理
  private int _disposeState;
  private volatile bool _isListening;

  // 主动读取循环：随 Start 创建，Stop/Dispose 取消
  private TransportReceiveLoop? _receiveLoop;

  // 用户已显式 Stop：传输此后自行重连也不路由、不派发会话事件
  private volatile bool _userStopped;

  /// <summary>创建通用传输服务器。</summary>
  /// <param name="transport">底层传输实例。</param>
  /// <param name="defaultFrameParser">默认帧解析器；<see langword="null" /> 时用 TCP 帧解析。</param>
  public TransportServer(ITransport transport, TryParseFrameDelegate? defaultFrameParser = null)
  {
    Guard.IsNotNull(transport);
    Transport = transport;
    _frameParser = defaultFrameParser ?? Protocol.Modbus.FrameParser.TryParseTcp;
    // 用参数而非虚属性 Transport：派生类（TransportServer<TTransport>）协变覆盖该属性时，
    // 其自动属性后备字段在基类构造期间尚未赋值，虚调用会取到 null
    transport.OnConnectStateChanged += OnTransportConnectStateChanged;
  }

  /// <summary>
  ///   当前使用的帧解析器。子类可在构造时设置默认解析器。
  /// </summary>
  protected TryParseFrameDelegate FrameParserDelegate
  {
    get => _frameParser;
    set => _frameParser = value;
  }

  /// <summary>
  ///   获取底层传输实例。
  ///   派生类可协变覆盖为更具体的传输类型（见 <see cref="TransportServer{TTransport}" />）。
  /// </summary>
  public virtual ITransport Transport { get; }

  /// <inheritdoc />
  public bool IsListening => _isListening;

  /// <inheritdoc />
  public int SessionCount => Transport.IsConnected ? 1 : 0;

  /// <inheritdoc />
  public TryParseFrameDelegate FrameParser
  {
    set
    {
      _frameParser = value;
      _receiveLoop?.Wake();
    }
  }

  /// <inheritdoc />
  public void RegisterStation(byte stationId, ChannelWriter<ModbusFrameMessage> writer)
  {
    _stationWriters[stationId] = writer;

    // 唤醒可能在等待注册条件的读取循环：注册后从当前 Head 立即续接已缓冲字节
    _receiveLoop?.Wake();
  }

  /// <inheritdoc />
  public void UnregisterStation(byte stationId)
  {
    _stationWriters.TryRemove(stationId, out _);
    _receiveLoop?.Wake();
  }

  /// <inheritdoc />
  public event Action<ITransport>? OnSessionConnected;

  /// <inheritdoc />
  public event Action<ITransport>? OnSessionDisconnected;

  /// <inheritdoc />
  public virtual async ValueTask StartAsync(CancellationToken ct = default)
  {
    ct.ThrowIfCancellationRequested();

    if (_isDisposed)
    {
      ThrowHelper.ThrowInvalidOperationException("Transport server has been disposed");
    }

    if (_isListening)
    {
      return;
    }

    _userStopped = false;

    try
    {
      Transport.Init();
      _isListening = await Transport.ConnectAsync(ct).ConfigureAwait(false);
    }
    catch
    {
      _userStopped = true;
      throw;
    }

    if (_isListening)
    {
      StartReceiveLoop();
    }
  }

  /// <inheritdoc />
  /// <remarks>先取消读取循环（幂等）再断开，避免停止期间继续路由；停止后 <c>_userStopped</c> 阻止传输自行重连再次开启路由。</remarks>
  public virtual async ValueTask StopAsync(CancellationToken ct = default)
  {
    ct.ThrowIfCancellationRequested();

    _userStopped = true;
    await StopReceiveLoopAsync().ConfigureAwait(false);

    try
    {
      if (Transport.IsConnected)
      {
        await Transport.DisconnectAsync(ct).ConfigureAwait(false);
      }
    }
    finally
    {
      _isListening = false;
    }
  }

  /// <inheritdoc />
  public virtual void Dispose()
  {
    if (Interlocked.Exchange(ref _disposeState, 1) != 0)
    {
      return;
    }

    _isDisposed = true;
    _userStopped = true;
    _isListening = false;

    try
    {
      _receiveLoop?.Dispose();
      _receiveLoop = null;

      try
      {
        Transport.OnConnectStateChanged -= OnTransportConnectStateChanged;
      }
      catch (Exception ex)
      {
        SbLogger.Instance.Logger?.ZLogWarning(ex, $"TransportServer[{GetType().Name}] unsubscribe failed during dispose");
      }

      try
      {
        // 同步 Dispose 无法等待 StopAsync：传输释放会关闭连接并唤醒接收路径
        Transport.Dispose();
      }
      catch (Exception ex)
      {
        SbLogger.Instance.Logger?.ZLogWarning(ex, $"TransportServer[{GetType().Name}] transport dispose failed");
      }
    }
    finally
    {
      _stationWriters.Clear();
      OnSessionConnected = null;
      OnSessionDisconnected = null;
      GC.SuppressFinalize(this);
    }
  }

  /// <summary>启动主动读取循环（幂等）。</summary>
  private void StartReceiveLoop()
  {
    if (_receiveLoop is not null)
    {
      return;
    }

    var loop = new TransportReceiveLoop(Transport, HasRegisteredStations, RouteWindow);
    _receiveLoop = loop;
    loop.Start();
  }

  /// <summary>停止主动读取循环并等待其退出（幂等）。</summary>
  private async ValueTask StopReceiveLoopAsync()
  {
    var loop = _receiveLoop;
    if (loop is null)
    {
      return;
    }

    _receiveLoop = null;
    await loop.StopAsync().ConfigureAwait(false);
    loop.Dispose();
  }

  private bool HasRegisteredStations() => !_stationWriters.IsEmpty;

  private int RouteWindow(ITransport transport, Sb.Extensions.System.Buffers.RingBufferMemory<byte> window) =>
    ModbusFrameRouter.Route(transport, window, _frameParser, _stationWriters);

  /// <summary>传输层连接状态变更时的处理。</summary>
  /// <remarks><see cref="_userStopped" /> 只拦新连接与自动重连方向：用户 StopAsync 后传输自行重连不会开启路由或派发 <see cref="OnSessionConnected" />；断开方向仍按会话语义派发（StopAsync 自身的断开通知一次）。</remarks>
  protected virtual void OnTransportConnectStateChanged(ITransport sender, bool connected)
  {
    if (_isDisposed)
    {
      return;
    }

    if (connected)
    {
      if (_userStopped || _isListening)
      {
        return;
      }

      _isListening = true;
      StartReceiveLoop();

      try
      {
        OnSessionConnected?.Invoke(Transport);
      }
      catch (Exception ex)
      {
        SbLogger.Instance.Logger?.ZLogError(ex, $"OnSessionConnected callback threw an exception");
      }

      return;
    }

    if (!_isListening)
    {
      return;
    }

    _isListening = false;

    try
    {
      OnSessionDisconnected?.Invoke(Transport);
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogError(ex, $"OnSessionDisconnected callback threw an exception");
    }
  }
}
