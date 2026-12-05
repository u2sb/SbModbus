using CommunityToolkit.Diagnostics;

using SbModbus.Compatibility;

namespace SbModbus.Transports.NetTransports;

/// <summary>TCP 客户端传输配置。</summary>
public sealed class TcpClientTransportOptions
{
  /// <summary>连接超时（毫秒），0 表示不超时。</summary>
  public int ConnectTimeoutMs { get; set; } = 3000;

  /// <summary>空闲超时（毫秒），0 表示不检测。</summary>
  public int IdleTimeoutMs { get; set; }

  /// <summary>发送超时（毫秒），0 表示不超时。</summary>
  public int WriteTimeoutMs { get; set; } = 30_000;

  /// <summary>禁用 Nagle 算法。</summary>
  public bool NoDelay { get; set; } = true;

  /// <summary>启用 TCP KeepAlive。</summary>
  public bool KeepAlive { get; set; } = true;

  /// <summary>KeepAlive 空闲时间（秒）。</summary>
  public int KeepAliveTime { get; set; } = 30;

  /// <summary>KeepAlive 探测间隔（秒）。</summary>
  public int KeepAliveInterval { get; set; } = 10;

  /// <summary>KeepAlive 最大探测次数。</summary>
  public int KeepAliveProbes { get; set; } = 3;

  /// <summary>接收环容量（字节），内部向上取整到 2 的幂。</summary>
  public int ReceiveCapacity { get; set; } = 64 * 1024;

  /// <summary>单次接收可写的最大字节数。</summary>
  public int BufferSize { get; set; } = 8192;

  internal void Validate()
  {
    Guard.IsGreaterThanOrEqualTo(ConnectTimeoutMs, 0);
    Guard.IsGreaterThanOrEqualTo(IdleTimeoutMs, 0);
    Guard.IsGreaterThanOrEqualTo(WriteTimeoutMs, 0);
    Guard.IsGreaterThanOrEqualTo(KeepAliveTime, 1);
    Guard.IsGreaterThanOrEqualTo(KeepAliveInterval, 1);
    Guard.IsGreaterThanOrEqualTo(KeepAliveProbes, 1);
    Guard.IsGreaterThanOrEqualTo(ReceiveCapacity, 1);
    Guard.IsGreaterThanOrEqualTo(BufferSize, 1);
  }
}

/// <summary>TCP 会话服务端配置。</summary>
public sealed class TcpSessionServerOptions
{
  /// <summary>监听 backlog。</summary>
  public int Backlog { get; set; } = 128;

  /// <summary>会话总数上限，0 表示不限制。</summary>
  public int MaxSessions { get; set; } = 1000;

  /// <summary>单个远端地址的会话数上限，0 表示不限制。</summary>
  public int MaxSessionsPerRemote { get; set; } = 32;

  /// <summary>会话接收环容量（字节），内部向上取整到 2 的幂。</summary>
  public int ReceiveCapacity { get; set; } = 64 * 1024;

  /// <summary>单次接收可写的最大字节数。</summary>
  public int BufferSize { get; set; } = 8192;

  /// <summary>禁用 Nagle 算法。</summary>
  public bool NoDelay { get; set; } = true;

  /// <summary>启用 TCP KeepAlive。</summary>
  public bool KeepAlive { get; set; } = true;

  /// <summary>KeepAlive 空闲时间（秒）。</summary>
  public int KeepAliveTime { get; set; } = 30;

  /// <summary>KeepAlive 探测间隔（秒）。</summary>
  public int KeepAliveInterval { get; set; } = 10;

  /// <summary>KeepAlive 最大探测次数。</summary>
  public int KeepAliveProbes { get; set; } = 3;

  /// <summary>发送超时（毫秒），0 表示不超时。</summary>
  public int WriteTimeoutMs { get; set; } = 30_000;

  /// <summary>会话空闲超时（毫秒），0 表示不检测。</summary>
  public int IdleTimeoutMs { get; set; }

  internal void Validate()
  {
    Guard.IsGreaterThanOrEqualTo(Backlog, 1);
    Guard.IsGreaterThanOrEqualTo(MaxSessions, 0);
    Guard.IsGreaterThanOrEqualTo(MaxSessionsPerRemote, 0);
    Guard.IsGreaterThanOrEqualTo(ReceiveCapacity, 1);
    Guard.IsGreaterThanOrEqualTo(BufferSize, 1);
    Guard.IsGreaterThanOrEqualTo(KeepAliveTime, 1);
    Guard.IsGreaterThanOrEqualTo(KeepAliveInterval, 1);
    Guard.IsGreaterThanOrEqualTo(KeepAliveProbes, 1);
    Guard.IsGreaterThanOrEqualTo(WriteTimeoutMs, 0);
    Guard.IsGreaterThanOrEqualTo(IdleTimeoutMs, 0);
  }
}

/// <summary>UDP 客户端传输配置。</summary>
public sealed class UdpClientTransportOptions
{
  /// <summary>单个数据报的接收缓冲（字节），上限 65507。</summary>
  public int BufferSize { get; set; } = 8192;

  /// <summary>接收环容量（字节），应大于最大数据报。</summary>
  public int ReceiveCapacity { get; set; } = 64 * 1024;

  /// <summary>SO_RCVBUF 大小（字节），0 表示系统默认。</summary>
  public int ReceiveBufferSize { get; set; }

  /// <summary>发送超时（毫秒），0 表示不超时。</summary>
  public int WriteTimeoutMs { get; set; }

  internal void Validate()
  {
    Guard.IsGreaterThanOrEqualTo(BufferSize, 1);
    Guard.IsLessThanOrEqualTo(BufferSize, 65_507);
    Guard.IsGreaterThanOrEqualTo(ReceiveCapacity, 1);
    Guard.IsGreaterThanOrEqualTo(ReceiveBufferSize, 0);
    Guard.IsGreaterThanOrEqualTo(WriteTimeoutMs, 0);
  }
}

/// <summary>UDP 会话服务端配置。</summary>
public sealed class UdpSessionServerOptions
{
  /// <summary>单个数据报的接收缓冲（字节），上限 65507。</summary>
  public int BufferSize { get; set; } = 8192;

  /// <summary>会话接收环容量（字节），应大于最大数据报。</summary>
  public int ReceiveCapacity { get; set; } = 64 * 1024;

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

  internal void Validate()
  {
    Guard.IsGreaterThanOrEqualTo(BufferSize, 1);
    Guard.IsLessThanOrEqualTo(BufferSize, 65_507);
    Guard.IsGreaterThanOrEqualTo(ReceiveCapacity, 1);
    Guard.IsGreaterThanOrEqualTo(ReceiveBufferSize, 0);
    Guard.IsGreaterThanOrEqualTo(WriteTimeoutMs, 0);
    Guard.IsGreaterThanOrEqualTo(MaxSessions, 0);
    Guard.IsGreaterThanOrEqualTo(MaxSessionsPerRemote, 0);
    Guard.IsGreaterThanOrEqualTo(SessionIdleTimeoutMs, 0);
  }
}
