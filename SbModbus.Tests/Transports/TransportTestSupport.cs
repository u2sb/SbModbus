namespace SbModbus.Tests;

/// <summary>传输测试共用夹具（仅测试侧）：避免深路径与端口 TOCTOU。</summary>
/// <remarks><see cref="NewShortSocketPath" /> 只用 8 位随机名，因为 Windows 上 UDS 套接字路径上限 108 字符而 TEMP 可能很深；<see cref="BindLoopback" /> 绑定端口 0 并保持绑定，把内核分配的实际端口交给被测代码，不做取端口、释放、再绑定的 TOCTOU 操作。</remarks>
internal static class TransportTestSupport
{
  /// <summary>生成短 UDS 套接字路径：<c>{TEMP}/b{Guid8}.sock</c>（文件名仅 14 字符），避免深 TEMP 下超过 Unix 域套接字 108 字符上限。</summary>
  /// <returns>短且唯一的套接字路径（不创建文件，调用方负责清理）。</returns>
  public static string NewShortSocketPath() =>
    Path.Combine(Path.GetTempPath(), "b" + Guid.NewGuid().ToString("N")[..8] + ".sock");

  /// <summary>把可能为两段的接收窗口拼成数组。</summary>
  /// <param name="window">接收窗口。</param>
  /// <returns>连续字节数组。</returns>
  public static byte[] Flatten(in Sb.Extensions.System.Buffers.RingBufferMemory<byte> window)
  {
    var result = new byte[window.Length];
    window.First.Span.CopyTo(result);
    window.Second.Span.CopyTo(result.AsSpan(window.First.Length));
    return result;
  }
}
