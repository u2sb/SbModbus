using CommunityToolkit.Diagnostics;
using Microsoft.Extensions.Logging;

using SbModbus.Compatibility;

namespace SbModbus.Transports.NetCore;

/// <summary>TCP/UDS 客户端配置。构造期校验并按值使用，运行期修改不生效。</summary>
internal sealed class TcpClientOptions
{
  /// <summary>单次接收可写的最大字节数（同时是 ring 连续段请求上限）。</summary>
  public int BufferSize { get; set; } = 8192;

  /// <summary>连接超时（毫秒），0 表示不超时。</summary>
  public int ConnectTimeoutMs { get; set; } = 3000;

  /// <summary>禁用 Nagle 算法。</summary>
  public bool NoDelay { get; set; } = true;

  /// <summary>空闲超时（毫秒），0 表示不检测。</summary>
  public int IdleTimeoutMs { get; set; }

  /// <summary>发送超时（毫秒），0 表示不超时。</summary>
  public int WriteTimeoutMs { get; set; } = 30_000;

  /// <summary>启用 TCP KeepAlive。</summary>
  public bool KeepAlive { get; set; } = true;

  /// <summary>KeepAlive 空闲时间（秒）。</summary>
  public int KeepAliveTime { get; set; } = 30;

  /// <summary>KeepAlive 探测间隔（秒）。</summary>
  public int KeepAliveInterval { get; set; } = 10;

  /// <summary>KeepAlive 最大探测次数。</summary>
  public int KeepAliveProbes { get; set; } = 3;

  /// <summary>日志实例，默认 <see cref="NetLogger.Instance" />。</summary>
  public ILogger? Logger { get; set; }

  /// <summary>时间源，默认 <see cref="SystemTimeSource.Instance" />。</summary>
  public ITimeSource? TimeSource { get; set; }

  internal void Validate()
  {
    Guard.IsGreaterThanOrEqualTo(BufferSize, 1);
    Guard.IsGreaterThanOrEqualTo(ConnectTimeoutMs, 0);
    Guard.IsGreaterThanOrEqualTo(IdleTimeoutMs, 0);
    Guard.IsGreaterThanOrEqualTo(WriteTimeoutMs, 0);
    Guard.IsGreaterThanOrEqualTo(KeepAliveTime, 1);
    Guard.IsGreaterThanOrEqualTo(KeepAliveInterval, 1);
    Guard.IsGreaterThanOrEqualTo(KeepAliveProbes, 1);
  }
}

/// <summary>TCP/UDS 服务端配置。构造期校验并按值使用，运行期修改不生效。</summary>
internal sealed class TcpServerOptions
{
  /// <summary>监听 backlog。</summary>
  public int Backlog { get; set; } = 128;

  /// <summary>会话总数上限，0 表示不限制。</summary>
  public int MaxSessions { get; set; } = 1000;

  /// <summary>单个远端地址的会话数上限，0 表示不限制。</summary>
  public int MaxSessionsPerRemote { get; set; } = 32;

  /// <summary>单次接收可写的最大字节数（同时是 ring 连续段请求上限）。</summary>
  public int BufferSize { get; set; } = 8192;

  /// <summary>禁用 Nagle 算法。</summary>
  public bool NoDelay { get; set; } = true;

  /// <summary>会话空闲超时（毫秒），0 表示不检测。</summary>
  public int IdleTimeoutMs { get; set; }

  /// <summary>发送超时（毫秒），0 表示不超时。</summary>
  public int WriteTimeoutMs { get; set; } = 30_000;

  /// <summary>启用 TCP KeepAlive。</summary>
  public bool KeepAlive { get; set; } = true;

  /// <summary>KeepAlive 空闲时间（秒）。</summary>
  public int KeepAliveTime { get; set; } = 30;

  /// <summary>KeepAlive 探测间隔（秒）。</summary>
  public int KeepAliveInterval { get; set; } = 10;

  /// <summary>KeepAlive 最大探测次数。</summary>
  public int KeepAliveProbes { get; set; } = 3;

  /// <summary>日志实例，默认 <see cref="NetLogger.Instance" />。</summary>
  public ILogger? Logger { get; set; }

  /// <summary>时间源，默认 <see cref="SystemTimeSource.Instance" />。</summary>
  public ITimeSource? TimeSource { get; set; }

  internal void Validate()
  {
    Guard.IsGreaterThanOrEqualTo(Backlog, 1);
    Guard.IsGreaterThanOrEqualTo(MaxSessions, 0);
    Guard.IsGreaterThanOrEqualTo(MaxSessionsPerRemote, 0);
    Guard.IsGreaterThanOrEqualTo(BufferSize, 1);
    Guard.IsGreaterThanOrEqualTo(IdleTimeoutMs, 0);
    Guard.IsGreaterThanOrEqualTo(WriteTimeoutMs, 0);
    Guard.IsGreaterThanOrEqualTo(KeepAliveTime, 1);
    Guard.IsGreaterThanOrEqualTo(KeepAliveInterval, 1);
    Guard.IsGreaterThanOrEqualTo(KeepAliveProbes, 1);
  }
}

/// <summary>UDP 客户端配置。</summary>
internal sealed class UdpClientOptions
{
  /// <summary>单次接收可写的最大字节数（同时是 ring 连续段请求上限）。</summary>
  public int BufferSize { get; set; } = 8192;

  /// <summary>SO_RCVBUF 大小（字节），0 表示系统默认。</summary>
  public int ReceiveBufferSize { get; set; }

  /// <summary>发送超时（毫秒），0 表示不超时。</summary>
  public int WriteTimeoutMs { get; set; }

  /// <summary>日志实例，默认 <see cref="NetLogger.Instance" />。</summary>
  public ILogger? Logger { get; set; }

  /// <summary>时间源，默认 <see cref="SystemTimeSource.Instance" />。</summary>
  public ITimeSource? TimeSource { get; set; }

  internal void Validate()
  {
    Guard.IsGreaterThanOrEqualTo(BufferSize, 1);
    Guard.IsLessThanOrEqualTo(BufferSize, 65_507);
    Guard.IsGreaterThanOrEqualTo(ReceiveBufferSize, 0);
    Guard.IsGreaterThanOrEqualTo(WriteTimeoutMs, 0);
  }
}

/// <summary>UDP 服务端配置。</summary>
internal sealed class UdpServerOptions
{
  /// <summary>单次接收可写的最大字节数（单数据报上限）。</summary>
  public int BufferSize { get; set; } = 8192;

  /// <summary>SO_RCVBUF 大小（字节），0 表示系统默认。</summary>
  public int ReceiveBufferSize { get; set; }

  /// <summary>发送超时（毫秒），0 表示不超时。</summary>
  public int WriteTimeoutMs { get; set; }

  /// <summary>会话总数上限，0 表示不限制。</summary>
  public int MaxSessions { get; set; } = 10_000;

  /// <summary>单个远端地址的会话数上限，0 表示不限制。</summary>
  public int MaxSessionsPerRemote { get; set; } = 64;

  /// <summary>会话空闲淘汰阈值（毫秒），0 表示不淘汰。</summary>
  public int SessionIdleTimeoutMs { get; set; } = 300_000;

  /// <summary>日志实例，默认 <see cref="NetLogger.Instance" />。</summary>
  public ILogger? Logger { get; set; }

  /// <summary>时间源，默认 <see cref="SystemTimeSource.Instance" />。</summary>
  public ITimeSource? TimeSource { get; set; }

  internal void Validate()
  {
    Guard.IsGreaterThanOrEqualTo(BufferSize, 1);
    Guard.IsLessThanOrEqualTo(BufferSize, 65_507);
    Guard.IsGreaterThanOrEqualTo(ReceiveBufferSize, 0);
    Guard.IsGreaterThanOrEqualTo(WriteTimeoutMs, 0);
    Guard.IsGreaterThanOrEqualTo(MaxSessions, 0);
    Guard.IsGreaterThanOrEqualTo(MaxSessionsPerRemote, 0);
    Guard.IsGreaterThanOrEqualTo(SessionIdleTimeoutMs, 0);
  }
}
