using System.IO.Ports;
using System.Net;

using SbModbus.PipeStream;
using SbModbus.SerialPortStream;
using SbModbus.TcpStream;
using SbModbus.Transports;

namespace SbModbus.Tool.Connections;

/// <summary>连接配置转传输实例（未连接）。</summary>
public static class TransportFactory
{
  /// <summary>按配置创建传输并初始化；不支持的配置抛 <see cref="NotSupportedException" />，非法字段抛 <see cref="ArgumentException" />。</summary>
  /// <param name="config">传输配置。</param>
  /// <returns>已调用 <see cref="ITransport.Init" /> 的传输实例。</returns>
  public static ITransport Create(TransportConfig config)
  {
    if (config is null)
    {
      throw new ArgumentNullException(nameof(config));
    }

    Validate(config);

    var transport = CreateCore(config);

    // 公共项在 BaseTransport 上（不在 ITransport 接口）
    if (transport is BaseTransport baseTransport)
    {
      if (config.Name is { } name && !string.IsNullOrWhiteSpace(name))
      {
        baseTransport.Name = name;
      }

      baseTransport.ReadTimeout = config.ReadTimeout;
      baseTransport.WriteTimeout = config.WriteTimeout;
      baseTransport.Init();
    }

    return transport;
  }

  /// <summary>入口校验：把非法字段挡在建连之前，避免到设备侧才暴露（端口 0、空路径、负超时）。</summary>
  /// <param name="config">传输配置。</param>
  private static void Validate(TransportConfig config)
  {
    if (config.ReadTimeout < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(config), config.ReadTimeout, "ReadTimeout 不能为负。");
    }

    if (config.WriteTimeout < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(config), config.WriteTimeout, "WriteTimeout 不能为负。");
    }

    switch (config)
    {
      case SerialPortConfig c:
        RequireText(c.PortName, nameof(c.PortName));
        RequirePositive(c.BaudRate, nameof(c.BaudRate));
        if (c.DataBits is < 5 or > 8)
        {
          throw new ArgumentOutOfRangeException(nameof(config), c.DataBits, "DataBits 必须在 5~8 之间。");
        }

        break;

      case TcpConfig c:
        RequireText(c.Host, nameof(c.Host));
        RequirePort(c.Port);
        break;

      case UdpConfig c:
        RequireText(c.Host, nameof(c.Host));
        RequirePort(c.Port);
        break;

      case UdsConfig c:
        RequireText(c.SocketPath, nameof(c.SocketPath));
        break;

      case NamedPipeConfig c:
        RequireText(c.PipeName, nameof(c.PipeName));
        if (c.ConnectTimeoutMs < 0 || c.BufferSize < 0)
        {
          throw new ArgumentOutOfRangeException(nameof(config), "ConnectTimeoutMs / BufferSize 不能为负。");
        }

        break;
    }
  }

  /// <summary>要求字符串非空白。</summary>
  /// <param name="value">字段值。</param>
  /// <param name="field">字段名。</param>
  private static void RequireText(string? value, string field)
  {
    if (string.IsNullOrWhiteSpace(value))
    {
      throw new ArgumentException($"{field} 不能为空。", field);
    }
  }

  /// <summary>要求整数大于 0。</summary>
  /// <param name="value">字段值。</param>
  /// <param name="field">字段名。</param>
  private static void RequirePositive(int value, string field)
  {
    if (value <= 0)
    {
      throw new ArgumentOutOfRangeException(field, value, $"{field} 必须大于 0。");
    }
  }

  /// <summary>要求端口在 1~65535 之间。</summary>
  /// <param name="port">端口。</param>
  private static void RequirePort(int port)
  {
    if (port is <= 0 or > 65535)
    {
      throw new ArgumentOutOfRangeException(nameof(port), port, "端口必须在 1~65535 之间。");
    }
  }

  /// <summary>按配置类型构造传输实例。</summary>
  /// <param name="config">传输配置。</param>
  /// <returns>传输实例；类型不支持时抛 <see cref="NotSupportedException" />。</returns>
  private static ITransport CreateCore(TransportConfig config) => config switch
  {
    SerialPortConfig c => new SerialPortTransport
    {
      PortName = c.PortName,
      BaudRate = c.BaudRate,
      Parity = c.Parity,
      DataBits = c.DataBits,
      StopBits = c.StopBits,
      Handshake = c.Handshake
    },
    TcpConfig c => new TcpClientTransport
    {
      RemoteAddress = Resolve(c.Host),
      RemotePort = c.Port
    },
    UdpConfig c => new UdpClientTransport
    {
      RemoteAddress = Resolve(c.Host),
      RemotePort = c.Port
    },
    UdsConfig c => new UdsClientTransport
    {
      SocketPath = c.SocketPath
    },
    NamedPipeConfig c => new NamedPipeClientTransport
    {
      PipeName = c.PipeName,
      ServerName = c.ServerName,
      ConnectTimeoutMs = c.ConnectTimeoutMs,
      BufferSize = c.BufferSize
    },
    _ => throw new NotSupportedException($"不支持的传输配置：{config.GetType().Name}")
  };

  /// <summary>IP 地址解析（只接受字面量，不做 DNS）。</summary>
  /// <param name="host">主机地址。</param>
  /// <returns>解析出的 IP 地址。</returns>
  private static IPAddress Resolve(string host) =>
    IPAddress.TryParse(host, out var address)
      ? address
      : throw new ArgumentException($"主机地址非法（需要 IP 字面量）：'{host}'。", nameof(host));
}
