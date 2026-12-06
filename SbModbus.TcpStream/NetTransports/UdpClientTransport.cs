using System.Net;
using SbModbus.Transports.Utils;
using SbModbus.TcpStream.NetCore;
using CommunityToolkit.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;

using SbModbus.Compatibility;

namespace SbModbus.TcpStream;

/// <summary>UDP 客户端传输。</summary>
/// <remarks>
///   接收常开：每个数据报直接写入本传输的接收环并触发一次带远端地址的事件；
///   报文边界只存在于事件中，需要边界的协议应在回调内同步处理或复制。
/// </remarks>
public class UdpClientTransport : BaseTransport, ITransport
{
  private BestUdpClient? _client;

  /// <summary>创建 UDP 客户端传输（真实套接字）。</summary>
  public UdpClientTransport()
  {
  }

  /// <inheritdoc />
  public override bool IsConnected => _client?.IsRunning ?? false;

  /// <inheritdoc />
  public override void Init()
  {
    ThrowIfConnectionBusy(nameof(Init));

    if (_client is not null)
    {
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
      ReceiveCapacity = Math.Max(options.ReceiveCapacity, options.BufferSize);
    }

    var clientOptions = new UdpClientOptions
    {
      BufferSize = options?.BufferSize ?? 8192,
      ReceiveBufferSize = options?.ReceiveBufferSize ?? 0,
      WriteTimeoutMs = options?.WriteTimeoutMs ?? 0
    };

    _client = new BestUdpClient(new IPEndPoint(RemoteAddress, RemotePort), clientOptions, ReceiveSink);

    SbLogger.Instance.Logger?.ZLogInformation(
      $"UdpClient [{Name} {GetTransportInfo()}] initialized: {RemoteAddress}:{RemotePort}");
  }

  /// <inheritdoc />
  public override string GetTransportInfo() => $"UDP:{RemoteAddress}:{RemotePort}";

  /// <inheritdoc />
  public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
  {
    var client = _client;
    Guard.IsNotNull(client);

    await client.SendAsync(buffer, ct).ConfigureAwait(false);
    DataSent(this, buffer);
  }

  /// <summary>启动 UDP 客户端；失败返回 <see langword="false" />（原因已记录日志）。</summary>
  /// <param name="ct">取消令牌。</param>
  protected override async ValueTask<bool> ConnectCoreAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();

    var client = _client;
    if (client is null)
    {
      SbLogger.Instance.Logger?.ZLogWarning($"UdpClient [{Name} {GetTransportInfo()}] not initialized, call Init() first");
      return false;
    }

    if (IsConnected)
    {
      return true;
    }

    ClearBuffer();
    SetState(TransportState.Connecting);

    try
    {
      await client.StartAsync().ConfigureAwait(false);
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
      SetState(TransportState.Disconnected);
      throw;
    }
    catch (Exception e)
    {
      SbLogger.Instance.Logger?.ZLogError($"UdpClient [{Name} {GetTransportInfo()}] failed to start", e);
      SetState(TransportState.Disconnected);
      return false;
    }

    if (IsConnected)
    {
      ConnectStateChanged(this, true);
    }
    else
    {
      SetState(TransportState.Disconnected);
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

    SbLogger.Instance.Logger?.ZLogDebug($"UdpClient [{Name} {GetTransportInfo()}] disconnecting");
    await client.StopAsync().ConfigureAwait(false);

    if (!IsConnected)
    {
      ConnectStateChanged(this, false);
    }
  }

  /// <inheritdoc />
  protected override async ValueTask<bool> ReconnectCoreAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();

    if (_client is null)
    {
      return false;
    }

    await DisconnectCoreAsync(ct).ConfigureAwait(false);
    return await ConnectCoreAsync(ct).ConfigureAwait(false);
  }

  /// <inheritdoc />
  protected override void OnDispose()
  {
    var client = _client;
    if (client is not null)
    {
      TaskObservation.Observe(client.StopAsync(), (Microsoft.Extensions.Logging.ILogger?)SbLogger.Instance.Logger ?? NullLogger.Instance,
        "UDP client stop");
    }
  }

  /// <inheritdoc />
  protected override async ValueTask OnDisposedAsync()
  {
    var client = _client;
    if (client is not null)
    {
      await client.DisposeAsync().ConfigureAwait(false);
    }
  }

  #region 配置

  /// <summary>UDP 客户端配置；须在 <see cref="Init" /> 前设置。</summary>
  public UdpClientTransportOptions? Options { get; set; }

  /// <summary>本地终结点（未启动时为 null）。</summary>
  public IPEndPoint? LocalEndPoint => _client?.LocalEndPoint;

  /// <summary>远程服务器 IP 地址。</summary>
  public IPAddress? RemoteAddress { get; set; }

  /// <summary>远程服务器端口。</summary>
  public ushort RemotePort { get; set; }

  #endregion
}
