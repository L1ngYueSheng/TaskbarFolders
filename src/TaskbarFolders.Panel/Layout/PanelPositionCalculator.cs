using System;
using System.Windows;
using TaskbarFolders.Shell.Interop;
using TaskbarFolders.Shell.Models;

namespace TaskbarFolders.Panel.Layout
{
    /// <summary>
    /// Computes adaptive column count and screen-clamped DIP coordinates for the popup panel.
    /// </summary>
    public static class PanelPositionCalculator
    {
        public const double TileWidthDip = 92.0;
        public const double TileHeightDip = 92.0;
        public const double TileMarginDip = 4.0;
        public const double PanelPaddingDip = 12.0;
        public const double MaxPanelHeightDip = 420.0;

        /// <summary>
        /// Computes adaptive column count (4..6) based on item count and available work area width.
        /// </summary>
        public static int CalculateAdaptiveColumns(int itemCount, double workAreaWidthDip)
        {
            int cols;
            if (itemCount <= 4)
            {
                cols = 4;
            }
            else if (itemCount <= 10)
            {
                cols = 5;
            }
            else
            {
                cols = 6;
            }

            if (workAreaWidthDip > 0)
            {
                double tileOuterW = TileWidthDip + (TileMarginDip * 2.0);
                int maxFit = (int)Math.Floor((workAreaWidthDip - (PanelPaddingDip * 2.0) - 16.0) / tileOuterW);
                if (maxFit >= 1 && cols > maxFit)
                {
                    cols = maxFit;
                }
            }

            return cols;
        }

        /// <summary>
        /// Computes clamped DIP Left/Top coordinates so the popup panel anchors directly to the clicked button
        /// on the button's monitor and never overflows that monitor's work area.
        /// </summary>
        public static Point CalculatePositionDip(
            FolderAnchorInfo anchor,
            double panelWidthDip,
            double panelHeightDip,
            TaskbarGeometry geo)
        {
            double scaleX = ResolveDpiScaleX(anchor, geo);
            double scaleY = ResolveDpiScaleY(anchor, geo);
            Point posPx = CalculatePositionPx(anchor, panelWidthDip, panelHeightDip, geo);
            return new Point(posPx.X / scaleX, posPx.Y / scaleY);
        }

        /// <summary>
        /// Computes clamped physical-pixel Left/Top coordinates so the popup panel stays on the clicked button's
        /// own monitor in mixed-DPI multi-monitor setups and adapts to all 4 taskbar edges.
        /// </summary>
        public static Point CalculatePositionPx(
            FolderAnchorInfo anchor,
            double panelWidthDip,
            double panelHeightDip,
            TaskbarGeometry geo)
        {
            double scaleX = ResolveDpiScaleX(anchor, geo);
            double scaleY = ResolveDpiScaleY(anchor, geo);

            Rect btnPx = Rect.Empty;
            if (anchor != null && anchor.ButtonScreenBoundsPx.Width > 0 && anchor.ButtonScreenBoundsPx.Height > 0)
            {
                btnPx = anchor.ButtonScreenBoundsPx;
            }
            else if (anchor != null && anchor.ButtonBoundsDip.Width > 0 && anchor.ButtonBoundsDip.Height > 0)
            {
                btnPx = new Rect(
                    anchor.ButtonBoundsDip.Left * scaleX,
                    anchor.ButtonBoundsDip.Top * scaleY,
                    anchor.ButtonBoundsDip.Width * scaleX,
                    anchor.ButtonBoundsDip.Height * scaleY);
            }

            Rect workPx = ResolveTargetWorkAreaPx(anchor, btnPx, geo, scaleX, scaleY);

            if (btnPx.IsEmpty || btnPx.Width <= 0 || btnPx.Height <= 0)
            {
                double defW = 36.0 * scaleX;
                double defH = 36.0 * scaleY;
                btnPx = new Rect(workPx.Right - (60.0 * scaleX), workPx.Bottom - (40.0 * scaleY), defW, defH);
            }

            Rect tbCandidatePx = (anchor != null && anchor.TaskbarBoundsPx.Width > 0 && anchor.TaskbarBoundsPx.Height > 0)
                ? anchor.TaskbarBoundsPx
                : ((geo != null && geo.TaskbarRectPx.Width > 0 && geo.TaskbarRectPx.Height > 0)
                    ? geo.TaskbarRectPx
                    : Rect.Empty);

            Rect hostBoundsPx = (anchor != null && anchor.MonitorBoundsPx.Width > 0 && anchor.MonitorBoundsPx.Height > 0)
                ? anchor.MonitorBoundsPx
                : new Rect(workPx.Left - 120.0, workPx.Top - 120.0, workPx.Width + 240.0, workPx.Height + 240.0);

            bool sameMonitorTaskbar = false;
            if (!tbCandidatePx.IsEmpty && tbCandidatePx.Width > 0 && tbCandidatePx.Height > 0)
            {
                Point tbCenter = new Point(
                    tbCandidatePx.Left + (tbCandidatePx.Width / 2.0),
                    tbCandidatePx.Top + (tbCandidatePx.Height / 2.0));
                sameMonitorTaskbar = hostBoundsPx.Contains(tbCenter);
            }

            double panelWPx = Math.Max(1.0, panelWidthDip) * scaleX;
            double panelHPx = Math.Max(1.0, panelHeightDip) * scaleY;

            TaskbarEdge edge = anchor != null
                ? anchor.TaskbarEdge
                : (geo != null ? geo.Edge : TaskbarEdge.Bottom);

            double btnCenterXPx = btnPx.Left + (btnPx.Width / 2.0);
            double btnCenterYPx = btnPx.Top + (btnPx.Height / 2.0);

            double gapX = 6.0 * scaleX;
            double gapY = 6.0 * scaleY;
            double tbGapX = 4.0 * scaleX;
            double tbGapY = 4.0 * scaleY;

            double leftPx;
            double topPx;

            switch (edge)
            {
                case TaskbarEdge.Top:
                    leftPx = btnCenterXPx - (panelWPx / 2.0);
                    topPx = btnPx.Bottom + gapY;
                    if (sameMonitorTaskbar)
                    {
                        topPx = Math.Max(topPx, tbCandidatePx.Bottom + tbGapY);
                    }
                    break;

                case TaskbarEdge.Left:
                    leftPx = btnPx.Right + gapX;
                    if (sameMonitorTaskbar)
                    {
                        leftPx = Math.Max(leftPx, tbCandidatePx.Right + tbGapX);
                    }
                    topPx = btnCenterYPx - (panelHPx / 2.0);
                    break;

                case TaskbarEdge.Right:
                    leftPx = btnPx.Left - panelWPx - gapX;
                    if (sameMonitorTaskbar)
                    {
                        leftPx = Math.Min(leftPx, tbCandidatePx.Left - panelWPx - tbGapX);
                    }
                    topPx = btnCenterYPx - (panelHPx / 2.0);
                    break;

                case TaskbarEdge.Bottom:
                default:
                    leftPx = btnCenterXPx - (panelWPx / 2.0);
                    topPx = btnPx.Top - panelHPx - gapY;
                    if (sameMonitorTaskbar)
                    {
                        topPx = Math.Min(topPx, tbCandidatePx.Top - panelHPx - tbGapY);
                    }
                    break;
            }

            double edgeMarginX = 6.0 * scaleX;
            double edgeMarginY = 6.0 * scaleY;

            double minLeft = workPx.Left + edgeMarginX;
            double maxLeft = workPx.Right - panelWPx - edgeMarginX;
            if (maxLeft >= minLeft)
            {
                leftPx = Math.Max(minLeft, Math.Min(maxLeft, leftPx));
            }
            else
            {
                leftPx = workPx.Left + edgeMarginX;
            }

            double minTop = workPx.Top + edgeMarginY;
            double maxTop = workPx.Bottom - panelHPx - edgeMarginY;
            if (maxTop >= minTop)
            {
                topPx = Math.Max(minTop, Math.Min(maxTop, topPx));
            }
            else
            {
                topPx = workPx.Top + edgeMarginY;
            }

            return new Point(leftPx, topPx);
        }

        /// <summary>
        /// Computes clamped physical-pixel Left/Top coordinates near the mouse cursor:
        /// prefers extending right and downward from the cursor, automatically flipping
        /// left and/or upward whenever screen work-area space on the cursor's monitor is insufficient.
        /// </summary>
        public static Point CalculateCursorPositionPx(
            Point cursorPx,
            double panelWidthDip,
            double panelHeightDip,
            MonitorDisplayInfo monitorInfo)
        {
            MonitorDisplayInfo mon = monitorInfo ?? TaskbarGeometryHelper.QueryMonitorInfoForPointPx(cursorPx);
            double scaleX = (mon != null && mon.DpiScaleX > 0.1) ? mon.DpiScaleX : 1.0;
            double scaleY = (mon != null && mon.DpiScaleY > 0.1) ? mon.DpiScaleY : 1.0;

            Rect workPx = (mon != null && mon.WorkAreaRectPx.Width > 0 && mon.WorkAreaRectPx.Height > 0)
                ? mon.WorkAreaRectPx
                : new Rect(
                    SystemParameters.WorkArea.Left * scaleX,
                    SystemParameters.WorkArea.Top * scaleY,
                    SystemParameters.WorkArea.Width * scaleX,
                    SystemParameters.WorkArea.Height * scaleY);

            double panelWPx = Math.Max(1.0, panelWidthDip) * scaleX;
            double panelHPx = Math.Max(1.0, panelHeightDip) * scaleY;

            double gapX = Math.Round(12.0 * scaleX);
            double gapY = Math.Round(10.0 * scaleY);
            double edgeMarginX = Math.Round(6.0 * scaleX);
            double edgeMarginY = Math.Round(6.0 * scaleY);

            // Horizontal: prefer right of cursor; if overflowing right edge, flip to left of cursor.
            double minLeft = workPx.Left + edgeMarginX;
            double maxLeft = workPx.Right - panelWPx - edgeMarginX;

            double rightCandidate = cursorPx.X + gapX;
            double leftCandidate = cursorPx.X - panelWPx - gapX;
            double leftPx;

            if (rightCandidate + panelWPx <= workPx.Right - edgeMarginX)
            {
                leftPx = Math.Max(minLeft, rightCandidate);
            }
            else if (leftCandidate >= minLeft)
            {
                leftPx = Math.Min(maxLeft, leftCandidate);
            }
            else
            {
                // Pick side with larger room, then clamp inside work area.
                double spaceRight = workPx.Right - cursorPx.X;
                double spaceLeft = cursorPx.X - workPx.Left;
                leftPx = spaceRight >= spaceLeft ? rightCandidate : leftCandidate;
                if (maxLeft >= minLeft)
                {
                    leftPx = Math.Max(minLeft, Math.Min(maxLeft, leftPx));
                }
                else
                {
                    leftPx = minLeft;
                }
            }

            // Vertical: prefer downward from near cursor; if overflowing bottom, flip upward above cursor.
            double minTop = workPx.Top + edgeMarginY;
            double maxTop = workPx.Bottom - panelHPx - edgeMarginY;

            double downCandidate = Math.Max(minTop, cursorPx.Y - Math.Round(16.0 * scaleY));
            double upCandidate = cursorPx.Y - panelHPx - gapY;
            double topPx;

            if (downCandidate + panelHPx <= workPx.Bottom - edgeMarginY)
            {
                topPx = downCandidate;
            }
            else if (upCandidate >= minTop)
            {
                topPx = Math.Min(maxTop, upCandidate);
            }
            else
            {
                double spaceBelow = workPx.Bottom - cursorPx.Y;
                double spaceAbove = cursorPx.Y - workPx.Top;
                topPx = spaceBelow >= spaceAbove ? downCandidate : upCandidate;
                if (maxTop >= minTop)
                {
                    topPx = Math.Max(minTop, Math.Min(maxTop, topPx));
                }
                else
                {
                    topPx = minTop;
                }
            }

            return new Point(leftPx, topPx);
        }

        private static double ResolveDpiScaleX(FolderAnchorInfo anchor, TaskbarGeometry geo)
        {
            if (anchor != null && anchor.DpiScaleX > 0.1)
            {
                return anchor.DpiScaleX;
            }
            if (geo != null && geo.MonitorDpiScaleX > 0.1)
            {
                return geo.MonitorDpiScaleX;
            }
            return 1.0;
        }

        private static double ResolveDpiScaleY(FolderAnchorInfo anchor, TaskbarGeometry geo)
        {
            if (anchor != null && anchor.DpiScaleY > 0.1)
            {
                return anchor.DpiScaleY;
            }
            if (geo != null && geo.MonitorDpiScaleY > 0.1)
            {
                return geo.MonitorDpiScaleY;
            }
            return 1.0;
        }

        private static Rect ResolveTargetWorkAreaPx(
            FolderAnchorInfo anchor,
            Rect btnPx,
            TaskbarGeometry geo,
            double scaleX,
            double scaleY)
        {
            if (anchor != null && anchor.MonitorWorkAreaPx.Width > 0 && anchor.MonitorWorkAreaPx.Height > 0)
            {
                return anchor.MonitorWorkAreaPx;
            }

            if (!btnPx.IsEmpty && btnPx.Width > 0 && btnPx.Height > 0)
            {
                Point center = new Point(btnPx.Left + (btnPx.Width / 2.0), btnPx.Top + (btnPx.Height / 2.0));
                if (geo == null || geo.MonitorRectPx.Width <= 0 || !geo.MonitorRectPx.Contains(center))
                {
                    MonitorDisplayInfo monInfo = TaskbarGeometryHelper.QueryMonitorInfoForPointPx(center);
                    if (monInfo != null && monInfo.WorkAreaRectPx.Width > 0 && monInfo.WorkAreaRectPx.Height > 0)
                    {
                        return monInfo.WorkAreaRectPx;
                    }
                }
            }

            if (geo != null && geo.WorkAreaRectPx.Width > 0 && geo.WorkAreaRectPx.Height > 0)
            {
                return geo.WorkAreaRectPx;
            }

            return new Rect(
                SystemParameters.WorkArea.Left * scaleX,
                SystemParameters.WorkArea.Top * scaleY,
                SystemParameters.WorkArea.Width * scaleX,
                SystemParameters.WorkArea.Height * scaleY);
        }
    }
}
