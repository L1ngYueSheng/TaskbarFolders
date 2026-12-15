param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA "Programs\TaskbarFolders"),
    [switch]$EnableAutoStart,
    [switch]$SkipStartMenu,
    [string]$RegistrySubKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run",
    [switch]$LaunchAfterInstall
)

$ErrorActionPreference = "Stop"

function Stop-RunningTaskbarFolders {
    param([string]$TargetDir)

    $procs = Get-Process -Name "TaskbarFolders" -ErrorAction SilentlyContinue
    if (-not $procs) {
        return
    }

    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class TfWin32Close {
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr FindWindow(IntPtr lpClassName, string lpWindowName);
    [DllImport("user32.dll")]
    public static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}
"@ -ErrorAction SilentlyContinue

    $normalizedTarget = [System.IO.Path]::GetFullPath($TargetDir).TrimEnd('\')
    $toWait = @()
    foreach ($p in $procs) {
        $match = $true
        try {
            if ($p.MainModule -and $p.MainModule.FileName) {
                $exeDir = [System.IO.Path]::GetDirectoryName($p.MainModule.FileName).TrimEnd('\')
                $match = [string]::Equals($exeDir, $normalizedTarget, [StringComparison]::OrdinalIgnoreCase)
            }
        } catch {
            $match = $true
        }
        if ($match) {
            $toWait += $p
        }
    }

    if ($toWait.Count -eq 0) {
        return
    }

    $hwnd = [TfWin32Close]::FindWindow([IntPtr]::Zero, "TaskbarFolders_HostWindow_v1")
    if ($hwnd -ne [IntPtr]::Zero) {
        [void][TfWin32Close]::PostMessage($hwnd, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero)
    }

    $deadline = (Get-Date).AddSeconds(5)
    while ((Get-Date) -lt $deadline) {
        $alive = $false
        foreach ($p in $toWait) {
            if (-not $p.HasExited) {
                $alive = $true
                break
            }
        }
        if (-not $alive) {
            break
        }
        Start-Sleep -Milliseconds 150
    }
}

$sourceDir = $PSScriptRoot
$requiredFiles = @(
    "TaskbarFolders.exe",
    "TaskbarFolders.exe.config",
    "TaskbarFolders.Data.dll",
    "TaskbarFolders.Shell.dll",
    "TaskbarFolders.Launcher.dll",
    "TaskbarFolders.Panel.dll"
)

foreach ($f in $requiredFiles) {
    $p = Join-Path $sourceDir $f
    if (-not (Test-Path $p)) {
        throw "缺少必要运行文件：$p（请从打包后的 TaskbarFolders-Portable 目录运行安装脚本）"
    }
}

$resolvedInstallDir = [System.IO.Path]::GetFullPath($InstallDir)
Stop-RunningTaskbarFolders -TargetDir $resolvedInstallDir

if (-not (Test-Path $resolvedInstallDir)) {
    New-Item -ItemType Directory -Force -Path $resolvedInstallDir | Out-Null
}

$filesToCopy = $requiredFiles + @("README.md", "Uninstall.ps1")
foreach ($f in $filesToCopy) {
    $src = Join-Path $sourceDir $f
    if (Test-Path $src) {
        Copy-Item -Path $src -Destination (Join-Path $resolvedInstallDir $f) -Force
    }
}

$exePath = Join-Path $resolvedInstallDir "TaskbarFolders.exe"

if (-not $SkipStartMenu) {
    $programsDir = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs"
    if (-not (Test-Path $programsDir)) {
        New-Item -ItemType Directory -Force -Path $programsDir | Out-Null
    }
    $shortcutPath = Join-Path $programsDir "TaskbarFolders.lnk"
    $shell = New-Object -ComObject WScript.Shell
    try {
        $lnk = $shell.CreateShortcut($shortcutPath)
        $lnk.TargetPath = $exePath
        $lnk.WorkingDirectory = $resolvedInstallDir
        $lnk.Description = "任务栏文件夹 (TaskbarFolders)"
        $lnk.Save()
    } finally {
        [System.Runtime.InteropServices.Marshal]::ReleaseComObject($shell) | Out-Null
    }
}

if ($EnableAutoStart) {
    if (-not (Test-Path $RegistrySubKey)) {
        New-Item -Path $RegistrySubKey -Force | Out-Null
    }
    $cmdValue = "`"$exePath`""
    Set-ItemProperty -Path $RegistrySubKey -Name "TaskbarFolders" -Value $cmdValue -Type String
}

Write-Host "TaskbarFolders 已成功安装至：$resolvedInstallDir"
Write-Host "运行程序：$exePath"
Write-Host "用户数据根目录（默认）：$(Join-Path $env:USERPROFILE 'TaskbarFolders')"
Write-Host "配置文件路径：$(Join-Path $env:APPDATA 'TaskbarFolders\folders.json')"

if ($LaunchAfterInstall) {
    Start-Process -FilePath $exePath -WorkingDirectory $resolvedInstallDir | Out-Null
}
