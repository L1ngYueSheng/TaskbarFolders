using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using TaskbarFolders.Data.Diagnostics;
using TaskbarFolders.Shell.Interop;
using TaskbarFolders.Shell.Models;

namespace TaskbarFolders.Shell.Host
{
    /// <summary>
    /// Hidden top-level Win32 message window that receives TaskbarCreated broadcasts,
    /// single-instance activation signals, and close/session-ending messages.
    /// </summary>
    public sealed class ShellMessageWindow : NativeWindow, IDisposable
    {
        public const int GlobalPopupHotkeyId = 0x5446;

        private readonly int _wmTaskbarCreated;
        private readonly int _wmActivate;
        private bool _hotkeyRegistered;
        private bool _disposed;

        public event EventHandler TaskbarCreated;
        public event EventHandler SecondInstanceActivated;
        public event EventHandler GlobalHotkeyPressed;
        public event EventHandler<OpenFolderRequestEventArgs> OpenFolderRequested;
        public event EventHandler CloseRequested;
        public event EventHandler SessionEnding;
        public event EventHandler DisplayOrWorkAreaChanged;
        public event EventHandler SystemThemeChanged;

        /// <summary>
        /// Initializes and creates the hidden top-level host window.
        /// Must be created on the UI thread with an active message loop.
        /// </summary>
        public ShellMessageWindow()
        {
            _wmTaskbarCreated = NativeMethods.RegisterWindowMessage(NativeMethods.TaskbarCreatedMessageName);
            _wmActivate = NativeMethods.RegisterWindowMessage(NativeMethods.ActivateMessageName);

            CreateParams cp = new CreateParams();
            cp.Caption = NativeMethods.HostWindowTitle;
            cp.Style = unchecked((int)NativeMethods.WS_POPUP);
            cp.ExStyle = NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
            cp.X = 0;
            cp.Y = 0;
            cp.Width = 0;
            cp.Height = 0;
            // Must be top-level (IntPtr.Zero, NOT HWND_MESSAGE) to receive TaskbarCreated broadcasts.
            cp.Parent = IntPtr.Zero;

            CreateHandle(cp);

            AppLogger.Info(string.Format(
                "ShellMessageWindow created. HWND=0x{0:X}, TaskbarCreatedMsg=0x{1:X}, ActivateMsg=0x{2:X}",
                Handle.ToInt64(),
                _wmTaskbarCreated,
                _wmActivate));
        }

        protected override void WndProc(ref Message m)
        {
            if (_wmTaskbarCreated != 0 && m.Msg == _wmTaskbarCreated)
            {
                AppLogger.Info("Received TaskbarCreated message (Explorer taskbar initialized/restarted).");
                RaiseEvent(TaskbarCreated);
                return;
            }

            if (_wmActivate != 0 && m.Msg == _wmActivate)
            {
                AppLogger.Info("Received second-instance activation signal.");
                RaiseEvent(SecondInstanceActivated);
                return;
            }

            if (m.Msg == NativeMethods.WM_COPYDATA)
            {
                if (TryHandleCopyData(m.LParam))
                {
                    m.Result = new IntPtr(1);
                    return;
                }
            }

            if (m.Msg == NativeMethods.WM_HOTKEY && m.WParam.ToInt32() == GlobalPopupHotkeyId)
            {
                RaiseEvent(GlobalHotkeyPressed);
                return;
            }

            if (m.Msg == NativeMethods.WM_CLOSE)
            {
                AppLogger.Info("Received WM_CLOSE on ShellMessageWindow.");
                RaiseEvent(CloseRequested);
                return;
            }

            if (m.Msg == NativeMethods.WM_ENDSESSION && m.WParam != IntPtr.Zero)
            {
                AppLogger.Info("Received WM_ENDSESSION (session ending).");
                RaiseEvent(SessionEnding);
                return;
            }

            if (m.Msg == NativeMethods.WM_DISPLAYCHANGE)
            {
                RaiseEvent(DisplayOrWorkAreaChanged);
            }
            else if (m.Msg == NativeMethods.WM_SETTINGCHANGE)
            {
                string area = null;
                if (m.LParam != IntPtr.Zero)
                {
                    try
                    {
                        area = Marshal.PtrToStringUni(m.LParam);
                    }
                    catch
                    {
                        area = null;
                    }
                }
                if (!string.IsNullOrEmpty(area) &&
                    string.Equals(area, "ImmersiveColorSet", StringComparison.OrdinalIgnoreCase))
                {
                    RaiseEvent(SystemThemeChanged);
                }
                RaiseEvent(DisplayOrWorkAreaChanged);
            }

            base.WndProc(ref m);
        }

        private bool TryHandleCopyData(IntPtr lParam)
        {
            if (lParam == IntPtr.Zero)
            {
                return false;
            }
            try
            {
                NativeMethods.COPYDATASTRUCT cds = (NativeMethods.COPYDATASTRUCT)Marshal.PtrToStructure(
                    lParam,
                    typeof(NativeMethods.COPYDATASTRUCT));
                if (cds.dwData != NativeMethods.OpenFolderCopyDataTag || cds.cbData <= 0 || cds.lpData == IntPtr.Zero)
                {
                    return false;
                }

                byte[] bytes = new byte[cds.cbData];
                Marshal.Copy(cds.lpData, bytes, 0, cds.cbData);
                string payload = Encoding.UTF8.GetString(bytes).TrimEnd('\0');
                if (string.IsNullOrEmpty(payload))
                {
                    return false;
                }

                string[] parts = payload.Split('|');
                string folderId = parts.Length > 0 ? parts[0].Trim() : string.Empty;
                if (string.IsNullOrEmpty(folderId))
                {
                    return false;
                }

                int cx = 0;
                int cy = 0;
                bool hasCursor = parts.Length >= 3 &&
                    int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out cx) &&
                    int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out cy);

                EventHandler<OpenFolderRequestEventArgs> handler = OpenFolderRequested;
                if (handler != null)
                {
                    handler(this, new OpenFolderRequestEventArgs(folderId, cx, cy, hasCursor));
                }
                return true;
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Failed to decode WM_COPYDATA payload: " + ex.Message);
                return false;
            }
        }

        public bool RegisterGlobalHotkey(bool enabled, uint modifiers, uint virtualKey)
        {
            if (_disposed || Handle == IntPtr.Zero)
            {
                return false;
            }

            if (_hotkeyRegistered)
            {
                NativeMethods.UnregisterHotKey(Handle, GlobalPopupHotkeyId);
                _hotkeyRegistered = false;
            }

            if (!enabled || virtualKey == 0)
            {
                return true;
            }

            uint effectiveMods = (modifiers & 0x000Fu) | NativeMethods.MOD_NOREPEAT;
            bool ok = NativeMethods.RegisterHotKey(Handle, GlobalPopupHotkeyId, effectiveMods, virtualKey);
            _hotkeyRegistered = ok;
            if (ok)
            {
                AppLogger.Info(string.Format(
                    "Registered global hotkey (mods=0x{0:X}, vk=0x{1:X}).",
                    modifiers & 0x000Fu,
                    virtualKey));
            }
            else
            {
                AppLogger.Warn(string.Format(
                    "Failed to register global hotkey (mods=0x{0:X}, vk=0x{1:X}, err={2}).",
                    modifiers & 0x000Fu,
                    virtualKey,
                    Marshal.GetLastWin32Error()));
            }
            return ok;
        }

        private void RaiseEvent(EventHandler handler)
        {
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            if (Handle != IntPtr.Zero)
            {
                if (_hotkeyRegistered)
                {
                    NativeMethods.UnregisterHotKey(Handle, GlobalPopupHotkeyId);
                    _hotkeyRegistered = false;
                }
                DestroyHandle();
            }
        }
    }
}
