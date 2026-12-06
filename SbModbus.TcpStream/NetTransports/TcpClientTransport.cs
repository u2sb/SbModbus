using System.Net;
using SbModbus.Transports.Utils;
using SbModbus.TcpStream.NetCore;
using SbModbus.TcpStream.NetCore.Events;
using CommunityToolkit.Diagnostics;

using SbModbus.Compatibility;

namespace SbModbus.TcpStream;

/// <summary>TCP 客户端传输。</summary>
/// <remarks>
///   接收常开：连接建立后 socket 数据直接写入本传输的接收环，主动消费用
///   <see cref="BaseTransport.OpenReader" /> 的 <c>PeekAsync</c> / <c>Advance</c>。
/// </remarks>
public class TcpClientTransport : BaseTransport, ITransport
{
  private BestTcpClient? _client;

  /// <summary>创建 TCP 客户端传输（真实套接字）。</summary>
  public TcpClientTransport()
  {
  }

  /// <inheritdoc />
  public override bool IsConnected => _client?.IsConnected ?? false;

  /// <inheritdoc />
  public override void Init()
  {
    ThrowIfConnectionBusy(nameof(Init));

    if (_client is not null)
    {
      Unsubscribe();
      _client.Dispose();
      _client = null;
    }

    if (RemoteAddress is null)
    {
      return;
    }

    var options = Options;
    options?.Validate();

    if (options is not null)
    {
      ReceiveCapacity = options.ReceiveCapacity;
    }

    var clientOptions = new TcpClientOptions
    {
      BufferSize = options?.BufferSize ?? 8192,
      ConnectTimeoutMs = options?.ConnectTimeoutMs ?? 3000,
      NoDelay = options?.NoDelay ?? true,
      IdleTimeoutMs = options?.IdleTimeoutMs ?? 0,
      WriteTimeoutMs = options?.WriteTimeoutMs ?? WriteTimeout,
      KeepAlive = options?.KeepAlive ?? true,
      KeepAliveTime = options?.KeepAliveTime ?? 30,
      KeepAliveInterval = options?.KeepAliveInterval ?? 10,
      KeepAliveProbes = options?.KeepAliveProbes ?? 3
    };

    _client = new BestTcpClient(RemoteAddress, RemotePort, clientOptions, ReceiveSink);
    _client.OnStateChanged += OnClientStateChanged;
    _client.OnConnected += OnClientConnected;

    SbLogger.Instance.Logger?.ZLogInformation(
      $"TcpClient [{Name} {GetTransportInfo()}] initialized: {RemoteAddress}:{RemotePort}");
  }

  /// <inheritdoc />
  public override string GetTransportInfo() => $"TCP:{RemoteAddress}:{RemotePort}";

  /// <inheritdoc />
  public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
  {
    var client = _client;
    Guard.IsNotNull(client);

    await client.SendAsync(buffer, ct).ConfigureAwait(false);
    DataSent(this, buffer);
  }

  /// <summary>连接网络客户端；失败返回 <see langword="false" />（原因已记录日志）。</summary>
  /// <param name="ct">取消令牌。</param>
  protected override async ValueTask<bool> ConnectCoreAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();
    var client = _client;
    Guard.IsNotNull(client);

    if (IsConnected)
    {
      return true;
    }

    // 新连接前清掉上一连接的残留；在连接前清空避免与接收循环竞争。
    ClearBuffer();

    try
    {
      await client.ConnectAsync(ct).ConfigureAwait(false);
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
      throw;
    }
    catch (Exception e)
    {
      SbLogger.Instance.Logger?.ZLogError($"TcpClient [{Name} {GetTransportInfo()}] failed to connect", e);
      return false;
    }

    return IsConnected;
  }

  /// <inheritdoc />
  protected override async ValueTask DisconnectCoreAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();
    var client = _client;
    if (client is null || !IsConnected)
    {
      return;
    }

    SbLogger.Instance.Logger?.ZLogDebug($"TcpClient [{Name} {GetTransportInfo()}] disconnecting");
    await client.DisconnectAsync().ConfigureAwait(false);
  }

  /// <inheritdoc />
  protected override async ValueTask<bool> ReconnectCoreAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();
    var client = _client;
    if (client is null)
    {
      return false;
    }

    try
    {
      await client.ReconnectAsync(ct).ConfigureAwait(false);
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
      throw;
    }
    catch (Exception e)
    {
      SbLogger.Instance.Logger?.ZLogError($"TcpClient [{Name} {GetTransportInfo()}] failed to reconnect", e);
      return false;
    }

    return IsConnected;
  }

  /// <summary>连接状态回调：Connected / Disconnected 走布尔通知，中间态只推进 <see cref="TransportState" />。</summary>
  private void OnClientStateChanged(object? sender, ConnectionStateChangedEventArgs e)
  {
    switch (e.NewState)
    {
      case ConnectionState.Connected:
        ConnectStateChanged(this, true);
        break;
      case ConnectionState.Disconnected:
        ConnectStateChanged(this, false);
        break;
      case ConnectionState.Connecting:
        SetState(TransportState.Connecting);
        break;
      case ConnectionState.Disconnecting:
        SetState(TransportState.Disconnecting);
        break;
    }
  }

  private void OnClientConnected(object? sender, EventArgs e) =>
    SbLogger.Instance.Logger?.ZLogInformation($"TcpClient [{Name} {GetTransportInfo()}] connected");

  private void Unsubscribe()
  {
    if (_client is null)
    {
      return;
    }

    _client.OnStateChanged -= OnClientStateChanged;
    _client.OnConnected -= OnClientConnected;
  }

  /// <inheritdoc />
  protected override void OnDispose()
  {
    Unsubscribe();
    _client?.Dispose();
  }

  /// <inheritdoc />
  protected override async ValueTask OnDisposedAsync()
  {
    if (_client is not null)
    {
      await _client.DisposeAsync().ConfigureAwait(false);
    }
  }

  #region 配置

  /// <summary>网络客户端配置；须在 <see cref="Init" /> 前设置。</summary>
  public TcpClientTransportOptions? Options { get; set; }

  /// <summary>本地终结点（未连接时为 null）。</summary>
  public IPEndPoint? LocalEndPoint => _client?.LocalEndPoint;

  /// <summary>远程服务器 IP 地址。</summary>
  public IPAddress? RemoteAddress { get; set; }

  /// <summary>远程服务器端口。</summary>
  public ushort RemotePort { get; set; }

  #endregion
}
