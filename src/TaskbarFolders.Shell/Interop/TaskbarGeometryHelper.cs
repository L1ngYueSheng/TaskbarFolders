using System;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;
using TaskbarFolders.Shell.Models;

namespace TaskbarFolders.Shell.Interop
{
    /// <summary>
    /// Snapshot of monitor display bounds and DPI scaling factors.
    /// </summary>
    public sealed class MonitorDisplayInfo
    {
        public MonitorDisplayInfo()
        {
            DpiScaleX = 1.0;
            DpiScaleY = 1.0;
        }

        public Rect MonitorRectPx { get; set; }
        public Rect WorkAreaRectPx { get; set; }
        public double DpiScaleX { get; set; }
        public double DpiScaleY { get; set; }
    }

    /// <summary>
    /// Snapshot of current Windows taskbar position, edge, tray area, monitor work area, and DPI in physical pixels.
    /// </summary>
    public sealed class TaskbarGeometry
    {
        public TaskbarGeometry()
        {
            MonitorDpiScaleX = 1.0;
            MonitorDpiScaleY = 1.0;
        }

        public TaskbarEdge Edge { get; set; }
        public Rect TaskbarRectPx { get; set; }
        public Rect TrayNotifyRectPx { get; set; }
        public bool HasTrayNotifyRect { get; set; }
        public Rect WorkAreaRectPx { get; set; }
        public Rect MonitorRectPx { get; set; }
        public double MonitorDpiScaleX { get; set; }
        public double MonitorDpiScaleY { get; set; }
        public bool IsAutoHideTaskbar { get; set; }
        public bool IsTaskbarHiddenNow { get; set; }

        public bool Equals(TaskbarGeometry other)
        {
            if (other == null)
            {
                return false;
            }
            return Edge == other.Edge
                && TaskbarRectPx == other.TaskbarRectPx
                && TrayNotifyRectPx == other.TrayNotifyRectPx
                && HasTrayNotifyRect == other.HasTrayNotifyRect
                && WorkAreaRectPx == other.WorkAreaRectPx
                && MonitorRectPx == other.MonitorRectPx
                && Math.Abs(MonitorDpiScaleX - other.MonitorDpiScaleX) < 0.001
                && Math.Abs(MonitorDpiScaleY - other.MonitorDpiScaleY) < 0.001
                && IsAutoHideTaskbar == other.IsAutoHideTaskbar
                && IsTaskbarHiddenNow == other.IsTaskbarHiddenNow;
        }
    }

    /// <summary>
    /// Queries Windows taskbar geometry and computes docked DIP coordinates for the button bar window.
    /// </summary>
    public static class TaskbarGeometryHelper
    {
        /// <summary>
        /// Queries the current Shell_TrayWnd / AppBar position, TrayNotifyWnd bounds, and monitor bounds.
        /// </summary>
        public static TaskbarGeometry QueryTaskbarGeometry()
        {
            TaskbarGeometry geo = new TaskbarGeometry();
            geo.Edge = TaskbarEdge.Bottom;

            IntPtr taskbarHwnd = NativeMethods.FindWindow("Shell_TrayWnd", null);
            NativeMethods.RECT tbRect = new NativeMethods.RECT();
            bool hasTaskbarRect = taskbarHwnd != IntPtr.Zero && NativeMethods.GetWindowRect(taskbarHwnd, out tbRect);

            NativeMethods.APPBARDATA abd = new NativeMethods.APPBARDATA();
            abd.cbSize = Marshal.SizeOf(typeof(NativeMethods.APPBARDATA));
            abd.hWnd = taskbarHwnd;
            IntPtr abResult = NativeMethods.SHAppBarMessage(NativeMethods.ABM_GETTASKBARPOS, ref abd);

            if (abResult != IntPtr.Zero)
            {
                geo.Edge = ToTaskbarEdge(abd.uEdge);
                if (!hasTaskbarRect)
                {
                    tbRect = abd.rc;
                    hasTaskbarRect = true;
                }
            }

            if (hasTaskbarRect)
            {
                geo.TaskbarRectPx = ToWpfRect(tbRect);
            }

            if (taskbarHwnd != IntPtr.Zero)
            {
                IntPtr trayHwnd = NativeMethods.FindWindowEx(taskbarHwnd, IntPtr.Zero, "TrayNotifyWnd", null);
                NativeMethods.RECT trayRect;
                if (trayHwnd != IntPtr.Zero && NativeMethods.GetWindowRect(trayHwnd, out trayRect))
                {
                    Rect r = ToWpfRect(trayRect);
                    if (r.Width > 0 && r.Height > 0)
                    {
                        geo.TrayNotifyRectPx = r;
                        geo.HasTrayNotifyRect = true;
                    }
                }
            }

            bool gotMonitor = false;
            IntPtr taskbarMonitor = IntPtr.Zero;
            if (taskbarHwnd != IntPtr.Zero)
            {
                taskbarMonitor = NativeMethods.MonitorFromWindow(taskbarHwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
                if (taskbarMonitor != IntPtr.Zero)
                {
                    NativeMethods.MONITORINFO mi = new NativeMethods.MONITORINFO();
                    mi.cbSize = Marshal.SizeOf(typeof(NativeMethods.MONITORINFO));
                    if (NativeMethods.GetMonitorInfo(taskbarMonitor, ref mi))
                    {
                        geo.MonitorRectPx = ToWpfRect(mi.rcMonitor);
                        geo.WorkAreaRectPx = ToWpfRect(mi.rcWork);
                        gotMonitor = true;
                    }
                }
            }

            if (!gotMonitor)
            {
                System.Drawing.Rectangle bounds = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                System.Drawing.Rectangle work = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
                geo.MonitorRectPx = new Rect(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
                geo.WorkAreaRectPx = new Rect(work.Left, work.Top, work.Width, work.Height);
            }

            double scaleX;
            double scaleY;
            if (taskbarMonitor != IntPtr.Zero && TryGetDpiScaleForMonitor(taskbarMonitor, out scaleX, out scaleY))
            {
                geo.MonitorDpiScaleX = scaleX;
                geo.MonitorDpiScaleY = scaleY;
            }
            else
            {
                geo.MonitorDpiScaleX = 1.0;
                geo.MonitorDpiScaleY = 1.0;
            }

            NativeMethods.APPBARDATA stateAbd = new NativeMethods.APPBARDATA();
            stateAbd.cbSize = Marshal.SizeOf(typeof(NativeMethods.APPBARDATA));
            stateAbd.hWnd = taskbarHwnd;
            IntPtr stateResult = NativeMethods.SHAppBarMessage(NativeMethods.ABM_GETSTATE, ref stateAbd);
            uint stateFlags = unchecked((uint)stateResult.ToInt64());
            geo.IsAutoHideTaskbar = (stateFlags & NativeMethods.ABS_AUTOHIDE) != 0;

            if (!hasTaskbarRect)
            {
                geo.TaskbarRectPx = new Rect(
                    geo.MonitorRectPx.Left,
                    geo.WorkAreaRectPx.Bottom,
                    geo.MonitorRectPx.Width,
                    Math.Max(40, geo.MonitorRectPx.Bottom - geo.WorkAreaRectPx.Bottom));
                geo.Edge = TaskbarEdge.Bottom;
            }
            else if (abResult == IntPtr.Zero)
            {
                geo.Edge = InferEdge(geo.TaskbarRectPx, geo.MonitorRectPx);
            }

            geo.IsTaskbarHiddenNow = IsTaskbarCollapsedAutoHide(geo);
            return geo;
        }

        /// <summary>
        /// Queries per-monitor DPI scaling factor (1.0 == 96 DPI).
        /// </summary>
        public static bool TryGetDpiScaleForMonitor(IntPtr hMonitor, out double scaleX, out double scaleY)
        {
            scaleX = 1.0;
            scaleY = 1.0;
            if (hMonitor == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                uint dpiX;
                uint dpiY;
                int hr = NativeMethods.GetDpiForMonitor(hMonitor, NativeMethods.MDT_EFFECTIVE_DPI, out dpiX, out dpiY);
                if (hr == 0 && dpiX >= 48 && dpiY >= 48)
                {
                    scaleX = Math.Max(0.5, Math.Min(4.0, dpiX / 96.0));
                    scaleY = Math.Max(0.5, Math.Min(4.0, dpiY / 96.0));
                    return true;
                }
            }
            catch
            {
                // Fallback to 1.0 on older OS builds without shcore.dll.
            }
            return false;
        }

        /// <summary>
        /// Queries monitor bounds, work area, and effective DPI scale for the monitor containing screenPointPx.
        /// </summary>
        public static MonitorDisplayInfo QueryMonitorInfoForPointPx(Point screenPointPx)
        {
            NativeMethods.POINT pt = new NativeMethods.POINT();
            pt.X = (int)Math.Round(screenPointPx.X);
            pt.Y = (int)Math.Round(screenPointPx.Y);
            IntPtr hMon = NativeMethods.MonitorFromPoint(pt, NativeMethods.MONITOR_DEFAULTTONEAREST);
            return BuildMonitorDisplayInfo(hMon);
        }

        /// <summary>
        /// Queries monitor bounds, work area, and effective DPI scale for a window handle.
        /// </summary>
        public static MonitorDisplayInfo QueryMonitorInfoForWindow(IntPtr hwnd)
        {
            IntPtr hMon = hwnd != IntPtr.Zero
                ? NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST)
                : IntPtr.Zero;
            return BuildMonitorDisplayInfo(hMon);
        }

        /// <summary>
        /// Determines whether an auto-hide taskbar is currently collapsed to a thin edge strip or offscreen.
        /// </summary>
        public static bool IsTaskbarCollapsedAutoHide(TaskbarGeometry geo)
        {
            if (geo == null || !geo.IsAutoHideTaskbar)
            {
                return false;
            }
            if (geo.MonitorRectPx.Width <= 0 || geo.MonitorRectPx.Height <= 0 ||
                geo.TaskbarRectPx.Width <= 0 || geo.TaskbarRectPx.Height <= 0)
            {
                return false;
            }

            Rect intersection = Rect.Intersect(geo.TaskbarRectPx, geo.MonitorRectPx);
            if (intersection.IsEmpty || intersection.Width <= 0 || intersection.Height <= 0)
            {
                return true;
            }

            if (geo.Edge == TaskbarEdge.Left || geo.Edge == TaskbarEdge.Right)
            {
                return intersection.Width <= 6.0;
            }
            return intersection.Height <= 6.0;
        }

        private static MonitorDisplayInfo BuildMonitorDisplayInfo(IntPtr hMon)
        {
            MonitorDisplayInfo info = new MonitorDisplayInfo();
            bool gotMonitor = false;
            if (hMon != IntPtr.Zero)
            {
                NativeMethods.MONITORINFO mi = new NativeMethods.MONITORINFO();
                mi.cbSize = Marshal.SizeOf(typeof(NativeMethods.MONITORINFO));
                if (NativeMethods.GetMonitorInfo(hMon, ref mi))
                {
                    info.MonitorRectPx = ToWpfRect(mi.rcMonitor);
                    info.WorkAreaRectPx = ToWpfRect(mi.rcWork);
                    gotMonitor = true;
                }
            }

            if (!gotMonitor)
            {
                System.Drawing.Rectangle bounds = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                System.Drawing.Rectangle work = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
                info.MonitorRectPx = new Rect(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
                info.WorkAreaRectPx = new Rect(work.Left, work.Top, work.Width, work.Height);
            }

            double scaleX;
            double scaleY;
            if (TryGetDpiScaleForMonitor(hMon, out scaleX, out scaleY))
            {
                info.DpiScaleX = scaleX;
                info.DpiScaleY = scaleY;
            }

            return info;
        }

        /// <summary>
        /// Computes docked Left/Top coordinates in DIPs so the button bar sits snugly against the taskbar edge
        /// near TrayNotifyWnd without overlapping the system tray or exceeding monitor work area.
        /// </summary>
        public static Point ComputeDockedWindowPositionDip(
            TaskbarGeometry geo,
            double windowWidthDip,
            double windowHeightDip,
            double dpiX,
            double dpiY)
        {
            double scaleX = dpiX > 0.1 ? dpiX : 1.0;
            double scaleY = dpiY > 0.1 ? dpiY : 1.0;
            Point px = ComputeDockedWindowPositionPx(geo, windowWidthDip, windowHeightDip, scaleX, scaleY);
            return new Point(px.X / scaleX, px.Y / scaleY);
        }

        /// <summary>
        /// Computes docked Left/Top coordinates in physical pixels on the taskbar's monitor.
        /// </summary>
        public static Point ComputeDockedWindowPositionPx(
            TaskbarGeometry geo,
            double windowWidthDip,
            double windowHeightDip,
            double dpiX,
            double dpiY)
        {
            if (geo == null)
            {
                return new Point(100, 100);
            }

            double scaleX = dpiX > 0.1 ? dpiX : 1.0;
            double scaleY = dpiY > 0.1 ? dpiY : 1.0;

            double barW = Math.Max(1.0, windowWidthDip) * scaleX;
            double barH = Math.Max(1.0, windowHeightDip) * scaleY;

            double marginX = Math.Round(4.0 * scaleX);
            double marginY = Math.Round(4.0 * scaleY);
            Rect tb = geo.TaskbarRectPx;
            Rect work = geo.WorkAreaRectPx;
            Rect mon = geo.MonitorRectPx;

            double xPx;
            double yPx;

            switch (geo.Edge)
            {
                case TaskbarEdge.Top:
                    yPx = tb.Bottom + marginY;
                    if (geo.HasTrayNotifyRect)
                    {
                        xPx = geo.TrayNotifyRectPx.Left - barW - marginX;
                    }
                    else
                    {
                        xPx = tb.Right - barW - marginX;
                    }
                    break;

                case TaskbarEdge.Left:
                    xPx = tb.Right + marginX;
                    if (geo.HasTrayNotifyRect)
                    {
                        yPx = geo.TrayNotifyRectPx.Top - barH - marginY;
                    }
                    else
                    {
                        yPx = tb.Bottom - barH - marginY;
                    }
                    break;

                case TaskbarEdge.Right:
                    xPx = tb.Left - barW - marginX;
                    if (geo.HasTrayNotifyRect)
                    {
                        yPx = geo.TrayNotifyRectPx.Top - barH - marginY;
                    }
                    else
                    {
                        yPx = tb.Bottom - barH - marginY;
                    }
                    break;

                case TaskbarEdge.Bottom:
                default:
                    yPx = tb.Top - barH - marginY;
                    if (geo.HasTrayNotifyRect)
                    {
                        xPx = geo.TrayNotifyRectPx.Left - barW - marginX;
                    }
                    else
                    {
                        xPx = tb.Right - barW - marginX;
                    }
                    break;
            }

            // Clamp within monitor work area (falling back to monitor bounds if auto-hide taskbar collapses work area).
            double minX = Math.Max(mon.Left + marginX, work.Left + marginX);
            double maxX = Math.Min(mon.Right - barW - marginX, work.Right - barW - marginX);
            double minY = Math.Max(mon.Top + marginY, work.Top + marginY);
            double maxY = Math.Min(mon.Bottom - barH - marginY, work.Bottom - barH - marginY);

            if (maxX >= minX)
            {
                xPx = Math.Max(minX, Math.Min(maxX, xPx));
            }
            else
            {
                xPx = mon.Left + marginX;
            }

            if (maxY >= minY)
            {
                yPx = Math.Max(minY, Math.Min(maxY, yPx));
            }
            else
            {
                yPx = mon.Top + marginY;
            }

            return new Point(xPx, yPx);
        }

        /// <summary>
        /// Reads HKCU Personalize\AppsUseLightTheme (defaults to dark=false if unavailable).
        /// </summary>
        public static bool IsSystemAppsLightTheme()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("AppsUseLightTheme");
                        if (val is int)
                        {
                            return ((int)val) != 0;
                        }
                    }
                }
            }
            catch
            {
                // Default to dark if registry read fails.
            }
            return false;
        }

        private static TaskbarEdge ToTaskbarEdge(uint edge)
        {
            switch (edge)
            {
                case NativeMethods.ABE_LEFT:
                    return TaskbarEdge.Left;
                case NativeMethods.ABE_TOP:
                    return TaskbarEdge.Top;
                case NativeMethods.ABE_RIGHT:
                    return TaskbarEdge.Right;
                case NativeMethods.ABE_BOTTOM:
                default:
                    return TaskbarEdge.Bottom;
            }
        }

        private static TaskbarEdge InferEdge(Rect tb, Rect mon)
        {
            if (tb.Width < tb.Height)
            {
                double distLeft = Math.Abs(tb.Left - mon.Left);
                double distRight = Math.Abs(mon.Right - tb.Right);
                return distLeft <= distRight ? TaskbarEdge.Left : TaskbarEdge.Right;
            }
            double distTop = Math.Abs(tb.Top - mon.Top);
            double distBottom = Math.Abs(mon.Bottom - tb.Bottom);
            return distTop < distBottom ? TaskbarEdge.Top : TaskbarEdge.Bottom;
        }

        private static Rect ToWpfRect(NativeMethods.RECT r)
        {
            int w = Math.Max(0, r.Right - r.Left);
            int h = Math.Max(0, r.Bottom - r.Top);
            return new Rect(r.Left, r.Top, w, h);
        }
    }
}
