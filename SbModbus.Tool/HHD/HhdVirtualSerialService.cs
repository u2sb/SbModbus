using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;

using Microsoft.Extensions.Logging;

namespace SbModbus.Tool.HHD;

/// <summary>HHD 端口操作结果。</summary>
/// <param name="Success">是否成功。</param>
/// <param name="Message">失败原因或结果说明。</param>
/// <param name="Ports">操作后的端口列表。</param>
public sealed record HhdOperationResult(bool Success, string Message, IReadOnlyList<HhdPortInfo> Ports)
{
  /// <summary>创建成功结果。</summary>
  /// <param name="ports">端口列表。</param>
  /// <param name="message">结果说明。</param>
  /// <returns>结果。</returns>
  public static HhdOperationResult Ok(IReadOnlyList<HhdPortInfo> ports, string message = "") =>
    new(true, message, ports);

  /// <summary>创建失败结果。</summary>
  /// <param name="message">失败原因。</param>
  /// <returns>结果。</returns>
  public static HhdOperationResult Fail(string message) => new(false, message, []);
}

/// <summary>HHD 虚拟串口服务：检测安装、列出/创建/删除端口对、打开官方下载页与图形配置工具。</summary>
/// <remarks>
///   不随程序分发 HHD 的任何组件：未安装时只给出官方下载链接，安装与提权由用户完成。
///   创建与删除端口需要管理员权限；非管理员时直接返回提示，不尝试自行提权。
/// </remarks>
public sealed class HhdVirtualSerialService
{
  /// <summary>官方免费版下载页。</summary>
  public const string DownloadUrl = "https://www.hhdsoftware.com/virtual-serial-port-tools";

  private readonly ILogger<HhdVirtualSerialService> _logger;

  private HhdInstallation _installation;

  /// <summary>创建服务并检测安装。</summary>
  /// <param name="logger">日志。</param>
  public HhdVirtualSerialService(ILogger<HhdVirtualSerialService> logger)
  {
    _logger = logger;
    _installation = HhdInstallation.Detect();
  }

  /// <summary>当前安装信息。</summary>
  public HhdInstallation Installation => _installation;

  /// <summary>是否已安装。</summary>
  public bool IsInstalled => _installation.IsInstalled;

  /// <summary>是否为免费版。</summary>
  public bool IsFreeEdition => _installation.IsFreeEdition;

  /// <summary>安装目录。</summary>
  public string? InstallDirectory => _installation.InstallDirectory;

  /// <summary>当前进程是否以管理员身份运行。</summary>
  public static bool IsAdministrator
  {
    get
    {
      if (!OperatingSystem.IsWindows())
      {
        return false;
      }

      try
      {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
      }
      catch (Exception)
      {
        return false;
      }
    }
  }

  /// <summary>重新检测安装。</summary>
  public void Refresh() => _installation = HhdInstallation.Detect();

  /// <summary>列出全部桥接端口。</summary>
  /// <param name="ct">取消令牌。</param>
  /// <returns>端口列表；未安装时为空。</returns>
  public async Task<IReadOnlyList<HhdPortInfo>> ListAsync(CancellationToken ct = default)
  {
    if (!IsInstalled)
    {
      return [];
    }

    try
    {
      return await Task.Run(HhdCom.List, ct).ConfigureAwait(false);
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "读取 HHD 端口列表失败。");
      return [];
    }
  }

  /// <summary>创建一对桥接端口。</summary>
  /// <param name="appPort">应用侧 COM 号。</param>
  /// <param name="externalPort">外部侧 COM 号。</param>
  /// <param name="alias">备注名。</param>
  /// <param name="emulateBaudrate">是否模拟波特率。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>操作结果。</returns>
  public async Task<HhdOperationResult> CreatePairAsync(
    int appPort,
    int externalPort,
    string alias,
    bool emulateBaudrate,
    CancellationToken ct = default)
  {
    if (!IsInstalled)
    {
      return HhdOperationResult.Fail("HHD 未安装，请先按页面上的链接下载安装。");
    }

    if (!IsAdministrator)
    {
      return HhdOperationResult.Fail("创建端口需要管理员权限，请以管理员身份重新启动本程序。");
    }

    if (appPort <= 0 || externalPort <= 0 || appPort == externalPort)
    {
      return HhdOperationResult.Fail("两个端口号必须是不同的正整数。");
    }

    var appName = string.IsNullOrWhiteSpace(alias) ? $"SbModbus COM{appPort}" : alias;
    var externalName = $"SbModbus COM{externalPort}";

    try
    {
      await Task.Run(
          () => HhdCom.CreatePair(appPort, externalPort, appName, externalName, emulateBaudrate), ct)
        .ConfigureAwait(false);

      var ports = await ListAsync(ct).ConfigureAwait(false);
      return HhdOperationResult.Ok(ports, $"已创建 COM{appPort} ⇄ COM{externalPort}。");
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "创建 HHD 端口对失败：COM{App} / COM{External}", appPort, externalPort);
      return HhdOperationResult.Fail(ex.Message);
    }
  }

  /// <summary>删除一对桥接端口。</summary>
  /// <param name="appPort">应用侧 COM 号。</param>
  /// <param name="externalPort">外部侧 COM 号。</param>
  /// <param name="ct">取消令牌。</param>
  /// <returns>操作结果。</returns>
  public async Task<HhdOperationResult> DeletePairAsync(int appPort, int externalPort,
    CancellationToken ct = default)
  {
    if (!IsInstalled)
    {
      return HhdOperationResult.Fail("HHD 未安装。");
    }

    if (!IsAdministrator)
    {
      return HhdOperationResult.Fail("删除端口需要管理员权限，请以管理员身份重新启动本程序。");
    }

    try
    {
      await Task.Run(() => HhdCom.Delete([appPort, externalPort]), ct).ConfigureAwait(false);
      var ports = await ListAsync(ct).ConfigureAwait(false);
      return HhdOperationResult.Ok(ports, $"已删除 COM{appPort} ⇄ COM{externalPort}。");
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "删除 HHD 端口对失败：COM{App} / COM{External}", appPort, externalPort);
      return HhdOperationResult.Fail(ex.Message);
    }
  }

  /// <summary>打开官方免费版下载页。</summary>
  /// <returns>是否已启动浏览器。</returns>
  public bool OpenDownloadPage()
  {
    try
    {
      Process.Start(new ProcessStartInfo(DownloadUrl) { UseShellExecute = true });
      return true;
    }
    catch (Win32Exception ex)
    {
      _logger.LogWarning(ex, "打开 HHD 下载页失败。");
      return false;
    }
  }

  /// <summary>打开 HHD 图形配置工具（免费版借此创建端口与 PipePort）。</summary>
  /// <returns>是否已启动。</returns>
  public bool OpenGui()
  {
    if (InstallDirectory is not { } directory)
    {
      return false;
    }

    var gui = Path.Combine(directory, "vspcfg.exe");
    if (!File.Exists(gui))
    {
      return false;
    }

    try
    {
      var startInfo = new ProcessStartInfo(gui) { UseShellExecute = true };
      if (!IsAdministrator)
      {
        startInfo.Verb = "runas";
      }

      Process.Start(startInfo);
      return true;
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "打开 HHD 配置工具失败。");
      return false;
    }
  }
}
