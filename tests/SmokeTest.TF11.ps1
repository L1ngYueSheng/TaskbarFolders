$ErrorActionPreference = "Stop"

$repoRoot = Split-Path $PSScriptRoot -Parent
$buildDir = Join-Path $repoRoot "build"
$distDir = Join-Path $repoRoot "dist"
$packageScript = Join-Path $repoRoot "package.ps1"

Write-Host "=== [1/4] Building and packaging portable distribution ==="
& $packageScript
if ($LASTEXITCODE -ne 0) {
    throw "package.ps1 failed."
}

$portableDir = Join-Path $distDir "TaskbarFolders-Portable"
$zipPath = Join-Path $distDir "TaskbarFolders-Portable-x64.zip"
$shaPath = Join-Path $distDir "SHA256SUMS.txt"

$expectedFiles = @(
    "TaskbarFolders.exe",
    "TaskbarFolders.exe.config",
    "TaskbarFolders.Data.dll",
    "TaskbarFolders.Shell.dll",
    "TaskbarFolders.Launcher.dll",
    "TaskbarFolders.Panel.dll",
    "Install.ps1",
    "Uninstall.ps1",
    "README.md"
)
foreach ($ef in $expectedFiles) {
    $fp = Join-Path $portableDir $ef
    if (-not (Test-Path $fp)) {
        throw "Portable directory missing file: $fp"
    }
}
$unwanted = Get-ChildItem -Path $portableDir | Where-Object { $_.Extension -eq ".pdb" -or $_.Name -like "*.Tests.*" }
if (($unwanted | Measure-Object).Count -gt 0) {
    throw "Portable package must not contain .pdb or test binaries."
}
if (-not (Test-Path $zipPath) -or -not (Test-Path $shaPath)) {
    throw "Missing ZIP or SHA256SUMS.txt output."
}
Write-Host "  PASS: Portable directory, ZIP & SHA256SUMS verified cleanly."

$tempSandbox = Join-Path $env:TEMP ("TaskbarFolders_TF11_PkgTest_" + [Guid]::NewGuid().ToString("N"))
$hkcuTestRoot = "HKCU:\Software\TaskbarFolders_TF11_InstallTest_" + [Guid]::NewGuid().ToString("N")
$hkcuRunKey = Join-Path $hkcuTestRoot "Run"

try {
    New-Item -ItemType Directory -Force -Path $tempSandbox | Out-Null

    Write-Host "=== [2/4] Verifying extracted portable ZIP resident launch & clean WM_CLOSE exit ==="
    $extractRoot = Join-Path $tempSandbox "Extracted"
    Expand-Archive -Path $zipPath -DestinationPath $extractRoot -Force
    $extractedExe = Join-Path $extractRoot "TaskbarFolders-Portable\TaskbarFolders.exe"
    if (-not (Test-Path $extractedExe)) {
        throw "Extracted ZIP missing TaskbarFolders.exe"
    }

    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class Tf11Win32 {
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr FindWindow(IntPtr lpClassName, string lpWindowName);
    [DllImport("user32.dll")]
    public static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}
"@

    $proc = Start-Process -FilePath $extractedExe -PassThru
    try {
        $hwnd = [IntPtr]::Zero
        $deadline = (Get-Date).AddSeconds(10)
        while ((Get-Date) -lt $deadline) {
            $hwnd = [Tf11Win32]::FindWindow([IntPtr]::Zero, "TaskbarFolders_HostWindow_v1")
            if ($hwnd -ne [IntPtr]::Zero) { break }
            if ($proc.HasExited) {
                throw "Portable TaskbarFolders.exe exited prematurely with code $($proc.ExitCode)"
            }
            Start-Sleep -Milliseconds 120
        }
        if ($hwnd -eq [IntPtr]::Zero) {
            throw "Portable exe did not initialize TaskbarFolders_HostWindow_v1."
        }
        [void][Tf11Win32]::PostMessage($hwnd, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero)
        if (-not $proc.WaitForExit(6000)) {
            $proc.Kill()
            throw "Portable exe did not exit cleanly after WM_CLOSE."
        }
        if ($proc.ExitCode -ne 0) {
            throw "Portable exe exited with non-zero code: $($proc.ExitCode)"
        }
        Write-Host "  PASS: Extracted portable exe launched & shut down cleanly."
    } finally {
        if ($proc -and -not $proc.HasExited) {
            $proc.Kill()
        }
    }

    Write-Host "=== [3/4] Running end-to-end functional acceptance scenarios (A-E) ==="
    $fxDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
    $wpfDir = Join-Path $fxDir "WPF"
    $cscPath = Join-Path $fxDir "csc.exe"
    $testSrc = Join-Path $PSScriptRoot "TaskbarFolders.Acceptance.Tests.cs"
    $testExe = Join-Path $buildDir "TaskbarFolders.Acceptance.Tests.exe"

    & $cscPath /nologo /target:exe /platform:x64 /codepage:65001 /utf8output /warn:4 "/out:$testExe" `
        /r:System.dll `
        /r:System.Core.dll `
        ("/r:" + (Join-Path $fxDir "System.Drawing.dll")) `
        ("/r:" + (Join-Path $wpfDir "PresentationCore.dll")) `
        ("/r:" + (Join-Path $wpfDir "PresentationFramework.dll")) `
        ("/r:" + (Join-Path $wpfDir "WindowsBase.dll")) `
        ("/r:" + (Join-Path $fxDir "System.Xaml.dll")) `
        ("/r:" + (Join-Path $buildDir "TaskbarFolders.Data.dll")) `
        ("/r:" + (Join-Path $buildDir "TaskbarFolders.Shell.dll")) `
        ("/r:" + (Join-Path $buildDir "TaskbarFolders.Launcher.dll")) `
        ("/r:" + (Join-Path $buildDir "TaskbarFolders.Panel.dll")) `
        $testSrc

    if ($LASTEXITCODE -ne 0) {
        throw "Failed to compile TaskbarFolders.Acceptance.Tests.cs"
    }
    & $testExe
    if ($LASTEXITCODE -ne 0) {
        throw "TF-11 acceptance tests exited with code $LASTEXITCODE"
    }

    Write-Host "=== [4/4] Verifying Install.ps1 & Uninstall.ps1 preserve user folders & folders.json ==="
    $installTarget = Join-Path $tempSandbox "ProgramInstall"
    $dummyUserRoot = Join-Path $tempSandbox "UserTaskbarFolders"
    $dummyUserFolder = Join-Path $dummyUserRoot "MyWork"
    $dummyConfigDir = Join-Path $tempSandbox "UserAppData"
    $dummyConfigJson = Join-Path $dummyConfigDir "folders.json"

    New-Item -ItemType Directory -Force -Path $dummyUserFolder | Out-Null
    New-Item -ItemType Directory -Force -Path $dummyConfigDir | Out-Null
    [System.IO.File]::WriteAllText((Join-Path $dummyUserFolder "App.url"), "[InternetShortcut]`r\nURL=https://example.com`r\n")
    [System.IO.File]::WriteAllText($dummyConfigJson, "{`"version`":1}")

    $installScript = Join-Path $extractRoot "TaskbarFolders-Portable\Install.ps1"
    & $installScript -InstallDir $installTarget -EnableAutoStart -SkipStartMenu -RegistrySubKey $hkcuRunKey
    if ($LASTEXITCODE -ne 0) { throw "Install.ps1 failed." }

    $installedExe = Join-Path $installTarget "TaskbarFolders.exe"
    $installedUninstall = Join-Path $installTarget "Uninstall.ps1"
    if (-not (Test-Path $installedExe) -or -not (Test-Path $installedUninstall)) {
        throw "Install.ps1 did not copy expected program files."
    }
    $regVal = (Get-ItemProperty -Path $hkcuRunKey -Name "TaskbarFolders").TaskbarFolders
    if ($regVal -ne "`"$installedExe`"") {
        throw "Unexpected HKCU autostart value from Install.ps1: $regVal"
    }

    & $installedUninstall -InstallDir $installTarget -SkipStartMenu -RegistrySubKey $hkcuRunKey
    if ($LASTEXITCODE -ne 0) { throw "Uninstall.ps1 failed." }

    if (Test-Path $installedExe) {
        throw "Uninstall.ps1 did not remove TaskbarFolders.exe."
    }
    $regAfter = Get-ItemProperty -Path $hkcuRunKey -Name "TaskbarFolders" -ErrorAction SilentlyContinue
    if ($null -ne $regAfter) {
        throw "Uninstall.ps1 did not clean up HKCU autostart value."
    }
    if (-not (Test-Path (Join-Path $dummyUserFolder "App.url")) -or -not (Test-Path $dummyConfigJson)) {
        throw "User folder or folders.json was unexpectedly modified/removed during uninstall!"
    }
    Write-Host "  PASS: Install/Uninstall verified; user folders & folders.json preserved."
    Write-Host "ALL_TF11_TESTS_PASSED"
} finally {
    if (Test-Path $hkcuTestRoot) {
        Remove-Item -Path $hkcuTestRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
    if (Test-Path $tempSandbox) {
        Remove-Item -Path $tempSandbox -Recurse -Force -ErrorAction SilentlyContinue
    }
}
