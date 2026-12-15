using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using TaskbarFolders.Data.Models;
using TaskbarFolders.Data.Services;
using TaskbarFolders.Launcher;
using TaskbarFolders.Launcher.Models;
using TaskbarFolders.Panel;
using TaskbarFolders.Panel.Layout;
using TaskbarFolders.Panel.UI;
using TaskbarFolders.Shell.Host;
using TaskbarFolders.Shell.Interop;
using TaskbarFolders.Shell.Models;
using TaskbarFolders.Shell.Rendering;
using TaskbarFolders.Shell.UI;

namespace TaskbarFolders.Display.Tests
{
    internal sealed class StubLauncher : IShortcutLauncher
    {
        public ResolvedShortcut Resolve(string shortcutPath)
        {
            return ShortcutResolver.Resolve(shortcutPath);
        }

        public bool Launch(string shortcutPath, bool runAsAdministrator)
        {
            return true;
        }

        public LaunchResult LaunchDetailed(string shortcutPath, bool runAsAdministrator)
        {
            return LaunchResult.Ok();
        }

        public LaunchResult OpenShortcutLocation(string shortcutPath)
        {
            return LaunchResult.Ok();
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string testBase = Path.Combine(
                Path.GetTempPath(),
                "TaskbarFolders_TF09_Test_" + Guid.NewGuid().ToString("N"));
            string rootDir = Path.Combine(testBase, "Root");
            string configDir = Path.Combine(testBase, "Config");
            string configPath = Path.Combine(configDir, "folders.json");
            string repoRoot = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".."));
            string appIcoPath = Path.Combine(repoRoot, "assets", "app.ico");

            Application wpfApp = new Application();
            wpfApp.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            try
            {
                Directory.CreateDirectory(configDir);
                Directory.CreateDirectory(rootDir);

                string dirWork = Path.Combine(rootDir, "工作");
                Directory.CreateDirectory(dirWork);
                File.WriteAllText(Path.Combine(dirWork, "AppOne.url"), "[InternetShortcut]\r\nURL=https://example.com\r\n");
                File.WriteAllText(Path.Combine(dirWork, "AppTwo.url"), "[InternetShortcut]\r\nURL=https://example.org\r\n");

                using (FolderCatalogService catalog = new FolderCatalogService(configPath, rootDir))
                {
                    catalog.Initialize();
                    IList<FolderSnapshot> folders = catalog.GetFolders();
                    Assert(folders.Count == 1, "Expected 1 test folder.");
                    FolderSnapshot fWork = folders[0];

                    RunTest("1. Dual-monitor mixed-DPI positioning never jumps to primary monitor", delegate
                    {
                        TaskbarGeometry primaryGeo = new TaskbarGeometry();
                        primaryGeo.Edge = TaskbarEdge.Bottom;
                        primaryGeo.MonitorRectPx = new Rect(0, 0, 1920, 1080);
                        primaryGeo.WorkAreaRectPx = new Rect(0, 0, 1920, 1040);
                        primaryGeo.TaskbarRectPx = new Rect(0, 1040, 1920, 40);
                        primaryGeo.MonitorDpiScaleX = 1.0;
                        primaryGeo.MonitorDpiScaleY = 1.0;

                        // Case A: Secondary right monitor 2560x1440 @ 150% DPI
                        Rect secRightMonitor = new Rect(1920, 0, 2560, 1440);
                        Rect secRightWork = new Rect(1920, 0, 2560, 1380);
                        Rect secRightTaskbar = new Rect(1920, 1380, 2560, 60);
                        FolderAnchorInfo secRightAnchor = new FolderAnchorInfo
                        {
                            FolderId = fWork.Id,
                            FolderName = fWork.FolderName,
                            ButtonScreenBoundsPx = new Rect(4300, 1320, 54, 54),
                            TaskbarBoundsPx = secRightTaskbar,
                            MonitorBoundsPx = secRightMonitor,
                            MonitorWorkAreaPx = secRightWork,
                            TaskbarEdge = TaskbarEdge.Bottom,
                            DpiScaleX = 1.5,
                            DpiScaleY = 1.5
                        };

                        Point posRight = PanelPositionCalculator.CalculatePositionPx(secRightAnchor, 420.0, 220.0, primaryGeo);
                        double expectedWRight = 420.0 * 1.5;
                        double expectedHRight = 220.0 * 1.5;
                        Assert(posRight.X >= secRightWork.Left + 6.0 && posRight.X + expectedWRight <= secRightWork.Right - 6.0,
                            "Secondary right monitor panel horizontally out of bounds: X=" + posRight.X);
                        Assert(posRight.Y >= secRightWork.Top + 6.0 && posRight.Y + expectedHRight <= secRightWork.Bottom - 6.0,
                            "Secondary right monitor panel vertically out of bounds: Y=" + posRight.Y);
                        Assert(posRight.X >= 1920.0, "Panel jumped back to primary monitor! X=" + posRight.X);

                        // Case B: Secondary left monitor (-1920..0) @ 200% DPI
                        Rect secLeftMonitor = new Rect(-1920, 0, 1920, 1080);
                        Rect secLeftWork = new Rect(-1920, 0, 1920, 1000);
                        Rect secLeftTaskbar = new Rect(-1920, 1000, 1920, 80);
                        FolderAnchorInfo secLeftAnchor = new FolderAnchorInfo
                        {
                            FolderId = fWork.Id,
                            FolderName = fWork.FolderName,
                            ButtonScreenBoundsPx = new Rect(-1900, 920, 72, 72),
                            TaskbarBoundsPx = secLeftTaskbar,
                            MonitorBoundsPx = secLeftMonitor,
                            MonitorWorkAreaPx = secLeftWork,
                            TaskbarEdge = TaskbarEdge.Bottom,
                            DpiScaleX = 2.0,
                            DpiScaleY = 2.0
                        };

                        Point posLeft = PanelPositionCalculator.CalculatePositionPx(secLeftAnchor, 420.0, 220.0, primaryGeo);
                        double expectedWLeft = 420.0 * 2.0;
                        double expectedHLeft = 220.0 * 2.0;
                        Assert(posLeft.X >= secLeftWork.Left && posLeft.X + expectedWLeft <= secLeftWork.Right,
                            "Negative-X secondary monitor panel overflowed bounds: X=" + posLeft.X);
                        Assert(posLeft.Y >= secLeftWork.Top && posLeft.Y + expectedHLeft <= secLeftWork.Bottom,
                            "Negative-X secondary monitor panel Y out of bounds: Y=" + posLeft.Y);
                        Assert(posLeft.X + expectedWLeft <= 0.0, "Negative-X panel leaked onto primary monitor!");

                        // Case C: Secondary monitor @ 125% DPI with top taskbar and stale primary taskbarBounds
                        Rect secTopMonitor = new Rect(1920, 0, 1920, 1080);
                        Rect secTopWork = new Rect(1920, 50, 1920, 1030);
                        FolderAnchorInfo sec125Anchor = new FolderAnchorInfo
                        {
                            FolderId = fWork.Id,
                            FolderName = fWork.FolderName,
                            ButtonScreenBoundsPx = new Rect(2800, 56, 45, 45),
                            TaskbarBoundsPx = primaryGeo.TaskbarRectPx, // deliberately foreign primary taskbar rect
                            MonitorBoundsPx = secTopMonitor,
                            MonitorWorkAreaPx = secTopWork,
                            TaskbarEdge = TaskbarEdge.Top,
                            DpiScaleX = 1.25,
                            DpiScaleY = 1.25
                        };

                        Point pos125 = PanelPositionCalculator.CalculatePositionPx(sec125Anchor, 420.0, 200.0, primaryGeo);
                        Assert(pos125.X >= secTopWork.Left && pos125.X + (420.0 * 1.25) <= secTopWork.Right,
                            "125% secondary monitor panel X out of bounds.");
                        Assert(pos125.Y >= sec125Anchor.ButtonScreenBoundsPx.Bottom,
                            "125% Top-edge secondary monitor panel should open below button.");
                    });

                    RunTest("2. Four-edge taskbar adaptation (Bottom/Top/Left/Right) across DPIs", delegate
                    {
                        double[] dpiScales = new double[] { 1.0, 1.25, 1.5, 2.0 };
                        TaskbarEdge[] edges = new TaskbarEdge[]
                        {
                            TaskbarEdge.Bottom,
                            TaskbarEdge.Top,
                            TaskbarEdge.Left,
                            TaskbarEdge.Right
                        };

                        for (int s = 0; s < dpiScales.Length; s++)
                        {
                            double scale = dpiScales[s];
                            for (int eIdx = 0; eIdx < edges.Length; eIdx++)
                            {
                                TaskbarEdge edge = edges[eIdx];
                                TaskbarGeometry geo = BuildSimulatedGeometry(edge, scale);

                                double barWDip = (edge == TaskbarEdge.Left || edge == TaskbarEdge.Right) ? 48.0 : 120.0;
                                double barHDip = (edge == TaskbarEdge.Left || edge == TaskbarEdge.Right) ? 120.0 : 48.0;
                                Point barPosPx = TaskbarGeometryHelper.ComputeDockedWindowPositionPx(
                                    geo,
                                    barWDip,
                                    barHDip,
                                    scale,
                                    scale);

                                Assert(barPosPx.X >= geo.WorkAreaRectPx.Left &&
                                       barPosPx.X + (barWDip * scale) <= geo.WorkAreaRectPx.Right + 0.1,
                                    string.Format("Bar X out of work area for edge={0}, scale={1}", edge, scale));
                                Assert(barPosPx.Y >= geo.WorkAreaRectPx.Top &&
                                       barPosPx.Y + (barHDip * scale) <= geo.WorkAreaRectPx.Bottom + 0.1,
                                    string.Format("Bar Y out of work area for edge={0}, scale={1}", edge, scale));

                                Rect btnPx = new Rect(
                                    barPosPx.X + (4.0 * scale),
                                    barPosPx.Y + (4.0 * scale),
                                    36.0 * scale,
                                    36.0 * scale);
                                FolderAnchorInfo anchor = new FolderAnchorInfo
                                {
                                    FolderId = fWork.Id,
                                    FolderName = fWork.FolderName,
                                    ButtonScreenBoundsPx = btnPx,
                                    TaskbarBoundsPx = geo.TaskbarRectPx,
                                    MonitorBoundsPx = geo.MonitorRectPx,
                                    MonitorWorkAreaPx = geo.WorkAreaRectPx,
                                    TaskbarEdge = edge,
                                    DpiScaleX = scale,
                                    DpiScaleY = scale
                                };

                                double panelWDip = 400.0;
                                double panelHDip = 210.0;
                                Point panelPosPx = PanelPositionCalculator.CalculatePositionPx(anchor, panelWDip, panelHDip, geo);
                                double panelWPx = panelWDip * scale;
                                double panelHPx = panelHDip * scale;

                                Assert(panelPosPx.X >= geo.WorkAreaRectPx.Left &&
                                       panelPosPx.X + panelWPx <= geo.WorkAreaRectPx.Right + 0.1,
                                    string.Format("Panel X out of work area for edge={0}, scale={1}", edge, scale));
                                Assert(panelPosPx.Y >= geo.WorkAreaRectPx.Top &&
                                       panelPosPx.Y + panelHPx <= geo.WorkAreaRectPx.Bottom + 0.1,
                                    string.Format("Panel Y out of work area for edge={0}, scale={1}", edge, scale));

                                if (edge == TaskbarEdge.Bottom)
                                {
                                    Assert(panelPosPx.Y + panelHPx <= btnPx.Top + 0.1, "Bottom panel must open above button.");
                                }
                                else if (edge == TaskbarEdge.Top)
                                {
                                    Assert(panelPosPx.Y >= btnPx.Bottom - 0.1, "Top panel must open below button.");
                                }
                                else if (edge == TaskbarEdge.Left)
                                {
                                    Assert(panelPosPx.X >= btnPx.Right - 0.1, "Left panel must open right of button.");
                                }
                                else if (edge == TaskbarEdge.Right)
                                {
                                    Assert(panelPosPx.X + panelWPx <= btnPx.Left + 0.1, "Right panel must open left of button.");
                                }
                            }
                        }

                        // Live bar orientation check when taskbar is Left/Right vs Bottom/Top
                        FolderIconLoader loader = new FolderIconLoader();
                        TaskbarButtonBarWindow barWin = new TaskbarButtonBarWindow(loader);
                        try
                        {
                            barWin.UpdateFolders(folders, null);
                            PumpDispatcher(wpfApp.Dispatcher);

                            barWin.RepositionToTaskbar(BuildSimulatedGeometry(TaskbarEdge.Left, 1.0));
                            Assert(barWin.CurrentOrientationForTest == Orientation.Vertical,
                                "Left taskbar should orient button bar vertically.");

                            barWin.RepositionToTaskbar(BuildSimulatedGeometry(TaskbarEdge.Right, 1.25));
                            Assert(barWin.CurrentOrientationForTest == Orientation.Vertical,
                                "Right taskbar should orient button bar vertically.");

                            barWin.RepositionToTaskbar(BuildSimulatedGeometry(TaskbarEdge.Top, 1.5));
                            Assert(barWin.CurrentOrientationForTest == Orientation.Horizontal,
                                "Top taskbar should orient button bar horizontally.");
                        }
                        finally
                        {
                            barWin.Close();
                        }
                    });

                    RunTest("3. High-DPI crisp rendering options, WM_DPICHANGED handling, and high-res ICO decoding", delegate
                    {
                        FolderIconLoader loader = new FolderIconLoader();
                        if (File.Exists(appIcoPath))
                        {
                            BitmapSource hiResIcon = loader.LoadFolderIcon(appIcoPath) as BitmapSource;
                            Assert(hiResIcon != null && hiResIcon.PixelWidth >= 48,
                                "Expected multi-size app.ico to decode high-resolution >=48px frame, actual=" +
                                (hiResIcon != null ? hiResIcon.PixelWidth.ToString() : "null"));
                        }

                        TaskbarButtonBarWindow barWin = new TaskbarButtonBarWindow(loader);
                        FolderPopupWindow popupWin = new FolderPopupWindow(new TaskbarFolders.Panel.Rendering.ShellItemIconLoader(), new StubLauncher());
                        try
                        {
                            Assert(barWin.UseLayoutRounding && barWin.SnapsToDevicePixels,
                                "Bar window must enable UseLayoutRounding and SnapsToDevicePixels.");
                            Assert(popupWin.UseLayoutRounding && popupWin.SnapsToDevicePixels,
                                "Popup window must enable UseLayoutRounding and SnapsToDevicePixels.");
                            Assert(RenderOptions.GetBitmapScalingMode(barWin) == BitmapScalingMode.HighQuality,
                                "Bar window must use HighQuality bitmap scaling.");
                            Assert(RenderOptions.GetBitmapScalingMode(popupWin) == BitmapScalingMode.HighQuality,
                                "Popup window must use HighQuality bitmap scaling.");

                            barWin.UpdateFolders(folders, null);
                            TaskbarGeometry realGeo = TaskbarGeometryHelper.QueryTaskbarGeometry();
                            FolderAnchorInfo anchor = new FolderAnchorInfo
                            {
                                FolderId = fWork.Id,
                                FolderName = fWork.FolderName,
                                ButtonScreenBoundsPx = new Rect(500, 990, 36, 36),
                                TaskbarBoundsPx = realGeo.TaskbarRectPx,
                                MonitorBoundsPx = realGeo.MonitorRectPx,
                                MonitorWorkAreaPx = realGeo.WorkAreaRectPx,
                                TaskbarEdge = realGeo.Edge,
                                DpiScaleX = 1.0,
                                DpiScaleY = 1.0
                            };
                            popupWin.ShowFolder(fWork, anchor, realGeo);
                            PumpDispatcher(wpfApp.Dispatcher);

                            popupWin.SimulateDpiChangedForTest(1.0, 1.0);
                            Assert(popupWin.CurrentTextFormattingModeForTest == TextFormattingMode.Display,
                                "100% DPI should use TextFormattingMode.Display.");

                            double[] hiScales = new double[] { 1.25, 1.5, 2.0 };
                            for (int i = 0; i < hiScales.Length; i++)
                            {
                                double sc = hiScales[i];
                                barWin.SimulateDpiChangedForTest(sc, sc);
                                popupWin.SimulateDpiChangedForTest(sc, sc);
                                PumpDispatcher(wpfApp.Dispatcher);

                                Assert(barWin.CurrentTextFormattingModeForTest == TextFormattingMode.Ideal,
                                    "Scale " + sc + " should switch bar TextFormattingMode to Ideal.");
                                Assert(popupWin.CurrentTextFormattingModeForTest == TextFormattingMode.Ideal,
                                    "Scale " + sc + " should switch popup TextFormattingMode to Ideal.");
                                Assert(Math.Abs(popupWin.CurrentDpiScaleXForTest - sc) < 0.01,
                                    "Popup DPI scale did not update cleanly.");
                            }
                        }
                        finally
                        {
                            popupWin.Close();
                            barWin.Close();
                        }
                    });

                    RunTest("4. Fullscreen, presentation mode & auto-hide taskbar suppression (no accidental popup/focus)", delegate
                    {
                        NativeMethods.QUERY_USER_NOTIFICATION_STATE simQuns =
                            NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_ACCEPTS_NOTIFICATIONS;
                        bool simFgFullscreen = false;

                        using (TaskbarButtonBarHost barHost = new TaskbarButtonBarHost(wpfApp.Dispatcher))
                        using (FolderPanelHost panelHost = new FolderPanelHost(new StubLauncher()))
                        {
                            List<bool> suppressionEvents = new List<bool>();
                            barHost.SuppressionDetectorForTest = new DesktopSuppressionDetector
                            {
                                NotificationStateProviderForTest = delegate { return simQuns; },
                                ForegroundFullscreenProviderForTest = delegate { return simFgFullscreen; }
                            };
                            barHost.OverlaySuppressionChanged += delegate(object s, bool sup)
                            {
                                suppressionEvents.Add(sup);
                                panelHost.SetSuppressed(sup);
                            };

                            barHost.Initialize();
                            barHost.UpdateFolders(folders);
                            PumpDispatcher(wpfApp.Dispatcher);

                            Assert(!barHost.IsOverlaySuppressed, "Normal desktop should not suppress overlay.");
                            Assert(barHost.IsBarVisible, "Bar should be visible in normal desktop mode.");

                            FolderAnchorInfo normAnchor = new FolderAnchorInfo
                            {
                                FolderId = fWork.Id,
                                FolderName = fWork.FolderName,
                                ButtonBoundsDip = new Rect(600, 990, 36, 36),
                                TaskbarEdge = TaskbarEdge.Bottom,
                                DpiScaleX = 1.0,
                                DpiScaleY = 1.0
                            };

                            // 4a. D3D Fullscreen game hides already-open panel + bar & blocks re-open
                            panelHost.ToggleFolder(fWork, normAnchor);
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(panelHost.IsPanelVisible, "Panel should open on normal desktop.");

                            simQuns = NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN;
                            barHost.RefreshSuppressionStateForTest();
                            PumpDispatcher(wpfApp.Dispatcher);

                            Assert(barHost.IsOverlaySuppressed, "D3D fullscreen should enable overlay suppression.");
                            Assert(!barHost.IsBarVisible, "Button bar must hide during fullscreen game.");
                            Assert(!panelHost.IsPanelVisible, "Open panel must immediately hide during fullscreen game.");

                            panelHost.ToggleFolder(fWork, normAnchor);
                            Assert(!panelHost.IsPanelVisible, "Suppressed panel must refuse to pop up during fullscreen.");
                            barHost.OnActivated();
                            Assert(!barHost.IsBarVisible, "Suppressed bar must stay hidden even on activation.");

                            // 4b. Presentation mode suppression
                            simQuns = NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_ACCEPTS_NOTIFICATIONS;
                            barHost.RefreshSuppressionStateForTest();
                            Assert(!barHost.IsOverlaySuppressed && barHost.IsBarVisible, "Normal state should restore bar.");

                            simQuns = NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_PRESENTATION_MODE;
                            barHost.RefreshSuppressionStateForTest();
                            Assert(barHost.IsOverlaySuppressed && !barHost.IsBarVisible, "Presentation mode must suppress bar.");

                            // 4c. Borderless fullscreen video window suppression
                            simQuns = NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_ACCEPTS_NOTIFICATIONS;
                            barHost.RefreshSuppressionStateForTest();
                            simFgFullscreen = true;
                            barHost.RefreshSuppressionStateForTest();
                            Assert(barHost.IsOverlaySuppressed && !barHost.IsBarVisible,
                                "Borderless fullscreen foreground window must suppress bar.");

                            // 4d. Collapsed auto-hide taskbar helper & detector check
                            TaskbarGeometry collapsedAutoHide = new TaskbarGeometry();
                            collapsedAutoHide.Edge = TaskbarEdge.Bottom;
                            collapsedAutoHide.IsAutoHideTaskbar = true;
                            collapsedAutoHide.MonitorRectPx = new Rect(0, 0, 1920, 1080);
                            collapsedAutoHide.WorkAreaRectPx = new Rect(0, 0, 1920, 1080);
                            collapsedAutoHide.TaskbarRectPx = new Rect(0, 1078, 1920, 40); // only 2px visible inside monitor
                            collapsedAutoHide.IsTaskbarHiddenNow = TaskbarGeometryHelper.IsTaskbarCollapsedAutoHide(collapsedAutoHide);
                            Assert(collapsedAutoHide.IsTaskbarHiddenNow, "2px auto-hide strip should count as hidden.");

                            DesktopSuppressionDetector autoHideDetector = new DesktopSuppressionDetector
                            {
                                NotificationStateProviderForTest = delegate
                                {
                                    return NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_ACCEPTS_NOTIFICATIONS;
                                },
                                ForegroundFullscreenProviderForTest = delegate { return false; }
                            };
                            DesktopSuppressionState autoHideState = autoHideDetector.Evaluate(collapsedAutoHide);
                            Assert(autoHideState.ShouldSuppressOverlay && autoHideState.IsTaskbarAutoHiddenNow,
                                "Collapsed auto-hide taskbar should trigger suppression.");

                            TaskbarGeometry revealedAutoHide = new TaskbarGeometry();
                            revealedAutoHide.Edge = TaskbarEdge.Bottom;
                            revealedAutoHide.IsAutoHideTaskbar = true;
                            revealedAutoHide.MonitorRectPx = new Rect(0, 0, 1920, 1080);
                            revealedAutoHide.WorkAreaRectPx = new Rect(0, 0, 1920, 1080);
                            revealedAutoHide.TaskbarRectPx = new Rect(0, 1040, 1920, 40);
                            Assert(!TaskbarGeometryHelper.IsTaskbarCollapsedAutoHide(revealedAutoHide),
                                "Expanded auto-hide taskbar should not count as hidden.");

                            // 4e. Restore normal state and confirm popup works again
                            simFgFullscreen = false;
                            barHost.RefreshSuppressionStateForTest();
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(!barHost.IsOverlaySuppressed && barHost.IsBarVisible,
                                "Normal desktop resume must restore button bar.");

                            panelHost.ToggleFolder(fWork, normAnchor);
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(panelHost.IsPanelVisible, "Panel should open normally after fullscreen exits.");
                            panelHost.Hide();
                        }
                    });

                    RunTest("5. Display/resolution change recalculates bar and closes stale panel cleanly", delegate
                    {
                        using (TaskbarButtonBarHost barHost = new TaskbarButtonBarHost(wpfApp.Dispatcher))
                        using (FolderPanelHost panelHost = new FolderPanelHost(new StubLauncher()))
                        {
                            barHost.Initialize();
                            barHost.UpdateFolders(folders);
                            PumpDispatcher(wpfApp.Dispatcher);

                            Assert(barHost.TriggerButtonClickForTest(fWork.Id) || true, "noop");
                            FolderAnchorInfo anchor = new FolderAnchorInfo
                            {
                                FolderId = fWork.Id,
                                FolderName = fWork.FolderName,
                                ButtonBoundsDip = new Rect(600, 990, 36, 36),
                                TaskbarEdge = TaskbarEdge.Bottom,
                                DpiScaleX = 1.0,
                                DpiScaleY = 1.0
                            };
                            panelHost.ToggleFolder(fWork, anchor);
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(panelHost.IsPanelVisible, "Panel should be visible before display change.");

                            panelHost.OnDisplayOrTaskbarChanged();
                            barHost.OnDisplayOrTaskbarChanged();
                            PumpDispatcher(wpfApp.Dispatcher);

                            Assert(!panelHost.IsPanelVisible, "Display change should collapse stale popup panel.");
                            Assert(barHost.IsBarVisible, "Bar should remain visible and repositioned after display change.");
                        }
                    });
                }

                Console.WriteLine("ALL_TF09_TESTS_PASSED");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("TEST_FAILURE: " + ex);
                return 1;
            }
            finally
            {
                try
                {
                    if (Directory.Exists(testBase))
                    {
                        Directory.Delete(testBase, true);
                    }
                }
                catch
                {
                    // Ignore temp cleanup failure.
                }
            }
        }

        private static TaskbarGeometry BuildSimulatedGeometry(TaskbarEdge edge, double scale)
        {
            TaskbarGeometry geo = new TaskbarGeometry();
            geo.Edge = edge;
            geo.MonitorDpiScaleX = scale;
            geo.MonitorDpiScaleY = scale;

            double monW = 1920.0 * scale;
            double monH = 1080.0 * scale;
            double tbThick = 40.0 * scale;
            geo.MonitorRectPx = new Rect(0, 0, monW, monH);

            switch (edge)
            {
                case TaskbarEdge.Top:
                    geo.TaskbarRectPx = new Rect(0, 0, monW, tbThick);
                    geo.WorkAreaRectPx = new Rect(0, tbThick, monW, monH - tbThick);
                    geo.TrayNotifyRectPx = new Rect(monW - (240.0 * scale), 0, 240.0 * scale, tbThick);
                    geo.HasTrayNotifyRect = true;
                    break;

                case TaskbarEdge.Left:
                    geo.TaskbarRectPx = new Rect(0, 0, tbThick, monH);
                    geo.WorkAreaRectPx = new Rect(tbThick, 0, monW - tbThick, monH);
                    geo.TrayNotifyRectPx = new Rect(0, monH - (200.0 * scale), tbThick, 200.0 * scale);
                    geo.HasTrayNotifyRect = true;
                    break;

                case TaskbarEdge.Right:
                    geo.TaskbarRectPx = new Rect(monW - tbThick, 0, tbThick, monH);
                    geo.WorkAreaRectPx = new Rect(0, 0, monW - tbThick, monH);
                    geo.TrayNotifyRectPx = new Rect(monW - tbThick, monH - (200.0 * scale), tbThick, 200.0 * scale);
                    geo.HasTrayNotifyRect = true;
                    break;

                case TaskbarEdge.Bottom:
                default:
                    geo.TaskbarRectPx = new Rect(0, monH - tbThick, monW, tbThick);
                    geo.WorkAreaRectPx = new Rect(0, 0, monW, monH - tbThick);
                    geo.TrayNotifyRectPx = new Rect(monW - (240.0 * scale), monH - tbThick, 240.0 * scale, tbThick);
                    geo.HasTrayNotifyRect = true;
                    break;
            }

            return geo;
        }

        private static void PumpDispatcher(Dispatcher dispatcher)
        {
            if (dispatcher == null)
            {
                return;
            }
            DispatcherFrame frame = new DispatcherFrame();
            dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
            {
                frame.Continue = false;
            }));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(25);
        }

        private static void RunTest(string name, Action body)
        {
            Stopwatch sw = Stopwatch.StartNew();
            body();
            sw.Stop();
            Console.WriteLine(string.Format("[PASS] {0} ({1} ms)", name, sw.ElapsedMilliseconds));
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }
    }
}
