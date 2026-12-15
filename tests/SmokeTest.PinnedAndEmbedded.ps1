$ErrorActionPreference = "Stop"

$repoRoot = Split-Path $PSScriptRoot -Parent
$buildDir = Join-Path $repoRoot "build"
$dataDll = Join-Path $buildDir "TaskbarFolders.Data.dll"
$shellDll = Join-Path $buildDir "TaskbarFolders.Shell.dll"
$launcherDll = Join-Path $buildDir "TaskbarFolders.Launcher.dll"
$panelDll = Join-Path $buildDir "TaskbarFolders.Panel.dll"

foreach ($req in @($dataDll, $shellDll, $launcherDll, $panelDll)) {
    if (-not (Test-Path $req)) {
        throw "Required assembly missing: $req. Run build.ps1 first."
    }
}

$fxDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$wpfDir = Join-Path $fxDir "WPF"
$cscPath = Join-Path $fxDir "csc.exe"
$testSrc = Join-Path $PSScriptRoot "TaskbarFolders.PinnedAndEmbedded.Tests.cs"
$testExe = Join-Path $buildDir "TaskbarFolders.PinnedAndEmbedded.Tests.exe"

Write-Host "Compiling Pinned & Embedded Taskbar tests..."
& $cscPath /nologo /target:exe /platform:x64 /codepage:65001 /utf8output /warn:4 "/out:$testExe" `
    /r:System.dll `
    /r:System.Core.dll `
    ("/r:" + (Join-Path $fxDir "System.Drawing.dll")) `
    ("/r:" + (Join-Path $fxDir "System.Windows.Forms.dll")) `
    ("/r:" + (Join-Path $wpfDir "PresentationCore.dll")) `
    ("/r:" + (Join-Path $wpfDir "PresentationFramework.dll")) `
    ("/r:" + (Join-Path $wpfDir "WindowsBase.dll")) `
    ("/r:" + (Join-Path $fxDir "System.Xaml.dll")) `
    "/r:$dataDll" `
    "/r:$shellDll" `
    "/r:$launcherDll" `
    "/r:$panelDll" `
    $testSrc

if ($LASTEXITCODE -ne 0) {
    throw "Failed to compile TaskbarFolders.PinnedAndEmbedded.Tests.cs"
}

Write-Host "Running Pinned & Embedded Taskbar tests..."
& $testExe
if ($LASTEXITCODE -ne 0) {
    throw "Pinned & Embedded test runner exited with code $LASTEXITCODE"
}
