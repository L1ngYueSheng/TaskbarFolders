using System;

namespace TaskbarFolders.Data.Models
{
    /// <summary>
    /// User appearance and behavior settings persisted inside folders.json.
    /// </summary>
    public sealed class AppSettings
    {
        public const double MinPanelMaxHeight = 220.0;
        public const double MaxPanelMaxHeight = 900.0;
        public const double DefaultPanelMaxHeight = 420.0;
        public const uint DefaultHotkeyModifiers = 0x0001; // MOD_ALT
        public const uint DefaultHotkeyVirtualKey = 0x51; // VK_Q (Alt + Q)

        public ThemeMode ThemeMode { get; set; }
        public ButtonBarMode ButtonBarMode { get; set; }
        public bool EnableAcrylic { get; set; }
        public bool EnableAnimation { get; set; }
        public double PanelMaxHeight { get; set; }
        public bool EnableGlobalHotkey { get; set; }
        public uint HotkeyModifiers { get; set; }
        public uint HotkeyVirtualKey { get; set; }

        public AppSettings()
        {
            ThemeMode = ThemeMode.Auto;
            ButtonBarMode = ButtonBarMode.Hidden;
            EnableAcrylic = true;
            EnableAnimation = true;
            PanelMaxHeight = DefaultPanelMaxHeight;
            EnableGlobalHotkey = true;
            HotkeyModifiers = DefaultHotkeyModifiers;
            HotkeyVirtualKey = DefaultHotkeyVirtualKey;
        }

        public void Normalize()
        {
            if (ThemeMode != ThemeMode.Auto && ThemeMode != ThemeMode.Light && ThemeMode != ThemeMode.Dark)
            {
                ThemeMode = ThemeMode.Auto;
            }
            if (ButtonBarMode != ButtonBarMode.Hidden &&
                ButtonBarMode != ButtonBarMode.FloatingAboveTaskbar)
            {
                ButtonBarMode = ButtonBarMode.Hidden;
            }
            if (double.IsNaN(PanelMaxHeight) || double.IsInfinity(PanelMaxHeight) || PanelMaxHeight <= 0)
            {
                PanelMaxHeight = DefaultPanelMaxHeight;
            }
            else if (PanelMaxHeight < MinPanelMaxHeight)
            {
                PanelMaxHeight = MinPanelMaxHeight;
            }
            else if (PanelMaxHeight > MaxPanelMaxHeight)
            {
                PanelMaxHeight = MaxPanelMaxHeight;
            }

            HotkeyModifiers = HotkeyModifiers & 0x000Fu;
            if (HotkeyVirtualKey == 0 || HotkeyVirtualKey > 0xFFu)
            {
                HotkeyVirtualKey = DefaultHotkeyVirtualKey;
                HotkeyModifiers = DefaultHotkeyModifiers;
            }
        }

        public AppSettings Clone()
        {
            AppSettings copy = new AppSettings();
            copy.ThemeMode = ThemeMode;
            copy.ButtonBarMode = ButtonBarMode;
            copy.EnableAcrylic = EnableAcrylic;
            copy.EnableAnimation = EnableAnimation;
            copy.PanelMaxHeight = PanelMaxHeight;
            copy.EnableGlobalHotkey = EnableGlobalHotkey;
            copy.HotkeyModifiers = HotkeyModifiers;
            copy.HotkeyVirtualKey = HotkeyVirtualKey;
            copy.Normalize();
            return copy;
        }

        public bool Equals(AppSettings other)
        {
            if (other == null)
            {
                return false;
            }
            return ThemeMode == other.ThemeMode
                && ButtonBarMode == other.ButtonBarMode
                && EnableAcrylic == other.EnableAcrylic
                && EnableAnimation == other.EnableAnimation
                && Math.Abs(PanelMaxHeight - other.PanelMaxHeight) < 0.1
                && EnableGlobalHotkey == other.EnableGlobalHotkey
                && HotkeyModifiers == other.HotkeyModifiers
                && HotkeyVirtualKey == other.HotkeyVirtualKey;
        }
    }
}
