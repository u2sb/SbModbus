using System.Runtime.Versioning;

using Microsoft.Win32;

namespace SbModbus.Tool.HHD;

/// <summary>HHD Virtual Serial Port Tools 的安装信息；只做注册表与 COM 注册检测，不引用其任何程序集。</summary>
public sealed class HhdInstallation
{
  /// <summary>COM 组件的 PROGID。</summary>
  private const string ProgId = "hhdvspkit.SerialPortLibrary";

  /// <summary>卸载项显示名的匹配片段。</summary>
  private const string DisplayNameFragment = "HHD Software Virtual Serial Port";

  private HhdInstallation(string? installDirectory, bool comRegistered, bool isFreeEdition)
  {
    InstallDirectory = installDirectory;
    IsComRegistered = comRegistered;
    IsFreeEdition = isFreeEdition;
  }

  /// <summary>安装目录。</summary>
  public string? InstallDirectory { get; }

  /// <summary>COM 组件是否已注册。</summary>
  public bool IsComRegistered { get; }

  /// <summary>是否已安装并可调用 API。</summary>
  public bool IsInstalled => IsComRegistered;

  /// <summary>是否为免费版（免费版需要借助图形配置工具创建端口）。</summary>
  public bool IsFreeEdition { get; }

  /// <summary>检测本机安装。</summary>
  /// <returns>安装信息。</returns>
  public static HhdInstallation Detect()
  {
    var installDirectory = OperatingSystem.IsWindows() ? FindInstallDirectory() : null;
    var isFreeEdition = installDirectory is not null &&
                        (File.Exists(Path.Combine(installDirectory, "dll", "x64", "free")) ||
                         File.Exists(Path.Combine(installDirectory, "dll", "x86", "free")));

    return new HhdInstallation(installDirectory, OperatingSystem.IsWindows() && IsComRegisteredCore(),
      isFreeEdition);
  }

  [SupportedOSPlatform("windows")]
  private static string? FindInstallDirectory()
  {
    foreach (var root in new[]
             {
               @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
               @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
             })
    {
      try
      {
        using var key = Registry.LocalMachine.OpenSubKey(root);
        if (key is null)
        {
          continue;
        }

        foreach (var name in key.GetSubKeyNames())
        {
          using var entry = key.OpenSubKey(name);
          var displayName = entry?.GetValue("DisplayName") as string;
          if (string.IsNullOrEmpty(displayName) ||
              !displayName.Contains(DisplayNameFragment, StringComparison.OrdinalIgnoreCase))
          {
            continue;
          }

          var location = entry?.GetValue("InstallLocation") as string;
          if (!string.IsNullOrWhiteSpace(location) && Directory.Exists(location))
          {
            return location.TrimEnd(Path.DirectorySeparatorChar);
          }
        }
      }
      catch (Exception)
      {
        // 注册表读取失败时继续用默认路径。
      }
    }

    foreach (var root in new[]
             {
               Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
               Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
             })
    {
      if (string.IsNullOrWhiteSpace(root))
      {
        continue;
      }

      var path = Path.Combine(root, "HHD Software", "Virtual Serial Port Tools");
      if (Directory.Exists(path))
      {
        return path;
      }
    }

    return null;
  }

  [SupportedOSPlatform("windows")]
  private static bool IsComRegisteredCore()
  {
    try
    {
      return Type.GetTypeFromProgID(ProgId) is not null ||
             Type.GetTypeFromProgID($"{ProgId}.6") is not null;
    }
    catch (Exception)
    {
      return false;
    }
  }
}
