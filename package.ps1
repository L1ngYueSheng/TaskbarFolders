$ErrorActionPreference = "Stop"

$repoRoot = $PSScriptRoot
$buildScript = Join-Path $repoRoot "build.ps1"
$buildDir = Join-Path $repoRoot "build"
$distRoot = Join-Path $repoRoot "dist"
$portableDir = Join-Path $distRoot "TaskbarFolders-Portable"
$zipPath = Join-Path $distRoot "TaskbarFolders-Portable-x64.zip"
$shaPath = Join-Path $distRoot "SHA256SUMS.txt"

Write-Host "[1/4] Building Release x64 binaries..."
& $buildScript
if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE"
}

Write-Host "[2/4] Staging portable delivery folder..."
if (Test-Path $portableDir) {
    Remove-Item -Path $portableDir -Recurse -Force
}
if (-not (Test-Path $distRoot)) {
    New-Item -ItemType Directory -Force -Path $distRoot | Out-Null
}
New-Item -ItemType Directory -Force -Path $portableDir | Out-Null

$runtimeFiles = @(
    "TaskbarFolders.exe",
    "TaskbarFolders.exe.config",
    "TaskbarFolders.Data.dll",
    "TaskbarFolders.Shell.dll",
    "TaskbarFolders.Launcher.dll",
    "TaskbarFolders.Panel.dll"
)

foreach ($f in $runtimeFiles) {
    $src = Join-Path $buildDir $f
    if (-not (Test-Path $src)) {
        throw "Expected build artifact missing: $src"
    }
    Copy-Item -Path $src -Destination (Join-Path $portableDir $f) -Force
}

$readmeSrc = Join-Path $repoRoot "README.md"
$guideSrc = Join-Path $repoRoot "使用说明.txt"
$licenseSrc = Join-Path $repoRoot "LICENSE"
$installSrc = Join-Path $repoRoot "tools\Install.ps1"
$uninstallSrc = Join-Path $repoRoot "tools\Uninstall.ps1"

Copy-Item -Path $readmeSrc -Destination (Join-Path $portableDir "README.md") -Force
Copy-Item -Path $guideSrc -Destination (Join-Path $portableDir "使用说明.txt") -Force
Copy-Item -Path $licenseSrc -Destination (Join-Path $portableDir "LICENSE") -Force
Copy-Item -Path $installSrc -Destination (Join-Path $portableDir "Install.ps1") -Force
Copy-Item -Path $uninstallSrc -Destination (Join-Path $portableDir "Uninstall.ps1") -Force

Write-Host "[3/4] Creating portable ZIP archive..."
if (Test-Path $zipPath) {
    Remove-Item -Path $zipPath -Force
}
Compress-Archive -Path $portableDir -DestinationPath $zipPath -Force

Write-Host "[4/4] Computing SHA256 checksums..."
$hashLines = New-Object System.Collections.Generic.List[string]
foreach ($f in $runtimeFiles) {
    $h = Get-FileHash -Path (Join-Path $portableDir $f) -Algorithm SHA256
    $hashLines.Add(("{0}  TaskbarFolders-Portable\{1}" -f $h.Hash, $f))
}
$zipHash = Get-FileHash -Path $zipPath -Algorithm SHA256
$hashLines.Add(("{0}  TaskbarFolders-Portable-x64.zip" -f $zipHash.Hash))

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllLines($shaPath, $hashLines.ToArray(), $utf8NoBom)

$zipInfo = Get-Item $zipPath
Write-Host ("Portable package created: {0} ({1:N2} KB)" -f $zipInfo.FullName, ($zipInfo.Length / 1024.0))
