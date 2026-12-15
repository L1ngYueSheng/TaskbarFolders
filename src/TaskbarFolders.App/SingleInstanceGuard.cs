using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using TaskbarFolders.Data.Diagnostics;
using TaskbarFolders.Shell.Interop;

namespace TaskbarFolders.App
{
    /// <summary>
    /// Ensures only a single instance of TaskbarFolders runs in the current user session
    /// and notifies the existing instance when launched again.
    /// </summary>
    internal sealed class SingleInstanceGuard : IDisposable
    {
        private const string MutexName = @"Local\TaskbarFolders_SingleInstance_Mutex_v1";
        private Mutex _mutex;
        private bool _ownsMutex;
        private bool _disposed;

        /// <summary>
        /// Attempts to acquire the single-instance mutex. Returns true for the primary instance.
        /// </summary>
        public bool TryAcquire()
        {
            bool createdNew;
            _mutex = new Mutex(true, MutexName, out createdNew);
            if (createdNew)
            {
                _ownsMutex = true;
                return true;
            }

            try
            {
                // Handle abandoned mutex gracefully if a prior instance crashed.
                if (_mutex.WaitOne(0, false))
                {
                    _ownsMutex = true;
                    return true;
                }
            }
            catch (AbandonedMutexException)
            {
                AppLogger.Warn("Acquired an abandoned single-instance mutex from a crashed prior instance.");
                _ownsMutex = true;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Finds the primary instance's hidden host window and posts the activation message.
        /// Retries briefly in case the primary instance is still completing startup.
        /// </summary>
        public bool NotifyExistingInstance()
        {
            int msg = NativeMethods.RegisterWindowMessage(NativeMethods.ActivateMessageName);
            if (msg == 0)
            {
                AppLogger.Warn("RegisterWindowMessage failed when notifying existing instance.");
                return false;
            }

            for (int attempt = 0; attempt < 5; attempt++)
            {
                IntPtr hwnd = NativeMethods.FindWindow(null, NativeMethods.HostWindowTitle);
                if (hwnd != IntPtr.Zero && NativeMethods.IsWindow(hwnd))
                {
                    bool posted = NativeMethods.PostMessage(hwnd, msg, IntPtr.Zero, IntPtr.Zero);
                    AppLogger.Info(string.Format(
                        "Notified existing instance HWND=0x{0:X} (PostMessage={1}).",
                        hwnd.ToInt64(),
                        posted));
                    return posted;
                }
                Thread.Sleep(100);
            }

            AppLogger.Warn("Existing instance host window was not found after 5 attempts.");
            return false;
        }

        /// <summary>
        /// Sends a WM_COPYDATA request to the primary instance to toggle a specific pinned folder popup at cursor coordinates.
        /// </summary>
        public bool NotifyOpenFolder(string folderId, int cursorX, int cursorY)
        {
            if (string.IsNullOrEmpty(folderId))
            {
                return false;
            }

            string payload = string.Format(CultureInfo.InvariantCulture, "{0}|{1}|{2}", folderId.Trim(), cursorX, cursorY);
            byte[] bytes = Encoding.UTF8.GetBytes(payload);
            IntPtr buffer = Marshal.AllocHGlobal(bytes.Length);
            try
            {
                Marshal.Copy(bytes, 0, buffer, bytes.Length);
                NativeMethods.COPYDATASTRUCT cds = new NativeMethods.COPYDATASTRUCT();
                cds.dwData = NativeMethods.OpenFolderCopyDataTag;
                cds.cbData = bytes.Length;
                cds.lpData = buffer;

                for (int attempt = 0; attempt < 5; attempt++)
                {
                    IntPtr hwnd = NativeMethods.FindWindow(null, NativeMethods.HostWindowTitle);
                    if (hwnd != IntPtr.Zero && NativeMethods.IsWindow(hwnd))
                    {
                        uint targetPid;
                        NativeMethods.GetWindowThreadProcessId(hwnd, out targetPid);
                        NativeMethods.AllowSetForegroundWindow(targetPid != 0 ? (int)targetPid : NativeMethods.ASFW_ANY);
                        NativeMethods.SendMessage(hwnd, NativeMethods.WM_COPYDATA, IntPtr.Zero, ref cds);
                        AppLogger.Info(string.Format(
                            "Sent WM_COPYDATA open-folder '{0}' @({1},{2}) to HWND=0x{3:X}.",
                            folderId,
                            cursorX,
                            cursorY,
                            hwnd.ToInt64()));
                        return true;
                    }
                    Thread.Sleep(100);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }

            return false;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;

            if (_mutex != null)
            {
                if (_ownsMutex)
                {
                    try
                    {
                        _mutex.ReleaseMutex();
                    }
                    catch (ApplicationException)
                    {
                        // Ignore if already released or owned by another thread during shutdown.
                    }
                    _ownsMutex = false;
                }
                _mutex.Dispose();
                _mutex = null;
            }
        }
    }
}
