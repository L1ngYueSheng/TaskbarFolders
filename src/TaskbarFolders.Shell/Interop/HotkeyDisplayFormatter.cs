using System;
using System.Collections.Generic;
using System.Windows.Input;

namespace TaskbarFolders.Shell.Interop
{
    /// <summary>
    /// Formats Win32 RegisterHotKey modifier masks and virtual-key codes into readable labels
    /// such as "Alt + Q" or "Ctrl + Shift + F".
    /// </summary>
    public static class HotkeyDisplayFormatter
    {
        public static string Format(uint modifiers, uint virtualKey)
        {
            if (virtualKey == 0)
            {
                return "未设置";
            }

            List<string> parts = new List<string>();
            if ((modifiers & NativeMethods.MOD_CONTROL) != 0)
            {
                parts.Add("Ctrl");
            }
            if ((modifiers & NativeMethods.MOD_ALT) != 0)
            {
                parts.Add("Alt");
            }
            if ((modifiers & NativeMethods.MOD_SHIFT) != 0)
            {
                parts.Add("Shift");
            }
            if ((modifiers & NativeMethods.MOD_WIN) != 0)
            {
                parts.Add("Win");
            }

            parts.Add(FormatVirtualKey(virtualKey));
            return string.Join(" + ", parts.ToArray());
        }

        public static string FormatVirtualKey(uint virtualKey)
        {
            if (virtualKey >= 0x30 && virtualKey <= 0x39)
            {
                return ((char)virtualKey).ToString();
            }
            if (virtualKey >= 0x41 && virtualKey <= 0x5A)
            {
                return ((char)virtualKey).ToString();
            }
            if (virtualKey >= 0x70 && virtualKey <= 0x87)
            {
                return "F" + (virtualKey - 0x6F);
            }

            switch (virtualKey)
            {
                case 0xC0: return "`";
                case 0x20: return "Space";
                case 0x09: return "Tab";
                case 0x2D: return "Insert";
                case 0x2E: return "Delete";
                case 0x24: return "Home";
                case 0x23: return "End";
                case 0x21: return "PageUp";
                case 0x22: return "PageDown";
                default:
                    Key k = KeyInterop.KeyFromVirtualKey((int)virtualKey);
                    return k != Key.None ? k.ToString() : ("VK_0x" + virtualKey.ToString("X2"));
            }
        }
    }
}
