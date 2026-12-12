using System.Runtime.ExceptionServices;

namespace SbModbus.Tool.HHD;

/// <summary>HHD COM API 的运行时封装：按 PROGID 激活，成员经动态绑定调用，不引用其程序集。</summary>
/// <remarks>
///   COM 对象在专用 STA 线程上创建与释放；调用方拿到的是结果快照，不持有跨线程的 COM 引用。
///   HHD 的 SDK 面向脚本开放，动态分派可用；若某个版本不支持，调用处会得到带原因的异常。
/// </remarks>
internal static class HhdCom
{
  /// <summary>COM 组件的 PROGID。</summary>
  private const string ProgId = "hhdvspkit.SerialPortLibrary";

  /// <summary>COM 组件是否可用。</summary>
  public static bool IsAvailable
  {
    get
    {
      try
      {
        return OnSta(() => CreateLibrary() is not null);
      }
      catch (Exception)
      {
        return false;
      }
    }
  }

  /// <summary>列出全部桥接端口。</summary>
  /// <returns>桥接端口。</returns>
  public static IReadOnlyList<HhdPortInfo> List() => OnSta(ListCore);

  /// <summary>创建一对桥接端口。</summary>
  /// <param name="appPort">应用侧 COM 号。</param>
  /// <param name="externalPort">外部侧 COM 号。</param>
  /// <param name="appName">应用侧设备名。</param>
  /// <param name="externalName">外部侧设备名。</param>
  /// <param name="emulateBaudrate">是否模拟波特率。</param>
  /// <returns>创建后的两组端口。</returns>
  public static IReadOnlyList<HhdPortInfo> CreatePair(
    int appPort,
    int externalPort,
    string appName,
    string externalName,
    bool emulateBaudrate) =>
    OnSta(() => CreatePairCore(appPort, externalPort, appName, externalName, emulateBaudrate));

  /// <summary>删除指定端口。</summary>
  /// <param name="ports">端口号。</param>
  public static void Delete(IEnumerable<int> ports) =>
    OnSta(() =>
    {
      DeleteCore(ports);
      return 0;
    });

  private static List<HhdPortInfo> ListCore()
  {
    var library = CreateLibrary();
    var result = new List<HhdPortInfo>();
    foreach (var item in GetBridgePorts(library))
    {
      if (ToInfo(item) is { } info)
      {
        result.Add(info);
      }
    }

    return result;
  }

  private static List<HhdPortInfo> CreatePairCore(
    int appPort,
    int externalPort,
    string appName,
    string externalName,
    bool emulateBaudrate)
  {
    if (appPort <= 0 || externalPort <= 0 || appPort == externalPort)
    {
      throw new ArgumentException("端口号必须为两个不同的正整数。");
    }

    var library = CreateLibrary();
    dynamic? first = null;
    dynamic? second = null;

    try
    {
      first = library.createBridgePort(appPort, appName);
      second = library.createBridgePort(externalPort, externalName);

      first.bridgePort = (uint)externalPort;
      second.bridgePort = (uint)appPort;
      first.isVolatile = false;
      second.isVolatile = false;

      if (emulateBaudrate)
      {
        first.emulateBaudrate = true;
        second.emulateBaudrate = true;
      }

      return [ToInfo(first)!, ToInfo(second)!];
    }
    catch
    {
      TryDelete(first);
      TryDelete(second);
      throw;
    }
  }

  private static void DeleteCore(IEnumerable<int> ports)
  {
    var wanted = ports.Where(port => port > 0).ToHashSet();
    if (wanted.Count == 0)
    {
      return;
    }

    var library = CreateLibrary();
    foreach (var item in GetBridgePorts(library))
    {
      if (ToInfo(item) is not { } info || !wanted.Contains(info.Port))
      {
        continue;
      }

      try
      {
        item.deleteDevice();
      }
      catch (Exception)
      {
        // 删除一侧时另一侧可能已被驱动一起移除；以删除后的列表为准。
      }
    }

    var remaining = ListCore().Where(info => wanted.Contains(info.Port)).Select(info => info.Port).ToList();
    if (remaining.Count > 0)
    {
      throw new InvalidOperationException($"删除端口失败：COM{string.Join("、COM", remaining)} 仍存在。");
    }
  }

  /// <summary>取桥接端口集合；不同版本的枚举参数不同，逐档尝试后取第一个可用的结果。</summary>
  /// <param name="library">COM 组件实例。</param>
  /// <returns>端口对象集合。</returns>
  private static List<dynamic> GetBridgePorts(dynamic library)
  {
    // Bridge 端口类型在 HHD SDK 里是枚举 SerialPortType 的一个成员，数值随版本变化；
    // 从 0 起逐档尝试，取第一个能返回集合的实参。
    foreach (var kind in new[] { 0, 1, 2, 3 })
    {
      try
      {
        var ports = library.getPorts(kind);
        var result = new List<dynamic>();
        foreach (var port in ports)
        {
          result.Add(port);
        }

        if (result.Count > 0)
        {
          return result;
        }
      }
      catch (Exception)
      {
        // 该实参不被接受，试下一档。
      }
    }

    return [];
  }

  /// <summary>把 COM 端口对象转成快照；关键成员缺失时返回 <see langword="null" />。</summary>
  /// <param name="device">COM 端口对象。</param>
  /// <returns>端口信息。</returns>
  private static HhdPortInfo? ToInfo(dynamic device)
  {
    try
    {
      return new HhdPortInfo(
        (int)device.port,
        (int)(uint)device.bridgePort,
        (string)device.devicePath,
        (bool)device.isVolatile,
        (bool)device.isUnlocked);
    }
    catch (Exception)
    {
      return null;
    }
  }

  private static dynamic CreateLibrary()
  {
    if (!OperatingSystem.IsWindows())
    {
      throw new PlatformNotSupportedException("HHD COM 组件仅在 Windows 上可用。");
    }

    var type = Type.GetTypeFromProgID(ProgId) ?? Type.GetTypeFromProgID($"{ProgId}.6");
    if (type is null)
    {
      throw new InvalidOperationException("HHD Virtual Serial Port Tools 未安装或未注册 COM 组件。");
    }

    return Activator.CreateInstance(type)
           ?? throw new InvalidOperationException("无法创建 HHD COM 实例。");
  }

  /// <summary>在 STA 线程上执行调用；异常原样抛回调用线程。</summary>
  /// <typeparam name="T">返回类型。</typeparam>
  /// <param name="action">要执行的操作。</param>
  /// <returns>操作结果。</returns>
  private static T OnSta<T>(Func<T> action)
  {
    if (!OperatingSystem.IsWindows())
    {
      return action();
    }

    T result = default!;
    Exception? error = null;
    var thread = new Thread(() =>
    {
      try
      {
        result = action();
      }
      catch (Exception ex)
      {
        error = ex;
      }
    })
    {
      IsBackground = true,
      Name = "HHD-COM"
    };
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join();

    if (error is not null)
    {
      ExceptionDispatchInfo.Capture(error).Throw();
    }

    return result;
  }

  private static void TryDelete(dynamic? device)
  {
    if (device is null)
    {
      return;
    }

    try
    {
      device.deleteDevice();
    }
    catch (Exception)
    {
      // 创建失败后的清理失败不覆盖原始异常。
    }
  }
}
