using System.IO.Pipes;
using SbModbus.Transports.Utils;
using CommunityToolkit.Diagnostics;

using SbModbus.Compatibility;

using CommunityToolkit.HighPerformance;

namespace SbModbus.PipeStream;

/// <summary>
///   命名管道服务端传输 — 创建命名管道并等待单个客户端连接，双向字节流通信。
///   <see cref="BaseTransport.DisconnectAsync" /> 仅断开当前客户端但保留服务器管道，可再次 <see cref="BaseTransport.ConnectAsync" /> 等待新客户端。
/// </summary>
/// <remarks>
///   读循环、CTS 生命周期与"断开只通知一次"由 <see cref="StreamTransportBase" /> 提供。
/// </remarks>
public sealed class NamedPipeServerTransport : StreamTransportBase, ITransport
{
  private NamedPipeServerStream? _stream;

  /// <summary>
  ///   管道名称（<see cref="Init" /> 前设置）。
  /// </summary>
  public string PipeName { get; set; } = "";

  /// <summary>
  ///   允许的服务器实例数上限，默认 1（单连接）。
  /// </summary>
  public int MaxServerInstances { get; set; } = 1;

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
  ///   重建服务器管道（`Init` 与重连核心共用）：停止旧读循环、释放旧流、静默复位状态，不派发任何通知。
  /// </summary>
  private void RecreateStream()
  {
    Guard.IsNotNullOrWhiteSpace(PipeName);

    // 重建介质：停止旧读循环、释放旧流、静默复位状态（Init 不对使用者派发任何通知）
    StopReadLoop();
    _stream?.Dispose();
    ResetToDisconnected();
    _stream = new NamedPipeServerStream(PipeName, PipeDirection.InOut, MaxServerInstances,
      PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

    SbLogger.Instance.Logger?.ZLogInformation($"NamedPipeServer [{Name} {GetTransportInfo()}] initialized");
  }

  /// <summary>
  ///   异步等待客户端连接。
  ///   失败返回 <see langword="false" />（原因已记录日志）；调用方取消异常透传。
  /// </summary>
  /// <param name="ct">取消令牌。</param>
  protected override async ValueTask<bool> ConnectCoreAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();
    Guard.IsNotNull(_stream);

    try
    {
      await _stream.WaitForConnectionAsync(ct).ConfigureAwait(false);
    }
    catch (OperationCanceledException)
    {
      throw;
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogError(ex, $"NamedPipeServer [{Name} {GetTransportInfo()}] failed to wait for connection");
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
  ///   重连：断开当前客户端后重新等待连接（保留服务器管道）。
  /// </summary>
  /// <remarks>
  ///   拆除必须静默：断开核心会经 <c>MarkDisconnected</c> 作废仲裁门里的在飞操作，而当前这次重连正是在飞操作，
  ///   作废会取消自己的令牌，重连必然以取消结束。拆除不派发断开通知，连接成功后由连接路径派发已连接通知。
  /// </remarks>
  protected override async ValueTask<bool> ReconnectCoreAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();

    TeardownSilently();
    return await ConnectCoreAsync(ct).ConfigureAwait(false);
  }

  /// <summary>静默拆掉当前客户端连接（停止读循环、断开管道、复位状态），不派发任何通知；供重连核心使用。</summary>
  private void TeardownSilently()
  {
    StopReadLoop();

    try
    {
      if (_stream is { IsConnected: true })
      {
        _stream.Disconnect();
      }
    }
    catch (Exception ex)
    {
      // 对端已关闭时 Disconnect 可能抛：重连仍要继续等待新客户端
      SbLogger.Instance.Logger?.ZLogDebug(ex, $"NamedPipeServer [{Name} {GetTransportInfo()}] disconnect warning");
    }

    ResetToDisconnected();
  }

  /// <inheritdoc />
  public override string GetTransportInfo() => $"NPS:{PipeName}";

  /// <inheritdoc />
  public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
  {
    Guard.IsNotNull(_stream);

    await _stream.WriteAsync(buffer, ct).ConfigureAwait(false);
    DataSent(this, buffer);
  }

  /// <summary>
  ///   断开清理：停止读循环，断开当前客户端连接但保留服务器管道（之后可再次等待连接）。
  /// </summary>
  protected override void OnDisconnectedCore()
  {
    base.OnDisconnectedCore();

    try
    {
      // 断开当前客户端连接但保留服务器管道，之后可再次 WaitForConnection
      _stream?.Disconnect();
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogDebug(ex, $"NamedPipeServer [{Name} {GetTransportInfo()}] disconnect warning");
    }

    SbLogger.Instance.Logger?.ZLogDebug($"NamedPipeServer [{Name} {GetTransportInfo()}] client disconnected");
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
