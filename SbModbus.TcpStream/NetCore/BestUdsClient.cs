using System.Net.Sockets;
using CommunityToolkit.Diagnostics;

using SbModbus.Compatibility;

namespace SbModbus.TcpStream.NetCore;

#if NETSTANDARD2_0 || NET462_OR_GREATER

/// <summary>Unix Domain Socket 客户端 —— netstandard2.0 存根，构造即抛 <see cref="PlatformNotSupportedException" />。</summary>
internal sealed class BestUdsClient : BestStreamClient
{
  internal BestUdsClient(string path, TcpClientOptions options, IReceiveSink sink)
    : base(options, sink, $"BestUdsClient[{path}]")
  {
    throw CreateNotSupported();
  }

  protected override string Target => throw CreateNotSupported();

  protected override Socket CreateSocket() => throw CreateNotSupported();

  protected override ValueTask<Socket> ConnectSocketAsync(Socket socket, CancellationToken ct) =>
    throw CreateNotSupported();

  private static PlatformNotSupportedException CreateNotSupported() =>
    new("Unix Domain Sockets are not supported on netstandard2.0.");
}

#else

/// <summary>Unix Domain Socket 客户端。</summary>
internal sealed class BestUdsClient : BestStreamClient
{
  private readonly UnixDomainSocketEndPoint _endPoint;
  private readonly string _path;

  internal BestUdsClient(string path, TcpClientOptions options, IReceiveSink sink)
    : base(options, sink, $"BestUdsClient[{path}]")
  {
    Guard.IsNotNullOrWhiteSpace(path);
    _path = path;
    _endPoint = new UnixDomainSocketEndPoint(path);
  }

  /// <inheritdoc />
  protected override string Target => _path;

  /// <inheritdoc />
  protected override Socket CreateSocket() =>
    new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);

  /// <inheritdoc />
  protected override async ValueTask<Socket> ConnectSocketAsync(Socket socket, CancellationToken ct)
  {
    try
    {
      await socket.ConnectAsync(_endPoint, ct).ConfigureAwait(false);
      return socket;
    }
    catch
    {
      socket.Dispose();
      throw;
    }
  }
}

#endif
