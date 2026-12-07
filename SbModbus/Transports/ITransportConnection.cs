using SbModbus.Compatibility;

namespace SbModbus.Transports;

/// <summary>
/// 传输连接管理接口。
/// 定义传输层的连接生命周期、基本属性和异步操作。
/// </summary>
/// <remarks>
/// <para>
/// 连接恢复策略按介质不同（默认不引入新的自动重连）：TCP/UDS 的底层自动重连在传输层被关闭，
/// 显式重连统一由 <see cref="BaseTransport" /> 的仲裁门控制（用户断开后不自动爬起）；UDP 无连接级重连；
/// 串口写超时/IO 异常会置故障关端口，需显式 <see cref="ReconnectAsync" />；管道需重建流/重新等待连接；
/// 文件/共享内存为介质自恢复。服务端 <c>StopAsync</c> 后即使底层传输自行重连也不路由，必须重新 <c>StartAsync</c>。
/// 完整矩阵见 <c>docs/transports.md</c> 的“重连”一节。
/// </para>
/// <para>
/// 实现 <see cref="BaseTransport" /> 的传输：<see cref="ConnectAsync" /> / <see cref="DisconnectAsync" /> 是正常操作，
/// 进入前作废在飞重连后直接执行核心，不与门禁合并；只有 <see cref="ReconnectAsync" /> 经过仲裁门
/// （多个调用方共享一条传输时单飞、强制取消、代次作废）。派生类实现
/// <c>ConnectCoreAsync</c> / <c>DisconnectCoreAsync</c> / <c>ReconnectCoreAsync</c>，核心方法内不得再调用这三个公开入口。
/// 直接实现本接口（不继承 <see cref="BaseTransport" />）的类型不受影响。
/// </para>
/// <para>
/// 取消令牌：<see cref="ReconnectAsync" /> 中 owner 的令牌进入核心，等待者的令牌只结束自己的等待；
/// "调用方取消"透传 <see cref="OperationCanceledException" />，内部生命周期取消 / 失败返回 <see langword="false" />；
/// 强制取消（含释放）时 owner 以取消结束、等待者得到 <see langword="false" />。
/// <see cref="ConnectAsync" /> / <see cref="DisconnectAsync" /> 的令牌只进入各自核心
/// （内部网络实现的 Disconnect 暂无 ct 重载，此时仅进入前检查），且不等待在飞重连：
/// 在传输事件回调内调用也直接执行。
/// </para>
/// </remarks>
public interface ITransportConnection
{
  /// <summary>
  ///   获取传输实例的名称。
  /// </summary>
  public string Name { get; }

  /// <summary>
  ///   获取一个值，该值指示传输是否已建立连接。
  /// </summary>
  public bool IsConnected { get; }

  /// <summary>
  ///   获取或设置读取超时时间（毫秒）。
  /// </summary>
  public int ReadTimeout { get; set; }

  /// <summary>
  ///   获取或设置写入超时时间（毫秒）。
  /// </summary>
  public int WriteTimeout { get; set; }

  /// <summary>
  /// 初始化传输资源。在调用 <see cref="ConnectAsync" /> 前必须调用此方法。
  /// </summary>
  public void Init();

  /// <summary>
  ///   异步建立连接。
  /// </summary>
  /// <param name="ct">取消令牌。</param>
  /// <returns>
  ///   如果连接成功，则为 <see langword="true" />；否则为 <see langword="false" />（原因已记录日志）。
  ///   调用方取消（<see cref="OperationCanceledException" />）正常透传。
  /// </returns>
  public ValueTask<bool> ConnectAsync(CancellationToken ct = default);

  /// <summary>
  ///   异步断开连接并清理资源。
  /// </summary>
  /// <param name="ct">取消令牌。</param>
  /// <returns>表示异步操作的任务。</returns>
  public ValueTask DisconnectAsync(CancellationToken ct = default);

  /// <summary>
  ///   异步重新建立连接。
  /// </summary>
  /// <param name="ct">取消令牌。</param>
  /// <returns>
  ///   如果重连成功，则为 <see langword="true" />；否则为 <see langword="false" />（原因已记录日志）。
  ///   调用方取消（<see cref="OperationCanceledException" />）正常透传。
  /// </returns>
  public ValueTask<bool> ReconnectAsync(CancellationToken ct = default);

  /// <summary>
  ///   获取传输层描述信息，用于日志记录和诊断。
  /// </summary>
  /// <returns>格式化的传输层描述字符串，如 <c>"TCP:192.168.1.1:502"</c>。</returns>
  public string GetTransportInfo();
}

