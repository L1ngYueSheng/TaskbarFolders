$ErrorActionPreference = "Stop"

$repoRoot = Split-Path $PSScriptRoot -Parent
$buildDir = Join-Path $repoRoot "build"
$dataDll = Join-Path $buildDir "TaskbarFolders.Data.dll"
if (-not (Test-Path $dataDll)) {
    throw "TaskbarFolders.Data.dll not found at $dataDll. Run build.ps1 first."
}

$fxDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$cscPath = Join-Path $fxDir "csc.exe"
$testSrc = Join-Path $PSScriptRoot "TaskbarFolders.Data.Tests.cs"
$testExe = Join-Path $buildDir "TaskbarFolders.Data.Tests.exe"

Write-Host "Compiling TF-02 data tests..."
& $cscPath /nologo /target:exe /platform:x64 /codepage:65001 /utf8output /warn:4 "/out:$testExe" /r:System.dll /r:System.Core.dll "/r:$dataDll" $testSrc
if ($LASTEXITCODE -ne 0) {
    throw "Failed to compile TaskbarFolders.Data.Tests.cs"
}

Write-Host "Running TF-02 data & watcher tests..."
& $testExe
if ($LASTEXITCODE -ne 0) {
    throw "TF-02 test runner exited with code $LASTEXITCODE"
}
