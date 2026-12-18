$ErrorActionPreference = "Stop"

$fxDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$cscPath = Join-Path $fxDir "csc.exe"
if (-not (Test-Path $cscPath)) {
    Write-Error "Cannot find csc.exe at $cscPath"
    exit 1
}
$wpfDir = Join-Path $fxDir "WPF"

$icoPath = Join-Path $PSScriptRoot "assets\app.ico"
$genScript = Join-Path $PSScriptRoot "tools\generate_icon.ps1"
if (-not (Test-Path $icoPath)) {
    if (Test-Path $genScript) {
        & $genScript
    }
}

$buildDir = Join-Path $PSScriptRoot "build"
if (-not (Test-Path $buildDir)) {
    New-Item -ItemType Directory -Force -Path $buildDir | Out-Null
}

function Invoke-CscProject {
    param(
        [string]$ProjectName,
        [string]$SourceDir,
        [string]$Target,
        [string]$OutputFile,
        [string[]]$References,
        [string[]]$ExtraArgs
    )
    $csFiles = Get-ChildItem -Path $SourceDir -Filter "*.cs" -Recurse |
        Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' } |
        ForEach-Object { $_.FullName }
    if ($csFiles.Count -eq 0) {
        throw "No C# source files found under $SourceDir"
    }

    $argsList = @(
        "/nologo",
        "/target:$Target",
        "/optimize+",
        "/platform:x64",
        "/codepage:65001",
        "/utf8output",
        "/warn:4",
        "/out:$OutputFile"
    )
    foreach ($r in $References) {
        $argsList += "/r:$r"
    }
    if ($ExtraArgs) {
        $argsList += $ExtraArgs
    }
    $argsList += $csFiles

    Write-Host "Compiling $ProjectName..."
    & $cscPath @argsList
    if ($LASTEXITCODE -ne 0) {
        throw "Compilation failed for $ProjectName (exit code $LASTEXITCODE)"
    }
}

$dataDll = Join-Path $buildDir "TaskbarFolders.Data.dll"
$shellDll = Join-Path $buildDir "TaskbarFolders.Shell.dll"
$launcherDll = Join-Path $buildDir "TaskbarFolders.Launcher.dll"
$panelDll = Join-Path $buildDir "TaskbarFolders.Panel.dll"
$appExe = Join-Path $buildDir "TaskbarFolders.exe"

$presCore = Join-Path $wpfDir "PresentationCore.dll"
$presFramework = Join-Path $wpfDir "PresentationFramework.dll"
$windowsBase = Join-Path $wpfDir "WindowsBase.dll"
$sysXaml = Join-Path $fxDir "System.Xaml.dll"
$sysDrawing = Join-Path $fxDir "System.Drawing.dll"
$sysWinForms = Join-Path $fxDir "System.Windows.Forms.dll"
$sysWebExt = Join-Path $fxDir "System.Web.Extensions.dll"

# 1. TaskbarFolders.Data
Invoke-CscProject `
    -ProjectName "TaskbarFolders.Data" `
    -SourceDir (Join-Path $PSScriptRoot "src\TaskbarFolders.Data") `
    -Target "library" `
    -OutputFile $dataDll `
    -References @("System.dll", "System.Core.dll", $sysWebExt)

# 2. TaskbarFolders.Shell
Invoke-CscProject `
    -ProjectName "TaskbarFolders.Shell" `
    -SourceDir (Join-Path $PSScriptRoot "src\TaskbarFolders.Shell") `
    -Target "library" `
    -OutputFile $shellDll `
    -References @("System.dll", "System.Core.dll", $sysDrawing, $sysWinForms, $presCore, $presFramework, $windowsBase, $sysXaml, $dataDll)

# 3. TaskbarFolders.Launcher
Invoke-CscProject `
    -ProjectName "TaskbarFolders.Launcher" `
    -SourceDir (Join-Path $PSScriptRoot "src\TaskbarFolders.Launcher") `
    -Target "library" `
    -OutputFile $launcherDll `
    -References @("System.dll", "System.Core.dll", $dataDll)

# 4. TaskbarFolders.Panel
Invoke-CscProject `
    -ProjectName "TaskbarFolders.Panel" `
    -SourceDir (Join-Path $PSScriptRoot "src\TaskbarFolders.Panel") `
    -Target "library" `
    -OutputFile $panelDll `
    -References @("System.dll", "System.Core.dll", $sysDrawing, $presCore, $presFramework, $windowsBase, $sysXaml, $dataDll, $launcherDll, $shellDll)

# 5. TaskbarFolders.App
$appExtra = @()
if (Test-Path $icoPath) {
    $appExtra += "/win32icon:$icoPath"
}
$manifestPath = Join-Path $PSScriptRoot "src\TaskbarFolders.App\app.manifest"
if (Test-Path $manifestPath) {
    $appExtra += "/win32manifest:$manifestPath"
}

Invoke-CscProject `
    -ProjectName "TaskbarFolders.App" `
    -SourceDir (Join-Path $PSScriptRoot "src\TaskbarFolders.App") `
    -Target "winexe" `
    -OutputFile $appExe `
    -References @("System.dll", "System.Core.dll", $sysDrawing, $sysWinForms, $presCore, $presFramework, $windowsBase, $sysXaml, $dataDll, $shellDll, $launcherDll, $panelDll) `
    -ExtraArgs $appExtra

$appConfigSrc = Join-Path $PSScriptRoot "src\TaskbarFolders.App\App.config"
$appConfigDst = Join-Path $buildDir "TaskbarFolders.exe.config"
Copy-Item -Path $appConfigSrc -Destination $appConfigDst -Force

$info = Get-Item $appExe
Write-Host ("Build succeeded: {0} ({1:N2} KB)" -f $info.FullName, ($info.Length / 1024.0))
