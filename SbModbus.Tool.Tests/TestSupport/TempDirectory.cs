namespace SbModbus.Tool.Tests.TestSupport;

/// <summary>测试用临时目录：创建于系统临时区，Dispose 时整体删除。</summary>
internal sealed class TempDirectory : IDisposable
{
  /// <summary>创建临时目录。</summary>
  public TempDirectory()
  {
    FullPath = Path.Combine(Path.GetTempPath(), "sbmodbus-tool-tests-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(FullPath);
  }

  /// <summary>目录的绝对路径。</summary>
  public string FullPath { get; }

  /// <inheritdoc />
  public void Dispose()
  {
    try
    {
      Directory.Delete(FullPath, recursive: true);
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
      // 临时目录删除失败不影响测试结果
    }
  }
}
