using System;
using Microsoft.Win32;
using TaskbarFolders.Data.Models;
using TaskbarFolders.Shell.Interop;

namespace TaskbarFolders.Shell.Theme
{
    /// <summary>
    /// Resolves Light/Dark appearance palettes from ThemeMode + Windows theme settings
    /// and notifies UI surfaces on live theme or setting changes.
    /// </summary>
    public sealed class ThemeManager : IDisposable
    {
        private readonly Func<bool> _systemIsLightReader;
        private AppSettings _settings = new AppSettings();
        private bool _isEffectiveLightTheme;
        private ThemePalette _currentPalette;
        private bool _disposed;

        public event EventHandler<ThemePalette> ThemeChanged;

        public ThemeManager()
            : this(null)
        {
        }

        public ThemeManager(Func<bool> systemIsLightReader)
        {
            _systemIsLightReader = systemIsLightReader ?? TaskbarGeometryHelper.IsSystemAppsLightTheme;
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            RecomputePalette(false);
        }

        public ThemeMode Mode
        {
            get { return _settings.ThemeMode; }
        }

        public bool EnableAcrylic
        {
            get { return _settings.EnableAcrylic; }
        }

        public bool EnableAnimation
        {
            get { return _settings.EnableAnimation; }
        }

        public double PanelMaxHeight
        {
            get { return _settings.PanelMaxHeight; }
        }

        public bool IsEffectiveLightTheme
        {
            get { return _isEffectiveLightTheme; }
        }

        public ThemePalette CurrentPalette
        {
            get { return _currentPalette; }
        }

        public void ApplySettings(AppSettings settings)
        {
            if (_disposed)
            {
                return;
            }
            _settings = settings != null ? settings.Clone() : new AppSettings();
            RecomputePalette(true);
        }

        public void NotifySystemThemeChanged()
        {
            if (_disposed)
            {
                return;
            }
            if (_settings.ThemeMode == ThemeMode.Auto)
            {
                RecomputePalette(true);
            }
        }

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (_disposed)
            {
                return;
            }
            if (_settings.ThemeMode == ThemeMode.Auto &&
                (e.Category == UserPreferenceCategory.General ||
                 e.Category == UserPreferenceCategory.Color ||
                 e.Category == UserPreferenceCategory.VisualStyle))
            {
                RecomputePalette(true);
            }
        }

        private void RecomputePalette(bool raiseEvent)
        {
            bool effectiveLight;
            switch (_settings.ThemeMode)
            {
                case ThemeMode.Light:
                    effectiveLight = true;
                    break;
                case ThemeMode.Dark:
                    effectiveLight = false;
                    break;
                case ThemeMode.Auto:
                default:
                    effectiveLight = _systemIsLightReader();
                    break;
            }

            bool useAcrylicSurface = _settings.EnableAcrylic && WindowBackdropHelper.IsSystemAcrylicSupported();
            _isEffectiveLightTheme = effectiveLight;
            _currentPalette = effectiveLight
                ? ThemePalette.CreateLight(useAcrylicSurface)
                : ThemePalette.CreateDark(useAcrylicSurface);

            if (raiseEvent)
            {
                EventHandler<ThemePalette> handler = ThemeChanged;
                if (handler != null)
                {
                    handler(this, _currentPalette);
                }
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            try
            {
                SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            }
            catch
            {
                // Ignore if already detached.
            }
        }
    }
}
