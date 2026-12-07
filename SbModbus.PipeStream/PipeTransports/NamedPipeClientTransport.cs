using System.IO.Pipes;
using SbModbus.Transports.Utils;
using CommunityToolkit.Diagnostics;

using SbModbus.Compatibility;

using CommunityToolkit.HighPerformance;

namespace SbModbus.PipeStream;

/// <summary>命名管道客户端传输：连接同机命名管道服务器，双向字节流通信。</summary>
/// <remarks>
///   用法与 <c>TcpClientTransport</c> 一致：配置后依次调用 <see cref="Init" /> 与 <see cref="BaseTransport.ConnectAsync" />。
///   读循环、CTS 生命周期与「断开只通知一次」由 <see cref="StreamTransportBase" /> 提供。
/// </remarks>
public sealed class NamedPipeClientTransport : StreamTransportBase, ITransport
{
  private NamedPipeClientStream? _stream;

  /// <summary>
  ///   管道名称（<see cref="Init" /> 前设置）。
  /// </summary>
  public string PipeName { get; set; } = "";

  /// <summary>
  ///   服务器名，默认 "." 表示本机。
  /// </summary>
  public string ServerName { get; set; } = ".";

  /// <summary>
  ///   连接超时（毫秒），默认 3000。
  /// </summary>
  public int ConnectTimeoutMs { get; set; } = 3000;

  /// <summary>
  ///   读循环缓冲区大小，默认 4096。
  /// </summary>
  public int BufferSize { get; set; } = 4096;

  /// <inheritdoc />
  protected override Stream? ReadStream => _stream;

  /// <inheritdoc />
  protected override int ReadBufferSize => BufferSize;

  /// <inheritdoc />
  public override bool IsConnected => !IsMarkedDisconnected && _stream is not null;

  /// <inheritdoc />
  public override void Init()
  {
    ThrowIfConnectionBusy(nameof(Init));
    RecreateStream();
  }

  /// <summary>
  ///   重建管道流（`Init` 与重连核心共用）：停止旧读循环、释放旧流、静默复位状态，不派发任何通知。
  /// </summary>
  private void RecreateStream()
  {
    Guard.IsNotNullOrWhiteSpace(PipeName);

    // 重建介质：停止旧读循环、释放旧流、静默复位状态（Init 不对使用者派发任何通知）
    StopReadLoop();
    _stream?.Dispose();
    ResetToDisconnected();
    _stream = new NamedPipeClientStream(ServerName, PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);

    SbLogger.Instance.Logger?.ZLogInformation($"NamedPipeClient [{Name} {GetTransportInfo()}] initialized");
  }

  /// <summary>
  ///   异步连接。
  ///   失败/超时返回 <see langword="false" />（原因已记录日志）；调用方取消异常透传。
  /// </summary>
  /// <param name="ct">取消令牌。</param>
  protected override async ValueTask<bool> ConnectCoreAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();
    Guard.IsNotNull(_stream);

    using var timeoutCts = ConnectTimeoutMs > 0
      ? CancellationTokenSource.CreateLinkedTokenSource(ct)
      : null;
    timeoutCts?.CancelAfter(ConnectTimeoutMs);

    try
    {
      await _stream.ConnectAsync(timeoutCts?.Token ?? ct).ConfigureAwait(false);
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
      throw;
    }
    catch (Exception e)
    {
      SbLogger.Instance.Logger?.ZLogError($"NamedPipeClient [{Name} {GetTransportInfo()}] failed to connect", e);
      return false;
    }

    MarkConnected();
    return true;
  }

  /// <inheritdoc />
  protected override ValueTask DisconnectCoreAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();

    if (!IsMarkedDisconnected)
    {
      MarkDisconnected();
    }

    return ValueTaskCompat.CompletedTask;
  }

  /// <summary>
  ///   重连：NamedPipeClientStream 不支持重连，内部重建流后重新连接。
  /// </summary>
  /// <remarks>
  ///   拆除必须静默：断开核心会经 <c>MarkDisconnected</c> 作废仲裁门里的在飞操作，而当前这次重连正是在飞操作，
  ///   作废会取消自己的令牌，重连必然以取消结束。拆除不派发断开通知，连接成功后由连接路径派发已连接通知。
  /// </remarks>
  protected override async ValueTask<bool> ReconnectCoreAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();

    // 走内部重建（不能调 Init：连接中调用 Init 会被守卫拒绝）
    RecreateStream();
    return await ConnectCoreAsync(ct).ConfigureAwait(false);
  }

  /// <inheritdoc />
  public override string GetTransportInfo() => $"NP:{ServerName}\\{PipeName}";

  /// <inheritdoc />
  public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
  {
    Guard.IsNotNull(_stream);

    await _stream.WriteAsync(buffer, ct).ConfigureAwait(false);
    DataSent(this, buffer);
  }

  /// <summary>
  ///   断开清理：停止读循环并释放当前管道流（下次 <see cref="Init" /> 会重建）。
  /// </summary>
  protected override void OnDisconnectedCore()
  {
    base.OnDisconnectedCore();
    _stream?.Dispose();
  }

  /// <inheritdoc />
  protected override void OnDispose()
  {
    StopReadLoop(); // 只取消（不在停止路径等待，避免自等待）
    _stream?.Dispose(); // 关闭流唤醒读循环（管道 ReadAsync 不一定响应取消令牌）
    _stream = null;
    WaitReadLoopForDispose(); // 有界等待读循环退出（等待放在 Dispose）
  }
}
