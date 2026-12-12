<#
.SYNOPSIS
  启动 SbModbus.Tool，截取主窗口图片后关闭（重构施工自检用）。
.EXAMPLE
  .\Get-ToolShot.ps1 -Exe <产物目录>\SbModbus.Tool.exe -StartPage frames -Out shots\frames.png
#>
param(
  [Parameter(Mandatory = $true)]
  [string]$Exe,

  # 启动页 key，写入环境变量 SBMODBUS_START_PAGE；留空则用默认页
  [string]$StartPage = '',

  # 图片输出路径
  [string]$Out = 'shot.png',

  # 窗口出现后等待界面稳定的毫秒数
  [int]$WaitMs = 3000,

  # 界面语言 zh-CN / en-US，写入环境变量 SBMODBUS_LANGUAGE；留空用上次设置
  [string]$Lang = '',

  # 追加的环境变量（诊断开关等）
  [hashtable]$Env = @{}
)

$ErrorActionPreference = 'Stop'

if ($StartPage) { $env:SBMODBUS_START_PAGE = $StartPage }
if ($Lang) { $env:SBMODBUS_LANGUAGE = $Lang }
foreach ($key in $Env.Keys) { Set-Item -Path "Env:$key" -Value $Env[$key] }

Add-Type -AssemblyName System.Drawing
if (-not ('Win32Shot' -as [type])) {
  Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class Win32Shot
{
  [StructLayout(LayoutKind.Sequential)]
  public struct RECT { public int Left, Top, Right, Bottom; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdc, uint flags);
}
"@
}

$process = Start-Process -FilePath $Exe -PassThru
try {
  # 等主窗口出现，最长 30 秒
  $deadline = (Get-Date).AddSeconds(30)
  do {
    Start-Sleep -Milliseconds 300
    $process.Refresh()
  } while ($process.MainWindowHandle -eq [IntPtr]::Zero -and (Get-Date) -lt $deadline -and -not $process.HasExited)

  if ($process.HasExited) { throw "应用提前退出，退出码 $($process.ExitCode)" }
  if ($process.MainWindowHandle -eq [IntPtr]::Zero) { throw '30 秒内未出现主窗口' }

  Start-Sleep -Milliseconds $WaitMs
  $handle = $process.MainWindowHandle
  [Win32Shot]::ShowWindow($handle, 9) | Out-Null
  [Win32Shot]::SetForegroundWindow($handle) | Out-Null
  Start-Sleep -Milliseconds 400

  $rect = New-Object Win32Shot+RECT
  [Win32Shot]::GetWindowRect($handle, [ref]$rect) | Out-Null
  $width = $rect.Right - $rect.Left
  $height = $rect.Bottom - $rect.Top

  $bitmap = New-Object System.Drawing.Bitmap $width, $height
  $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
  $hdc = $graphics.GetHdc()
  # PW_RENDERFULLCONTENT = 2：直接渲染窗口内容，不受遮挡影响
  $printed = [Win32Shot]::PrintWindow($handle, $hdc, 2)
  $graphics.ReleaseHdc($hdc)
  if (-not $printed) { $graphics.CopyFromScreen($rect.Left, $rect.Top, 0, 0, $bitmap.Size) }
  $graphics.Dispose()

  $path = [IO.Path]::GetFullPath($Out)
  New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
  $bitmap.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
  $bitmap.Dispose()
  "saved: $path ($width x $height)"
}
finally {
  # 只关闭本脚本启动的进程
  if (-not $process.HasExited) {
    $process.CloseMainWindow() | Out-Null
    if (-not $process.WaitForExit(3000)) { Stop-Process -Id $process.Id -Force }
  }
}
