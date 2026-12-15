$ErrorActionPreference = "Stop"

$repoRoot = Split-Path $PSScriptRoot -Parent
$buildDir = Join-Path $repoRoot "build"
$dataDll = Join-Path $buildDir "TaskbarFolders.Data.dll"
$shellDll = Join-Path $buildDir "TaskbarFolders.Shell.dll"

foreach ($req in @($dataDll, $shellDll)) {
    if (-not (Test-Path $req)) {
        throw "Required assembly missing: $req. Run build.ps1 first."
    }
}

$fxDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$wpfDir = Join-Path $fxDir "WPF"
$cscPath = Join-Path $fxDir "csc.exe"
$testSrc = Join-Path $PSScriptRoot "TaskbarFolders.Management.Tests.cs"
$testExe = Join-Path $buildDir "TaskbarFolders.Management.Tests.exe"

Write-Host "Compiling TF-06 folder management tests..."
& $cscPath /nologo /target:exe /platform:x64 /codepage:65001 /utf8output /warn:4 "/out:$testExe" `
    /r:System.dll `
    /r:System.Core.dll `
    ("/r:" + (Join-Path $wpfDir "PresentationCore.dll")) `
    ("/r:" + (Join-Path $wpfDir "PresentationFramework.dll")) `
    ("/r:" + (Join-Path $wpfDir "WindowsBase.dll")) `
    ("/r:" + (Join-Path $fxDir "System.Xaml.dll")) `
    "/r:$dataDll" `
    "/r:$shellDll" `
    $testSrc

if ($LASTEXITCODE -ne 0) {
    throw "Failed to compile TaskbarFolders.Management.Tests.cs"
}

Write-Host "Running TF-06 folder management tests..."
& $testExe $repoRoot
if ($LASTEXITCODE -ne 0) {
    throw "TF-06 test runner exited with code $LASTEXITCODE"
}
