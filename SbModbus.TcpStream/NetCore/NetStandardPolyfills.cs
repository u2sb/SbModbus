#if NETSTANDARD2_0 || NETSTANDARD2_1 || NET462_OR_GREATER
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace SbModbus.TcpStream.NetCore
{
  /// <summary>netstandard2.0 中缺失的 Socket Memory 收发与 DNS 异步入口。</summary>
  internal static partial class NetStandardPolyfills
  {
    extension(Socket socket)
    {
      internal Task ConnectAsync(EndPoint endPoint, CancellationToken ct)
      {
        if (ct.IsCancellationRequested)
        {
          return Task.FromCanceled(ct);
        }

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var e = new SocketAsyncEventArgs { RemoteEndPoint = endPoint };
        EventHandler<SocketAsyncEventArgs>? handler = null;
        handler = (_, args) =>
        {
          e.Completed -= handler;
          if (args.SocketError == SocketError.Success)
          {
            tcs.TrySetResult(true);
          }
          else
          {
            tcs.TrySetException(new SocketException((int)args.SocketError));
          }
        };
        e.Completed += handler;

        using var registration = ct.Register(() => tcs.TrySetCanceled());

        try
        {
          if (!socket.ConnectAsync(e))
          {
            handler(socket, e);
          }
        }
        catch
        {
          throw;
        }

        return tcs.Task;
      }

      internal Task<Socket> AcceptAsync(CancellationToken ct)
      {
        if (ct.IsCancellationRequested)
        {
          return Task.FromCanceled<Socket>(ct);
        }

        var tcs = new TaskCompletionSource<Socket>(TaskCreationOptions.RunContinuationsAsynchronously);
        var e = new SocketAsyncEventArgs();
        EventHandler<SocketAsyncEventArgs>? handler = null;
        handler = (_, args) =>
        {
          e.Completed -= handler;
          if (args.SocketError == SocketError.Success)
          {
            tcs.TrySetResult(args.AcceptSocket!);
          }
          else
          {
            tcs.TrySetException(new SocketException((int)args.SocketError));
          }
        };
        e.Completed += handler;

        using var registration = ct.Register(() => tcs.TrySetCanceled());

        try
        {
          if (!socket.AcceptAsync(e))
          {
            handler(socket, e);
          }
        }
        catch
        {
          throw;
        }

        return tcs.Task;
      }

      internal Task<int> ReceiveAsync(Memory<byte> buffer, SocketFlags flags, CancellationToken ct)
      {
        if (ct.IsCancellationRequested)
        {
          return Task.FromCanceled<int>(ct);
        }

        var tcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var e = new SocketAsyncEventArgs { SocketFlags = flags };
        byte[]? temp = null;
        if (MemoryMarshal.TryGetArray((ReadOnlyMemory<byte>)buffer, out var segment))
        {
          e.SetBuffer(segment.Array!, segment.Offset, segment.Count);
        }
        else
        {
          temp = new byte[buffer.Length];
          e.SetBuffer(temp, 0, temp.Length);
        }

        EventHandler<SocketAsyncEventArgs>? handler = null;
        handler = (_, args) =>
        {
          e.Completed -= handler;
          if (args.SocketError == SocketError.Success)
          {
            tcs.TrySetResult(args.BytesTransferred);
          }
          else
          {
            tcs.TrySetException(new SocketException((int)args.SocketError));
          }
        };
        e.Completed += handler;

        using var registration = ct.Register(() => tcs.TrySetCanceled());

        try
        {
          if (!socket.ReceiveAsync(e))
          {
            handler(socket, e);
          }
        }
        catch
        {
          throw;
        }

        return CompleteAsync(tcs.Task, temp, buffer);

        static async Task<int> CompleteAsync(Task<int> task, byte[]? temp, Memory<byte> destination)
        {
          var received = await task.ConfigureAwait(false);
          if (temp is not null)
          {
            temp.AsSpan(0, received).CopyTo(destination.Span);
          }

          return received;
        }
      }

      internal Task<int> SendAsync(ReadOnlyMemory<byte> buffer, SocketFlags flags, CancellationToken ct)
      {
        if (ct.IsCancellationRequested)
        {
          return Task.FromCanceled<int>(ct);
        }

        var tcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var e = new SocketAsyncEventArgs { SocketFlags = flags };
        if (MemoryMarshal.TryGetArray(buffer, out var segment))
        {
          e.SetBuffer(segment.Array!, segment.Offset, segment.Count);
        }
        else
        {
          var temp = buffer.ToArray();
          e.SetBuffer(temp, 0, temp.Length);
        }

        EventHandler<SocketAsyncEventArgs>? handler = null;
        handler = (_, args) =>
        {
          e.Completed -= handler;
          if (args.SocketError == SocketError.Success)
          {
            tcs.TrySetResult(args.BytesTransferred);
          }
          else
          {
            tcs.TrySetException(new SocketException((int)args.SocketError));
          }
        };
        e.Completed += handler;

        using var registration = ct.Register(() => tcs.TrySetCanceled());

        try
        {
          if (!socket.SendAsync(e))
          {
            handler(socket, e);
          }
        }
        catch
        {
          throw;
        }

        return tcs.Task;
      }

      internal async Task SendToAsync(ReadOnlyMemory<byte> buffer,
        SocketFlags flags,
        EndPoint endPoint,
        CancellationToken ct)
      {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        SocketAsyncEventArgs e;

        if (MemoryMarshal.TryGetArray(buffer, out var segment))
        {
          e = new SocketAsyncEventArgs { RemoteEndPoint = endPoint, SocketFlags = flags };
          e.SetBuffer(segment.Array!, segment.Offset, segment.Count);
        }
        else
        {
          var arr = buffer.ToArray();
          e = new SocketAsyncEventArgs { RemoteEndPoint = endPoint, SocketFlags = flags };
          e.SetBuffer(arr, 0, arr.Length);
        }

        EventHandler<SocketAsyncEventArgs>? handler = null;
        handler = (_, args) =>
        {
          e.Completed -= handler;
          if (args.SocketError == SocketError.Success)
          {
            tcs.TrySetResult(true);
          }
          else
          {
            tcs.TrySetException(new SocketException((int)args.SocketError));
          }
        };
        e.Completed += handler;

        using var registration = ct.Register(() => tcs.TrySetCanceled(), false);

        if (!socket.SendToAsync(e))
        {
          handler(socket, e);
        }

        await tcs.Task.ConfigureAwait(false);
      }

      internal async Task<SocketReceiveFromResult> ReceiveFromAsync(Memory<byte> buffer,
        SocketFlags flags,
        EndPoint endPoint,
        CancellationToken ct)
      {
        var e = new SocketAsyncEventArgs
        {
          RemoteEndPoint = endPoint,
          SocketFlags = flags
        };

        byte[]? tempBuffer = null;
        if (MemoryMarshal.TryGetArray((ReadOnlyMemory<byte>)buffer, out var segment))
        {
          e.SetBuffer(segment.Array!, segment.Offset, segment.Count);
        }
        else
        {
          tempBuffer = new byte[buffer.Length];
          e.SetBuffer(tempBuffer, 0, tempBuffer.Length);
        }

        var tcs = new TaskCompletionSource<SocketReceiveFromResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler<SocketAsyncEventArgs>? handler = null;
        handler = (_, args) =>
        {
          e.Completed -= handler;
          if (args.SocketError == SocketError.Success)
          {
            tcs.TrySetResult(new SocketReceiveFromResult
            {
              ReceivedBytes = args.BytesTransferred,
              RemoteEndPoint = args.RemoteEndPoint!
            });
          }
          else
          {
            tcs.TrySetException(new SocketException((int)args.SocketError));
          }
        };
        e.Completed += handler;

        using var registration = ct.Register(() => tcs.TrySetCanceled(), false);

        if (!socket.ReceiveFromAsync(e))
        {
          handler(socket, e);
        }

        var result = await tcs.Task.ConfigureAwait(false);
        if (tempBuffer is not null)
        {
          tempBuffer.AsSpan(0, result.ReceivedBytes).CopyTo(buffer.Span);
        }

        return result;
      }
    }

    internal static Task<IPHostEntry> GetHostEntryAsync(string host) => Task.FromResult(Dns.GetHostEntry(host));
  }
}
#endif // NETSTANDARD2_0 || NETSTANDARD2_1 || NET462_OR_GREATER
