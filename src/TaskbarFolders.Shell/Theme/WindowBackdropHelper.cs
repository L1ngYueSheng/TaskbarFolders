using System;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;
using TaskbarFolders.Shell.Interop;

namespace TaskbarFolders.Shell.Theme
{
    /// <summary>
    /// Applies optional Win11 hardware-rounded DWM Acrylic backdrop and cleanly falls back
    /// to anti-aliased WPF rounded corners with soft unclipped drop shadow on Windows 10.
    /// </summary>
    public static class WindowBackdropHelper
    {
        /// <summary>
        /// Checks OS build (>= Win11 22000 for DWMWA_WINDOW_CORNER_PREFERENCE rounded acrylic),
        /// transparency policy, High Contrast, and Remote Session.
        /// Note: Win10 DWM acrylic blurs the outer rectangular layered-window bounding box
        /// around WPF rounded borders, producing a rectangular "fake round frame".
        /// </summary>
        public static bool IsSystemAcrylicSupported()
        {
            try
            {
                Version osVer = Environment.OSVersion.Version;
                if (osVer.Major < 10 || (osVer.Major == 10 && osVer.Build < 22000))
                {
                    return false;
                }
                if (SystemParameters.HighContrast || SystemParameters.IsRemoteSession)
                {
                    return false;
                }

                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("EnableTransparency");
                        if (val is int && ((int)val) == 0)
                        {
                            return false;
                        }
                    }
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Attempts to apply Win11 DWM rounded Acrylic blur; resets to ACCENT_DISABLED and returns false on fallback.
        /// </summary>
        public static bool TryApplyBackdrop(
            IntPtr hwnd,
            bool enableAcrylic,
            bool isLightTheme,
            int widthPx,
            int heightPx,
            int cornerRadiusPx,
            bool forceUnavailableForTest)
        {
            if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
            {
                return false;
            }

            bool canUseAcrylic = enableAcrylic && !forceUnavailableForTest && IsSystemAcrylicSupported();
            if (!canUseAcrylic)
            {
                ResetBackdrop(hwnd);
                return false;
            }

            try
            {
                int cornerPref = NativeMethods.DWMWCP_ROUND;
                NativeMethods.DwmSetWindowAttribute(
                    hwnd,
                    NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE,
                    ref cornerPref,
                    sizeof(int));

                // GradientColor format is 0xAABBGGRR.
                uint tintAbgr = isLightTheme ? 0xB8FBF9F6u : 0xBD2A2422u;

                NativeMethods.ACCENT_POLICY accent = new NativeMethods.ACCENT_POLICY();
                accent.AccentState = NativeMethods.ACCENT_ENABLE_ACRYLICBLURBEHIND;
                accent.AccentFlags = 2;
                accent.GradientColor = tintAbgr;
                accent.AnimationId = 0;

                int size = Marshal.SizeOf(typeof(NativeMethods.ACCENT_POLICY));
                IntPtr accentPtr = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(accent, accentPtr, false);
                    NativeMethods.WINDOWCOMPOSITIONATTRIBDATA data = new NativeMethods.WINDOWCOMPOSITIONATTRIBDATA();
                    data.Attribute = NativeMethods.WCA_ACCENT_POLICY;
                    data.Data = accentPtr;
                    data.SizeOfData = size;

                    int res = NativeMethods.SetWindowCompositionAttribute(hwnd, ref data);
                    if (res == 0)
                    {
                        ResetBackdrop(hwnd);
                        return false;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(accentPtr);
                }

                return true;
            }
            catch
            {
                ResetBackdrop(hwnd);
                return false;
            }
        }

        public static void ResetBackdrop(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
            {
                return;
            }

            try
            {
                NativeMethods.ACCENT_POLICY accent = new NativeMethods.ACCENT_POLICY();
                accent.AccentState = NativeMethods.ACCENT_DISABLED;
                int size = Marshal.SizeOf(typeof(NativeMethods.ACCENT_POLICY));
                IntPtr accentPtr = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(accent, accentPtr, false);
                    NativeMethods.WINDOWCOMPOSITIONATTRIBDATA data = new NativeMethods.WINDOWCOMPOSITIONATTRIBDATA();
                    data.Attribute = NativeMethods.WCA_ACCENT_POLICY;
                    data.Data = accentPtr;
                    data.SizeOfData = size;
                    NativeMethods.SetWindowCompositionAttribute(hwnd, ref data);
                }
                finally
                {
                    Marshal.FreeHGlobal(accentPtr);
                }
                NativeMethods.SetWindowRgn(hwnd, IntPtr.Zero, true);
            }
            catch
            {
                // Ignore backdrop reset errors on unsupported builds.
            }
        }
    }
}
