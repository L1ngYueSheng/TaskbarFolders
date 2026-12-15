using System.Windows.Media;

namespace TaskbarFolders.Shell.Theme
{
    /// <summary>
    /// Immutable set of frozen WPF brushes defining Light or Dark appearance across bar and popup surfaces.
    /// </summary>
    public sealed class ThemePalette
    {
        public bool IsLight { get; private set; }
        public bool IsAcrylic { get; private set; }

        public SolidColorBrush BarBackground { get; private set; }
        public SolidColorBrush BarBorder { get; private set; }

        public SolidColorBrush PanelBackground { get; private set; }
        public SolidColorBrush PanelBorder { get; private set; }

        public SolidColorBrush TextPrimary { get; private set; }
        public SolidColorBrush TextSecondary { get; private set; }

        public SolidColorBrush HoverBackground { get; private set; }
        public SolidColorBrush HoverBorder { get; private set; }

        public SolidColorBrush SelectedBackground { get; private set; }
        public SolidColorBrush SelectedBorder { get; private set; }

        public SolidColorBrush PressedBackground { get; private set; }
        public SolidColorBrush PressedBorder { get; private set; }

        public SolidColorBrush AccentIndicator { get; private set; }

        public SolidColorBrush FooterSeparator { get; private set; }
        public SolidColorBrush FooterButtonBackground { get; private set; }
        public SolidColorBrush FooterButtonHoverBackground { get; private set; }
        public SolidColorBrush FooterButtonBorder { get; private set; }

        public double ShadowOpacity { get; private set; }

        private ThemePalette()
        {
        }

        public static ThemePalette CreateLight(bool useAcrylicSurface)
        {
            ThemePalette p = new ThemePalette();
            p.IsLight = true;
            p.IsAcrylic = useAcrylicSurface;

            p.BarBackground = Freeze(useAcrylicSurface ? Color.FromArgb(180, 245, 247, 251) : Color.FromArgb(244, 245, 247, 250));
            p.BarBorder = Freeze(Color.FromArgb(210, 198, 205, 216));

            p.PanelBackground = Freeze(useAcrylicSurface ? Color.FromArgb(196, 248, 250, 253) : Color.FromArgb(246, 248, 250, 252));
            p.PanelBorder = Freeze(Color.FromArgb(215, 200, 207, 218));

            p.TextPrimary = Freeze(Color.FromRgb(26, 30, 36));
            p.TextSecondary = Freeze(Color.FromRgb(92, 100, 114));

            p.HoverBackground = Freeze(Color.FromArgb(26, 0, 0, 0));
            p.HoverBorder = Freeze(Color.FromArgb(46, 0, 0, 0));

            p.SelectedBackground = Freeze(Color.FromArgb(34, 0, 102, 204));
            p.SelectedBorder = Freeze(Color.FromArgb(200, 0, 102, 204));

            p.PressedBackground = Freeze(Color.FromArgb(58, 0, 102, 204));
            p.PressedBorder = Freeze(Color.FromArgb(230, 0, 90, 184));

            p.AccentIndicator = Freeze(Color.FromRgb(0, 102, 204));

            p.FooterSeparator = Freeze(Color.FromArgb(150, 204, 210, 220));
            p.FooterButtonBackground = Freeze(Color.FromArgb(22, 0, 0, 0));
            p.FooterButtonHoverBackground = Freeze(Color.FromArgb(42, 0, 0, 0));
            p.FooterButtonBorder = Freeze(Color.FromArgb(65, 0, 0, 0));

            p.ShadowOpacity = 0.22;
            return p;
        }

        public static ThemePalette CreateDark(bool useAcrylicSurface)
        {
            ThemePalette p = new ThemePalette();
            p.IsLight = false;
            p.IsAcrylic = useAcrylicSurface;

            p.BarBackground = Freeze(useAcrylicSurface ? Color.FromArgb(176, 32, 34, 40) : Color.FromArgb(238, 32, 34, 38));
            p.BarBorder = Freeze(Color.FromArgb(195, 72, 76, 86));

            p.PanelBackground = Freeze(useAcrylicSurface ? Color.FromArgb(192, 34, 36, 42) : Color.FromArgb(245, 34, 36, 42));
            p.PanelBorder = Freeze(Color.FromArgb(205, 74, 78, 90));

            p.TextPrimary = Freeze(Color.FromRgb(236, 240, 246));
            p.TextSecondary = Freeze(Color.FromRgb(176, 184, 198));

            p.HoverBackground = Freeze(Color.FromArgb(30, 255, 255, 255));
            p.HoverBorder = Freeze(Color.FromArgb(50, 255, 255, 255));

            p.SelectedBackground = Freeze(Color.FromArgb(54, 76, 165, 255));
            p.SelectedBorder = Freeze(Color.FromArgb(205, 76, 165, 255));

            p.PressedBackground = Freeze(Color.FromArgb(84, 76, 165, 255));
            p.PressedBorder = Freeze(Color.FromArgb(235, 110, 184, 255));

            p.AccentIndicator = Freeze(Color.FromRgb(76, 165, 255));

            p.FooterSeparator = Freeze(Color.FromArgb(150, 70, 74, 84));
            p.FooterButtonBackground = Freeze(Color.FromArgb(28, 255, 255, 255));
            p.FooterButtonHoverBackground = Freeze(Color.FromArgb(48, 255, 255, 255));
            p.FooterButtonBorder = Freeze(Color.FromArgb(65, 255, 255, 255));

            p.ShadowOpacity = 0.34;
            return p;
        }

        private static SolidColorBrush Freeze(Color color)
        {
            SolidColorBrush brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
    }
}
