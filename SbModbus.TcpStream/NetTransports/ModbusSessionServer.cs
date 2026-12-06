using System.Collections.Concurrent;
using System.Threading.Channels;
using Sb.Extensions.System.Buffers;
using SbModbus.Protocol.Modbus;
using SbModbus.Transports.Internal;
using SbModbus.Transports.Utils;

using SbModbus.Compatibility;

namespace SbModbus.TcpStream;

/// <summary>
///   协议服务器内部引擎：组合公开的会话服务器门面，为每个会话建立独立主动读取循环，并把解析出的 Modbus 帧按站号路由。
///   未注册任何站号时不解析、不消费，字节留在各会话接收环里，注册后从当前 Head 无缝续接。
/// </summary>
internal sealed class ModbusSessionServer : IModbusTransportServer
{
  private readonly Func<ISessionServerFacade> _factory;
  private readonly SemaphoreSlim _lifecycleGate = new(1, 1);

  // 会话到读取循环的映射（键为会话传输实例）
  private readonly ConcurrentDictionary<ITransport, TransportReceiveLoop> _sessionLoops = new();
  private readonly ConcurrentDictionary<byte, ChannelWriter<ModbusFrameMessage>> _stationWriters = new();

  private TryParseFrameDelegate _frameParser;
  private ISessionServerFacade? _server;

  private volatile bool _isDisposed;
  private volatile bool _isListening;

  /// <summary>创建会话服务器引擎。</summary>
  /// <param name="factory">会话服务器门面工厂（每次启动新建）。</param>
  /// <param name="defaultFrameParser">默认帧解析器。</param>
  public ModbusSessionServer(Func<ISessionServerFacade> factory, TryParseFrameDelegate defaultFrameParser)
  {
    _factory = factory;
    _frameParser = defaultFrameParser;
  }

  /// <inheritdoc />
  public bool IsListening => _isListening && (_server?.IsListening ?? false);

  /// <inheritdoc />
  public int SessionCount => _server?.SessionCount ?? 0;

  /// <summary>实际监听端点；未启动 / 已停止为 <see langword="null" />。</summary>
  public System.Net.IPEndPoint? LocalEndPoint => _server?.LocalEndPoint;

  /// <inheritdoc />
  public TryParseFrameDelegate FrameParser
  {
    set
    {
      _frameParser = value;
      WakeAllLoops();
    }
  }

  /// <inheritdoc />
  public void RegisterStation(byte stationId, ChannelWriter<ModbusFrameMessage> writer)
  {
    _stationWriters[stationId] = writer;
    WakeAllLoops();
  }

  /// <inheritdoc />
  public void UnregisterStation(byte stationId)
  {
    _stationWriters.TryRemove(stationId, out _);
    WakeAllLoops();
  }

  /// <inheritdoc />
  public event Action<ITransport>? OnSessionConnected;

  /// <inheritdoc />
  public event Action<ITransport>? OnSessionDisconnected;

  /// <inheritdoc />
  public async ValueTask StartAsync(CancellationToken ct = default)
  {
    ct.ThrowIfCancellationRequested();

    if (_isDisposed)
    {
      throw new InvalidOperationException("Transport server has been disposed");
    }

    await _lifecycleGate.WaitAsync(ct).ConfigureAwait(false);
    try
    {
      if (_isListening)
      {
        return;
      }

      var server = _factory();
      server.OnSessionConnected += HandleSessionConnected;
      server.OnSessionDisconnected += HandleSessionDisconnected;
      _server = server;

      try
      {
        await server.StartAsync(ct).ConfigureAwait(false);
      }
      catch
      {
        server.OnSessionConnected -= HandleSessionConnected;
        server.OnSessionDisconnected -= HandleSessionDisconnected;
        _server = null;
        server.Dispose();
        throw;
      }

      _isListening = true;
      SbLogger.Instance.Logger?.ZLogInformation($"Session transport server started: {GetType().Name}");
    }
    finally
    {
      _lifecycleGate.Release();
    }
  }

  /// <inheritdoc />
  public async ValueTask StopAsync(CancellationToken ct = default)
  {
    ct.ThrowIfCancellationRequested();
    await _lifecycleGate.WaitAsync(ct).ConfigureAwait(false);
    try
    {
      var server = _server;
      _server = null;
      _isListening = false;

      if (server is null)
      {
        return;
      }

      server.OnSessionConnected -= HandleSessionConnected;
      server.OnSessionDisconnected -= HandleSessionDisconnected;

      await server.StopAsync(ct).ConfigureAwait(false);

      await StopAllLoopsAsync().ConfigureAwait(false);
      server.Dispose();

      SbLogger.Instance.Logger?.ZLogInformation($"Session transport server stopped: {GetType().Name}");
    }
    finally
    {
      _lifecycleGate.Release();
    }
  }

  /// <inheritdoc />
  public void Dispose()
  {
    if (_isDisposed)
    {
      return;
    }

    _isDisposed = true;
    _isListening = false;

    var server = _server;
    _server = null;

    if (server is not null)
    {
      server.OnSessionConnected -= HandleSessionConnected;
      server.OnSessionDisconnected -= HandleSessionDisconnected;
      try
      {
        server.Dispose();
      }
      catch (Exception ex)
      {
        SbLogger.Instance.Logger?.ZLogWarning(ex, $"Session transport server dispose failed");
      }
    }

    foreach (var kv in _sessionLoops)
    {
      if (_sessionLoops.TryRemove(kv.Key, out var loop))
      {
        loop.Dispose();
      }
    }

    _stationWriters.Clear();
    OnSessionConnected = null;
    OnSessionDisconnected = null;

    GC.SuppressFinalize(this);
  }

  private bool HasRegisteredStations() => !_stationWriters.IsEmpty;

  private int RouteWindow(ITransport transport, RingBufferMemory<byte> window) =>
    ModbusFrameRouter.Route(transport, window, _frameParser, _stationWriters);

  private void WakeAllLoops()
  {
    foreach (var kv in _sessionLoops)
    {
      kv.Value.Wake();
    }
  }

  private void HandleSessionConnected(ITransport transport)
  {
    if (_isDisposed || _server is null)
    {
      return;
    }

    var loop = new TransportReceiveLoop(transport, HasRegisteredStations, RouteWindow);
    if (!_sessionLoops.TryAdd(transport, loop))
    {
      loop.Dispose();
      return;
    }

    loop.Start();
    SbLogger.Instance.Logger?.ZLogDebug($"Session read loop started: {transport.GetTransportInfo()}");

    try
    {
      OnSessionConnected?.Invoke(transport);
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogError(ex, $"OnSessionConnected callback threw an exception");
    }
  }

  private void HandleSessionDisconnected(ITransport transport)
  {
    if (_sessionLoops.TryRemove(transport, out var loop))
    {
      _ = StopLoopAsync(loop);
    }

    try
    {
      OnSessionDisconnected?.Invoke(transport);
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogError(ex, $"OnSessionDisconnected callback threw an exception");
    }
  }

  private static async Task StopLoopAsync(TransportReceiveLoop loop)
  {
    try
    {
      await loop.StopAsync().ConfigureAwait(false);
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogWarning(ex, $"Session read loop stop failed");
    }
    finally
    {
      loop.Dispose();
    }
  }

  private async ValueTask StopAllLoopsAsync()
  {
    foreach (var key in _sessionLoops.Keys.ToArray())
    {
      if (!_sessionLoops.TryRemove(key, out var loop))
      {
        continue;
      }

      await StopLoopAsync(loop).ConfigureAwait(false);
    }
  }
}
