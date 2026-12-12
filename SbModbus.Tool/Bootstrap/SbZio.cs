using System.Diagnostics.CodeAnalysis;
using Zio;
using Zio.FileSystems;

namespace SbModbus.Tool.Bootstrap;

/// <summary>静态文件系统门面：基于 Zio 的物理文件系统，根为程序目录（UPath "/" 对应 AppContext.BaseDirectory）。</summary>
/// <remarks>
///   未初始化时 <see cref="FileSystem" /> 等成员抛 <see cref="InvalidOperationException" />；
///   重复初始化幂等（同根忽略，异根抛异常）。状态以一次 <c>Volatile.Write</c> 发布，读者一次读取即自洽。
/// </remarks>
public static class SbZio
{
  private const string NotInitializedMessage =
    "SbZio 尚未初始化，请先在启动最早期调用 SbZio.Initialize()";

  /// <summary>路径比较方式：Windows 忽略大小写，Unix 区分（与文件系统语义一致）。</summary>
  private static readonly StringComparison PathComparison =
    Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

  private static readonly Lock _gate = new();

  /// <summary>当前状态；写只在 <see cref="_gate" /> 内并通过 <c>Volatile.Write</c> 发布。</summary>
  private static ZioState? _state;

  /// <summary>当前文件系统（物理根 = 程序目录）。</summary>
  /// <exception cref="InvalidOperationException">尚未调用 <see cref="Initialize" /></exception>
  public static IFileSystem FileSystem => Current.FileSystem;

  /// <summary>物理根目录的操作系统原生路径（如 <c>C:\app\bin</c>）。</summary>
  /// <exception cref="InvalidOperationException">尚未调用 <see cref="Initialize" /></exception>
  public static string RootPathString => Current.RootPathString;

  /// <summary>是否已初始化（单次 <c>Volatile.Read</c>，不抛异常）。</summary>
  public static bool IsInitialized => Volatile.Read(ref _state) is not null;

  private static ZioState Current
  {
    get
    {
      var state = Volatile.Read(ref _state);
      if (state is null)
      {
        throw new InvalidOperationException(NotInitializedMessage);
      }

      return state;
    }
  }

  /// <summary>注册程序目录为文件系统根；必须在启动最早期调用，重复调用幂等。</summary>
  /// <exception cref="InvalidOperationException">已注册过不同的根目录。</exception>
  public static void Initialize() => Register(AppContext.BaseDirectory);

  /// <summary>清除已注册的根目录（幂等），供关停与测试隔离使用。</summary>
  public static void Shutdown()
  {
    ZioState? retired;
    lock (_gate)
    {
      retired = Volatile.Read(ref _state);
      if (retired is null)
      {
        return;
      }

      Volatile.Write(ref _state, null);
    }

    // 只释放顶层 SubFileSystem：owned=true，会级联释放物理文件系统。
    try
    {
      retired.FileSystem.Dispose();
    }
    catch (Exception ex)
    {
      Trace($"释放根目录 '{retired.RootPathString}' 的文件系统失败：{ex.Message}");
    }
  }

  /// <summary>安全获取文件系统，尚未初始化时返回 false 且输出为 null。</summary>
  /// <param name="fileSystem">已初始化的文件系统；未初始化时为 null。</param>
  public static bool TryGetFileSystem([MaybeNullWhen(false)] out IFileSystem? fileSystem)
  {
    var state = Volatile.Read(ref _state);
    fileSystem = state?.FileSystem;
    return state is not null;
  }

  /// <summary>注册根目录：首次调用创建并发布；同根重复调用幂等，异根抛异常。</summary>
  /// <param name="rootDirectory">物理根目录，自动归一化为绝对路径。</param>
  internal static void Register(string rootDirectory)
  {
    if (string.IsNullOrWhiteSpace(rootDirectory))
    {
      throw new ArgumentException("根目录不能为空", nameof(rootDirectory));
    }

    var fullPath = NormalizeRoot(rootDirectory);

    lock (_gate)
    {
      var current = Volatile.Read(ref _state);
      if (current is not null)
      {
        if (string.Equals(current.RootPathString, fullPath, PathComparison))
        {
          return; // 同根幂等：不重建、不释放
        }

        throw new InvalidOperationException(
          $"SbZio 已注册根目录 '{current.RootPathString}'，不能再注册 '{fullPath}'。");
      }

      // 先全部构造成功，再一次性发布；构造失败时 _state 保持原值。
      Volatile.Write(ref _state, CreateState(fullPath));
    }
  }

  /// <summary>归一化根目录：绝对路径 + 去掉末尾分隔符（保留盘符根）。</summary>
  private static string NormalizeRoot(string rootDirectory) => TrimTrailingSeparators(Path.GetFullPath(rootDirectory));

  private static string TrimTrailingSeparators(string path)
  {
    if (string.IsNullOrEmpty(path))
    {
      return path;
    }

    // 保留 "C:\" / "\\server\share\"（UNC 根会被简化到 share）与 Unix "/"
    var minLength = Path.DirectorySeparatorChar == '\\' && path.Length >= 2 && path[1] == ':' ? 3 : 1;
    var end = path.Length;
    while (end > minLength && IsDirectorySeparator(path[end - 1]))
    {
      end--;
    }

    return end == path.Length ? path : path.Substring(0, end);
  }

  private static string EnsureTrailingSeparator(string root)
  {
    if (root.Length == 0)
    {
      return Path.DirectorySeparatorChar.ToString();
    }

    return IsDirectorySeparator(root[root.Length - 1])
      ? root
      : root + Path.DirectorySeparatorChar;
  }

  private static bool IsDirectorySeparator(char c) =>
    c == Path.DirectorySeparatorChar || c == Path.AltDirectorySeparatorChar;

  /// <summary>构造新的不可变状态：物理文件系统限定在根目录范围内。</summary>
  private static ZioState CreateState(string rootPathString)
  {
    var physicalFs = new PhysicalFileSystem();
    try
    {
      // 使用 PhysicalFileSystem 将物理路径转换为 ZIO 内部路径（Windows 上是 /mnt/c/... 形式）
      var rootPath = physicalFs.ConvertPathFromInternal(rootPathString);

      // 递归创建根目录（不存在时逐级创建）
      physicalFs.CreateDirectory(rootPath);

      // 物理文件系统（范围限制在根目录下）。owned=true：释放 SubFileSystem 时级联释放 PhysicalFileSystem。
      var subFs = new SubFileSystem(physicalFs, rootPath);
      return new ZioState(rootPathString, physicalFs, subFs);
    }
    catch
    {
      // 构造失败时释放已创建的物理文件系统，不让句柄泄漏。
      physicalFs.Dispose();
      throw;
    }
  }

  private static void Trace(string message) => System.Diagnostics.Trace.WriteLine($"[SbZio] {message}");

  /// <summary>不可变状态快照：字段构造后固定，整体一次性发布。</summary>
  private sealed class ZioState
  {
    public ZioState(string rootPathString, PhysicalFileSystem physicalFileSystem, SubFileSystem subFileSystem)
    {
      RootPathString = rootPathString;
      PhysicalFileSystem = physicalFileSystem;
      FileSystem = subFileSystem;
    }

    public string RootPathString { get; }

    public PhysicalFileSystem PhysicalFileSystem { get; }

    public IFileSystem FileSystem { get; }
  }
}
