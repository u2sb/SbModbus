using System.IO.Pipes;
using SbModbus.Transports.Utils;
using CommunityToolkit.Diagnostics;

using SbModbus.Compatibility;

using CommunityToolkit.HighPerformance;

namespace SbModbus.PipeStream;

/// <summary>
///   匿名管道传输 — 通用匿名管道（句柄传递模型）的传输封装，控制台（stdin/stdout 重定向）为特例入口。
///   匿名管道为单向，双向通信需一对管道（读 + 写），该类封装"读流 + 写流"两个 <see cref="Stream" />。
///   三种构造入口：
///   <list type="bullet">
///     <item><see cref="CreateServerPipe" />：通用·父进程（服务端）侧，返回传输实例与子进程句柄字符串</item>
///     <item><see cref="CreateClientPipe" />：通用·子进程（客户端）侧，用服务端传递的句柄构造</item>
///     <item><see cref="FromConsole" />：控制台特例，从重定向的标准输入/输出构造</item>
///   </list>
/// </summary>
/// <remarks>
///   读循环、CTS 生命周期与"断开只通知一次"由 <see cref="StreamTransportBase" /> 提供。
/// </remarks>
public sealed class AnonymousPipeTransport : StreamTransportBase, ITransport
{
  private readonly bool _leaveOpen;
  private readonly Stream _readStream;
  private readonly string _transportInfo;
  private readonly Stream _writeStream;

  /// <summary>
  ///   通用构造：注入一对流（读流 + 写流）组合为双向通道。
  /// </summary>
  /// <param name="readStream">读流（对端写入的数据）</param>
  /// <param name="writeStream">写流（本端写入的数据）</param>
  /// <param name="leaveOpen">为 true 时 Dispose 不关闭注入的流</param>
  public AnonymousPipeTransport(Stream readStream, Stream writeStream, bool leaveOpen = false)
    : this(readStream, writeStream, "ANONPIPE", leaveOpen)
  {
  }

  /// <summary>
  ///   带传输描述的内部构造（供静态工厂使用）。
  /// </summary>
  private AnonymousPipeTransport(Stream readStream, Stream writeStream, string transportInfo, bool leaveOpen)
  {
    Guard.IsNotNull(readStream);
    Guard.IsNotNull(writeStream);

    _readStream = readStream;
    _writeStream = writeStream;
    _transportInfo = transportInfo;
    _leaveOpen = leaveOpen;
  }

  /// <inheritdoc />
  protected override Stream? ReadStream => _readStream;

  /// <inheritdoc />
  public override void Init()
  {
    ThrowIfConnectionBusy(nameof(Init));

    // 流已注入，无需初始化；仅校验可用性
    if (!_readStream.CanRead || !_writeStream.CanWrite)
    {
      ThrowHelper.ThrowInvalidOperationException("注入的流必须支持读取（读流）与写入（写流）。");
    }
  }

  /// <inheritdoc />
  public override string GetTransportInfo() => _transportInfo;

  /// <inheritdoc />
  public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
  {
    await _writeStream.WriteAsync(buffer, ct).ConfigureAwait(false);
    await _writeStream.FlushAsync(ct).ConfigureAwait(false);
    DataSent(this, buffer);
  }

  /// <inheritdoc />
  protected override ValueTask<bool> ConnectCoreAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();

    if (IsConnected)
    {
      return ValueTaskCompat.FromResult(true);
    }

    // 匿名管道构造即就绪，连接仅启动读循环；流已关闭（Dispose 后）则不可再连接
    if (!_readStream.CanRead || !_writeStream.CanWrite)
    {
      SbLogger.Instance.Logger?.ZLogWarning($"AnonymousPipe [{Name} {GetTransportInfo()}] streams are closed, cannot connect");
      return ValueTaskCompat.FromResult(false);
    }

    MarkConnected();
    return ValueTaskCompat.FromResult(true);
  }

  /// <inheritdoc />
  protected override ValueTask DisconnectCoreAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();

    if (!IsMarkedDisconnected)
    {
      // 先置断开标志再停读循环：读循环 finally 检测到已断开即跳过通知
      MarkDisconnected();
    }

    return ValueTaskCompat.CompletedTask;
  }

  /// <inheritdoc />
  protected override ValueTask<bool> ReconnectCoreAsync(CancellationToken ct)
  {
    ct.ThrowIfCancellationRequested();

    // 匿名管道流关闭后无法重建，不支持重连
    SbLogger.Instance.Logger?.ZLogWarning($"AnonymousPipe [{Name} {GetTransportInfo()}] does not support reconnect");
    return ValueTaskCompat.FromResult(false);
  }

  /// <summary>
  ///   断开清理：停止读循环并关闭流（<c>_leaveOpen</c> 为 true 时保留注入的流）。
  /// </summary>
  protected override void OnDisconnectedCore()
  {
    base.OnDisconnectedCore();

    if (!_leaveOpen)
    {
      CloseStream(_readStream);
      CloseStream(_writeStream);
    }
  }

  /// <summary>
  ///   通用·服务端（父进程）入口：创建一对匿名管道，返回传输实例与子进程句柄字符串。
  ///   调用方负责将句柄传给子进程（命令行参数或环境变量），子进程用 <see cref="CreateClientPipe" /> 打开。
  ///   跨进程场景：子进程启动（<c>Process.Start</c>，句柄经继承传递）后，
  ///   调用方应调用 <see cref="DisposeLocalClientHandleCopies" /> 释放服务端持有的客户端句柄副本。
  ///   同进程配对（<see cref="CreateClientPipe" /> 在同一进程打开句柄）时不要调用，句柄由客户端流接管。
  /// </summary>
  /// <returns>传输实例、子进程读句柄、子进程写句柄</returns>
  public static (AnonymousPipeTransport Transport, string ReadHandle, string WriteHandle) CreateServerPipe()
  {
    // 子进程写、父进程读
    var serverRead = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
    // 父进程写、子进程读
    var serverWrite = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);

    var readHandle = serverWrite.GetClientHandleAsString(); // 子进程用 In 方向打开此句柄读取
    var writeHandle = serverRead.GetClientHandleAsString(); // 子进程用 Out 方向打开此句柄写入

    var transport = new AnonymousPipeTransport(serverRead, serverWrite, "ANONPIPE:server", false);
    return (transport, readHandle, writeHandle);
  }

  /// <summary>
  ///   跨进程场景专用：子进程启动（句柄经继承传递到子进程句柄表）后调用，
  ///   释放服务端持有的客户端句柄副本，防止句柄泄漏。
  ///   同进程配对（<see cref="CreateClientPipe" /> 在同一进程打开句柄）时不要调用。
  /// </summary>
  public void DisposeLocalClientHandleCopies()
  {
    if (_readStream is AnonymousPipeServerStream readServer)
    {
      readServer.DisposeLocalCopyOfClientHandle();
    }

    if (_writeStream is AnonymousPipeServerStream writeServer)
    {
      writeServer.DisposeLocalCopyOfClientHandle();
    }
  }

  /// <summary>
  ///   通用·客户端（子进程）入口：用服务端传递的句柄字符串构造传输。
  /// </summary>
  /// <param name="readHandle">读句柄（对应服务端写管道）</param>
  /// <param name="writeHandle">写句柄（对应服务端读管道）</param>
  /// <returns>匿名管道传输实例</returns>
  public static AnonymousPipeTransport CreateClientPipe(string readHandle, string writeHandle)
  {
    Guard.IsNotNullOrWhiteSpace(readHandle);
    Guard.IsNotNullOrWhiteSpace(writeHandle);

    var clientRead = new AnonymousPipeClientStream(PipeDirection.In, readHandle);
    var clientWrite = new AnonymousPipeClientStream(PipeDirection.Out, writeHandle);
    return new AnonymousPipeTransport(clientRead, clientWrite, "ANONPIPE:client", false);
  }

  /// <summary>
  ///   控制台特例：当前软件被外部进程调起且标准流被重定向时，
  ///   从 <c>Console.OpenStandardInput()</c> / <c>Console.OpenStandardOutput()</c> 构造传输。
  ///   本质仍是"读流 + 写流"注入，仅流的来源不同。
  /// </summary>
  /// <returns>匿名管道传输实例</returns>
  /// <exception cref="InvalidOperationException">标准输入/输出未被重定向</exception>
  public static AnonymousPipeTransport FromConsole()
  {
    if (!Console.IsInputRedirected || !Console.IsOutputRedirected)
    {
      throw new InvalidOperationException("标准输入/输出未被重定向，无法建立控制台管道通信。");
    }

    return new AnonymousPipeTransport(Console.OpenStandardInput(), Console.OpenStandardOutput(), "ANONPIPE:console",
      false);
  }

  /// <inheritdoc />
  protected override void OnDispose()
  {
    StopReadLoop(); // 只取消（不在停止路径等待，避免自等待）

    // 释放注入的读流：管道 ReadAsync 不一定响应取消令牌，靠关闭流唤醒读循环
    if (!_leaveOpen)
    {
      CloseStream(_readStream);
      CloseStream(_writeStream);
    }

    // 读流已释放/已取消后，有界等待读循环退出（等待放在 Dispose）
    WaitReadLoopForDispose();
  }

  /// <summary>
  ///   关闭流并吞掉关闭异常。
  /// </summary>
  private static void CloseStream(Stream stream)
  {
    try
    {
      stream.Dispose();
    }
    catch (Exception ex)
    {
      SbLogger.Instance.Logger?.ZLogDebug(ex, $"AnonymousPipe stream dispose warning");
    }
  }
}
