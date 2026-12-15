param(
    [string]$InstallDir = "",
    [switch]$SkipStartMenu,
    [string]$RegistrySubKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($InstallDir)) {
    $localExe = Join-Path $PSScriptRoot "TaskbarFolders.exe"
    if (Test-Path $localExe) {
        $InstallDir = $PSScriptRoot
    } else {
        $InstallDir = Join-Path $env:LOCALAPPDATA "Programs\TaskbarFolders"
    }
}

$resolvedInstallDir = [System.IO.Path]::GetFullPath($InstallDir)

function Stop-RunningTaskbarFolders {
    param([string]$TargetDir)

    $procs = Get-Process -Name "TaskbarFolders" -ErrorAction SilentlyContinue
    if (-not $procs) {
        return
    }

    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class TfWin32UninstallClose {
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr FindWindow(IntPtr lpClassName, string lpWindowName);
    [DllImport("user32.dll")]
    public static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}
"@ -ErrorAction SilentlyContinue

    $normalizedTarget = $TargetDir.TrimEnd('\')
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

    $hwnd = [TfWin32UninstallClose]::FindWindow([IntPtr]::Zero, "TaskbarFolders_HostWindow_v1")
    if ($hwnd -ne [IntPtr]::Zero) {
        [void][TfWin32UninstallClose]::PostMessage($hwnd, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero)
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

Stop-RunningTaskbarFolders -TargetDir $resolvedInstallDir

# 1. Remove current-user autostart entry only (never touch HKLM)
if (Test-Path $RegistrySubKey) {
    $existingProp = Get-ItemProperty -Path $RegistrySubKey -Name "TaskbarFolders" -ErrorAction SilentlyContinue
    if ($null -ne $existingProp) {
        Remove-ItemProperty -Path $RegistrySubKey -Name "TaskbarFolders" -ErrorAction SilentlyContinue
    }
}

# 2. Remove current-user Start Menu shortcut
if (-not $SkipStartMenu) {
    $shortcutPath = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\TaskbarFolders.lnk"
    if (Test-Path $shortcutPath) {
        Remove-Item -Path $shortcutPath -Force -ErrorAction SilentlyContinue
    }
}

# 3. Remove program binaries & docs inside InstallDir ONLY; preserve user root folders and folders.json
if (Test-Path $resolvedInstallDir) {
    $curLoc = (Get-Location).Path.TrimEnd('\')
    if ($curLoc.StartsWith($resolvedInstallDir.TrimEnd('\'), [StringComparison]::OrdinalIgnoreCase)) {
        Set-Location $env:TEMP
    }

    $programFiles = @(
        "TaskbarFolders.exe",
        "TaskbarFolders.exe.config",
        "TaskbarFolders.Data.dll",
        "TaskbarFolders.Shell.dll",
        "TaskbarFolders.Launcher.dll",
        "TaskbarFolders.Panel.dll",
        "README.md",
        "Install.ps1",
        "Uninstall.ps1"
    )
    foreach ($f in $programFiles) {
        $fp = Join-Path $resolvedInstallDir $f
        if (Test-Path $fp) {
            Remove-Item -Path $fp -Force -ErrorAction SilentlyContinue
        }
    }

    $remaining = Get-ChildItem -Path $resolvedInstallDir -Force -ErrorAction SilentlyContinue
    if (-not $remaining -or ($remaining | Measure-Object).Count -eq 0) {
        Remove-Item -Path $resolvedInstallDir -Force -ErrorAction SilentlyContinue
    }
}

Write-Host "TaskbarFolders 已卸载：$resolvedInstallDir"
Write-Host "已按规定完整保留您的文件夹根目录与配置文件（folders.json），如需清理请手动删除。"
