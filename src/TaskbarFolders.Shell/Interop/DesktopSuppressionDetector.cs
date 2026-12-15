using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace TaskbarFolders.Shell.Interop
{
    /// <summary>
    /// Snapshot describing whether taskbar overlay / popup panel should be suppressed.
    /// </summary>
    public sealed class DesktopSuppressionState
    {
        public DesktopSuppressionState()
        {
            Reason = "None";
        }

        public bool IsFullscreenAppActive { get; set; }
        public bool IsPresentationMode { get; set; }
        public bool IsTaskbarAutoHiddenNow { get; set; }
        public string Reason { get; set; }

        public bool ShouldSuppressOverlay
        {
            get { return IsFullscreenAppActive || IsPresentationMode || IsTaskbarAutoHiddenNow; }
        }
    }

    /// <summary>
    /// Detects fullscreen applications/games, Windows presentation mode, and collapsed auto-hide taskbars
    /// so the button bar and popup panel never block fullscreen content or steal focus.
    /// </summary>
    public sealed class DesktopSuppressionDetector
    {
        private readonly uint _currentProcessId;

        public DesktopSuppressionDetector()
        {
            try
            {
                _currentProcessId = (uint)Process.GetCurrentProcess().Id;
            }
            catch
            {
                _currentProcessId = 0;
            }
        }

        public Func<NativeMethods.QUERY_USER_NOTIFICATION_STATE?> NotificationStateProviderForTest { get; set; }
        public Func<bool?> ForegroundFullscreenProviderForTest { get; set; }

        public DesktopSuppressionState Evaluate(TaskbarGeometry currentGeometry)
        {
            DesktopSuppressionState state = new DesktopSuppressionState();

            NativeMethods.QUERY_USER_NOTIFICATION_STATE quns = QueryNotificationState();
            if (quns == NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_BUSY)
            {
                state.IsFullscreenAppActive = true;
                state.Reason = "QUNS_BUSY";
            }
            else if (quns == NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN)
            {
                state.IsFullscreenAppActive = true;
                state.Reason = "QUNS_RUNNING_D3D_FULL_SCREEN";
            }
            else if (quns == NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_PRESENTATION_MODE)
            {
                state.IsPresentationMode = true;
                state.Reason = "QUNS_PRESENTATION_MODE";
            }

            if (!state.IsFullscreenAppActive && IsForegroundWindowFullscreen())
            {
                state.IsFullscreenAppActive = true;
                if (state.Reason == "None")
                {
                    state.Reason = "ForegroundFullscreenWindow";
                }
            }

            if (currentGeometry != null && currentGeometry.IsTaskbarHiddenNow)
            {
                state.IsTaskbarAutoHiddenNow = true;
                if (state.Reason == "None")
                {
                    state.Reason = "TaskbarAutoHidden";
                }
            }

            return state;
        }

        private NativeMethods.QUERY_USER_NOTIFICATION_STATE QueryNotificationState()
        {
            if (NotificationStateProviderForTest != null)
            {
                NativeMethods.QUERY_USER_NOTIFICATION_STATE? overrideVal = NotificationStateProviderForTest();
                if (overrideVal.HasValue)
                {
                    return overrideVal.Value;
                }
            }

            try
            {
                NativeMethods.QUERY_USER_NOTIFICATION_STATE state;
                int hr = NativeMethods.SHQueryUserNotificationState(out state);
                if (hr == 0)
                {
                    return state;
                }
            }
            catch
            {
                // Ignore shell query error and fall back to accept notifications.
            }

            return NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_ACCEPTS_NOTIFICATIONS;
        }

        private bool IsForegroundWindowFullscreen()
        {
            if (ForegroundFullscreenProviderForTest != null)
            {
                bool? overrideVal = ForegroundFullscreenProviderForTest();
                if (overrideVal.HasValue)
                {
                    return overrideVal.Value;
                }
            }

            try
            {
                IntPtr fgHwnd = NativeMethods.GetForegroundWindow();
                if (fgHwnd == IntPtr.Zero ||
                    !NativeMethods.IsWindowVisible(fgHwnd) ||
                    NativeMethods.IsIconic(fgHwnd))
                {
                    return false;
                }

                uint pid;
                NativeMethods.GetWindowThreadProcessId(fgHwnd, out pid);
                if (_currentProcessId != 0 && pid == _currentProcessId)
                {
                    return false;
                }

                StringBuilder cls = new StringBuilder(128);
                if (NativeMethods.GetClassName(fgHwnd, cls, cls.Capacity) > 0)
                {
                    string className = cls.ToString();
                    if (string.Equals(className, "Progman", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(className, "WorkerW", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(className, "Shell_TrayWnd", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(className, "Shell_SecondaryTrayWnd", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(className, "NotifyIconOverflowWindow", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(className, "TaskListThumbnailWnd", StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                }

                NativeMethods.RECT winRect;
                if (!NativeMethods.GetWindowRect(fgHwnd, out winRect))
                {
                    return false;
                }

                IntPtr hMon = NativeMethods.MonitorFromWindow(fgHwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
                if (hMon == IntPtr.Zero)
                {
                    return false;
                }

                NativeMethods.MONITORINFO mi = new NativeMethods.MONITORINFO();
                mi.cbSize = Marshal.SizeOf(typeof(NativeMethods.MONITORINFO));
                if (!NativeMethods.GetMonitorInfo(hMon, ref mi))
                {
                    return false;
                }

                int monW = mi.rcMonitor.Right - mi.rcMonitor.Left;
                int monH = mi.rcMonitor.Bottom - mi.rcMonitor.Top;
                if (monW <= 0 || monH <= 0)
                {
                    return false;
                }

                const int tolerancePx = 2;
                return winRect.Left <= mi.rcMonitor.Left + tolerancePx &&
                    winRect.Top <= mi.rcMonitor.Top + tolerancePx &&
                    winRect.Right >= mi.rcMonitor.Right - tolerancePx &&
                    winRect.Bottom >= mi.rcMonitor.Bottom - tolerancePx;
            }
            catch
            {
                return false;
            }
        }
    }
}
