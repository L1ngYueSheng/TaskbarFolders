$ErrorActionPreference = "Stop"

$repoRoot = Split-Path $PSScriptRoot -Parent
$exePath = Join-Path $repoRoot "build\TaskbarFolders.exe"
if (-not (Test-Path $exePath)) {
    throw "Executable not found at $exePath. Run build.ps1 first."
}

$existing = Get-Process -Name "TaskbarFolders" -ErrorAction SilentlyContinue
if ($existing) {
    throw "A TaskbarFolders process is already running before the smoke test started."
}

Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;

public static class Tf01TestWin32
{
    public const int WM_CLOSE = 0x0010;
    public const uint GA_ROOT = 2;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr FindWindow(IntPtr lpClassName, string lpWindowName);

    public static IntPtr FindHostWindow()
    {
        return FindWindow(IntPtr.Zero, "TaskbarFolders_HostWindow_v1");
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int RegisterWindowMessage(string lpString);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern IntPtr GetParent(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern IntPtr GetAncestor(IntPtr hWnd, uint gaFlags);
}
"@

$logDir = Join-Path $env:LOCALAPPDATA "TaskbarFolders\logs"
$logFile = Join-Path $logDir ("taskbarfolders-{0}.log" -f (Get-Date -Format "yyyyMMdd"))
$baselineLength = 0L
if (Test-Path $logFile) {
    $baselineLength = (Get-Item $logFile).Length
}

function Get-NewLogContent {
    if (-not (Test-Path $logFile)) {
        return ""
    }
    $fs = New-Object System.IO.FileStream($logFile, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
    try {
        if ($fs.Length -le $baselineLength) {
            return ""
        }
        $fs.Seek($baselineLength, [System.IO.SeekOrigin]::Begin) | Out-Null
        $sr = New-Object System.IO.StreamReader($fs, [System.Text.Encoding]::UTF8)
        try {
            return $sr.ReadToEnd()
        }
        finally {
            $sr.Dispose()
        }
    }
    finally {
        $fs.Dispose()
    }
}

function Wait-ForLogPattern {
    param(
        [string]$Pattern,
        [int]$TimeoutMs = 3000
    )
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
        $content = Get-NewLogContent
        if ($content.Contains($Pattern)) {
            return $true
        }
        Start-Sleep -Milliseconds 100
    }
    return $false
}

function Assert-True {
    param(
        [bool]$Condition,
        [string]$Message
    )
    if (-not $Condition) {
        throw "ASSERTION FAILED: $Message"
    }
}

$primaryProc = $null
try {
    Write-Host "[1/4] Starting primary instance..."
    $primaryProc = Start-Process -FilePath $exePath -PassThru

    $hostHwnd = [IntPtr]::Zero
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt 5000) {
        $hostHwnd = [Tf01TestWin32]::FindHostWindow()
        if ($hostHwnd -ne [IntPtr]::Zero) {
            break
        }
        Start-Sleep -Milliseconds 100
    }

    Assert-True ($hostHwnd -ne [IntPtr]::Zero) "Hidden host window TaskbarFolders_HostWindow_v1 was not created within 5s."
    $primaryProc.Refresh()
    Assert-True (-not $primaryProc.HasExited) "Primary process exited unexpectedly."
    Assert-True ($primaryProc.MainWindowHandle -eq [IntPtr]::Zero) "Expected no visible MainWindowHandle."
    Assert-True (-not [Tf01TestWin32]::IsWindowVisible($hostHwnd)) "Host window should remain hidden."
    Assert-True ([Tf01TestWin32]::GetParent($hostHwnd) -eq [IntPtr]::Zero) "Host window GetParent must be 0 (not HWND_MESSAGE)."
    Assert-True ([Tf01TestWin32]::GetAncestor($hostHwnd, [Tf01TestWin32]::GA_ROOT) -eq $hostHwnd) "Host window must be a top-level root window."
    Assert-True (Wait-ForLogPattern -Pattern "TaskbarFolders resident startup complete." -TimeoutMs 3000) "Startup log entry missing."
    Write-Host ("  PASS: Primary resident (PID={0}, HostHWND=0x{1:X})" -f $primaryProc.Id, $hostHwnd.ToInt64())

    Write-Host "[2/4] Testing single-instance guard..."
    $sw2 = [System.Diagnostics.Stopwatch]::StartNew()
    $secondProc = Start-Process -FilePath $exePath -PassThru
    $exitedInTime = $secondProc.WaitForExit(3000)
    $sw2.Stop()
    if (-not $exitedInTime) {
        try { $secondProc.Kill() } catch {}
        throw "Second instance did not exit within 3 seconds."
    }
    Assert-True ($secondProc.ExitCode -eq 0) ("Second instance exited with code {0}, expected 0." -f $secondProc.ExitCode)
    $runningCount = @(Get-Process -Name "TaskbarFolders" -ErrorAction SilentlyContinue).Count
    Assert-True ($runningCount -eq 1) ("Expected 1 running process, found {0}." -f $runningCount)
    Assert-True (Wait-ForLogPattern -Pattern "Handling second-instance activation on UI thread." -TimeoutMs 2500) "Primary did not log second-instance activation."
    Assert-True (Wait-ForLogPattern -Pattern "received activation request." -TimeoutMs 2500) "Taskbar UI host did not receive activation."
    Write-Host ("  PASS: Second instance exited with 0 in {0}ms; single process confirmed." -f $sw2.ElapsedMilliseconds)

    Write-Host "[3/4] Simulating TaskbarCreated broadcast..."
    $wmTaskbarCreated = [Tf01TestWin32]::RegisterWindowMessage("TaskbarCreated")
    Assert-True ($wmTaskbarCreated -ne 0) "RegisterWindowMessage(TaskbarCreated) returned 0."
    $postedTc = [Tf01TestWin32]::PostMessage($hostHwnd, $wmTaskbarCreated, [IntPtr]::Zero, [IntPtr]::Zero)
    Assert-True $postedTc "PostMessage(TaskbarCreated) failed."
    Assert-True (Wait-ForLogPattern -Pattern "System tray NotifyIcon rebuilt." -TimeoutMs 2500) "Tray icon rebuild log missing."
    Assert-True (Wait-ForLogPattern -Pattern "Taskbar UI host rebuilt (count=1)." -TimeoutMs 2500) "Taskbar UI host rebuild log missing."
    Write-Host "  PASS: TaskbarCreated triggered tray icon + taskbar UI host rebuild."

    Write-Host "[4/4] Testing clean shutdown via WM_CLOSE..."
    $postedClose = [Tf01TestWin32]::PostMessage($hostHwnd, [Tf01TestWin32]::WM_CLOSE, [IntPtr]::Zero, [IntPtr]::Zero)
    Assert-True $postedClose "PostMessage(WM_CLOSE) failed."
    $cleanExited = $primaryProc.WaitForExit(5000)
    Assert-True $cleanExited "Primary process did not exit within 5 seconds after WM_CLOSE."
    Assert-True ($primaryProc.ExitCode -eq 0) ("Primary process exited with code {0}, expected 0." -f $primaryProc.ExitCode)
    $remainingCount = @(Get-Process -Name "TaskbarFolders" -ErrorAction SilentlyContinue).Count
    Assert-True ($remainingCount -eq 0) ("Expected 0 TaskbarFolders processes after exit, found {0}." -f $remainingCount)
    $afterHwnd = [Tf01TestWin32]::FindHostWindow()
    Assert-True ($afterHwnd -eq [IntPtr]::Zero) "Host window still exists after exit."
    Assert-True (Wait-ForLogPattern -Pattern "Clean exit requested from: WM_CLOSE" -TimeoutMs 2000) "Clean exit request log missing."
    Assert-True (Wait-ForLogPattern -Pattern "TaskbarFolders cleanly shut down." -TimeoutMs 2000) "Clean shutdown log missing."
    Write-Host "  PASS: Clean shutdown verified (ExitCode=0, 0 lingering processes/windows)."

    Write-Host ""
    Write-Host "ALL TF-01 SMOKE TESTS PASSED."
}
finally {
    if ($primaryProc -ne $null -and -not $primaryProc.HasExited) {
        try { $primaryProc.Kill() } catch {}
    }
    Get-Process -Name "TaskbarFolders" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
}
