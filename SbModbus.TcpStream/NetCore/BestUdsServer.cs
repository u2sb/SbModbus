using System.Net.Sockets;
using CommunityToolkit.Diagnostics;

using SbModbus.Compatibility;

namespace SbModbus.TcpStream.NetCore;

#if NETSTANDARD2_0 || NET462_OR_GREATER

/// <summary>Unix Domain Socket 服务端 —— netstandard2.0 存根，构造即抛 <see cref="PlatformNotSupportedException" />。</summary>
internal sealed class BestUdsServer : BestStreamServer
{
  internal BestUdsServer(string path, TcpServerOptions options)
    : base(options, $"BestUdsServer[{path}]")
  {
    throw CreateNotSupported();
  }

  protected override Socket CreateAndBindListenSocket() => throw CreateNotSupported();

  private static PlatformNotSupportedException CreateNotSupported() =>
    new("Unix Domain Sockets are not supported on netstandard2.0.");
}

#else

/// <summary>Unix Domain Socket 服务端。</summary>
internal sealed class BestUdsServer : BestStreamServer
{
  private readonly UnixDomainSocketEndPoint _endPoint;
  private readonly string _path;

  internal BestUdsServer(string path, TcpServerOptions options)
    : base(options, $"BestUdsServer[{path}]")
  {
    Guard.IsNotNullOrWhiteSpace(path);
    _path = path;
    _endPoint = new UnixDomainSocketEndPoint(path);
  }

  /// <inheritdoc />
  protected override void BeforeStart() => PrepareSocketFile();

  /// <inheritdoc />
  protected override Socket CreateAndBindListenSocket()
  {
    var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
    try
    {
      socket.Bind(_endPoint);
      socket.Listen(Options.Backlog);
      RestrictSocketFileMode();
      return socket;
    }
    catch
    {
      socket.Dispose();
      throw;
    }
  }

  /// <inheritdoc />
  protected override void LogStartMessage() => Logger.ZLogInformation($"Server started on {_path}");

  /// <inheritdoc />
  protected override void AfterStop() => TryDeleteSocketFile();

  /// <summary>启动前处理残留文件：普通文件一律拒绝启动；有活实例拒绝启动；只有连不上的残留 socket 才删除。</summary>
  private void PrepareSocketFile()
  {
    if (!File.Exists(_path))
    {
      return;
    }

    if (IsRegularFile(_path))
    {
      throw new InvalidOperationException(
        $"'{_path}' 已存在且是普通文件（或无法判定为 socket），未启动；请换一个路径或手工处理。");
    }

    using (var probe = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
    {
      try
      {
        probe.Connect(_endPoint);
        throw new InvalidOperationException($"'{_path}' 已有监听实例，未启动。");
      }
      catch (SocketException)
      {
        // 连不上：没有监听者的残留 socket，可以安全删除。
      }
    }

    TryDeleteSocketFile();
  }

  private static bool IsRegularFile(string path)
  {
    try
    {
      using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
      return true;
    }
    catch (IOException)
    {
      return false;
    }
    catch (UnauthorizedAccessException)
    {
      return true;
    }
  }

  /// <summary>收紧 socket 文件权限：默认 umask 可能让同机其它用户可连接。</summary>
  private void RestrictSocketFileMode()
  {
#if NET7_0_OR_GREATER
    if (OperatingSystem.IsWindows())
    {
      return;
    }

    try
    {
      File.SetUnixFileMode(_path,
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite);
    }
    catch (Exception ex)
    {
      Logger.ZLogDebug($"Set unix file mode failed for '{_path}': {ex.Message}");
    }
#endif
  }

  private void TryDeleteSocketFile()
  {
    try
    {
      File.Delete(_path);
    }
    catch (Exception ex)
    {
      Logger.ZLogWarning($"Failed to delete socket file '{_path}': {ex.Message}");
    }
  }
}

#endif
