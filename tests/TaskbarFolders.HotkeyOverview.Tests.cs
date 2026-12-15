using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Input;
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
using TaskbarFolders.Shell.Theme;
using TaskbarFolders.Shell.UI;

namespace TaskbarFolders.HotkeyOverview.Tests
{
    internal sealed class RecordingLauncher : IShortcutLauncher
    {
        public readonly List<string> Launched = new List<string>();

        public ResolvedShortcut Resolve(string shortcutPath)
        {
            return ShortcutResolver.Resolve(shortcutPath);
        }

        public bool Launch(string shortcutPath, bool runAsAdministrator)
        {
            Launched.Add(shortcutPath);
            return true;
        }

        public LaunchResult LaunchDetailed(string shortcutPath, bool runAsAdministrator)
        {
            Launched.Add(shortcutPath);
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
                "TaskbarFolders_Hotkey_Test_" + Guid.NewGuid().ToString("N"));
            string rootDir = Path.Combine(testBase, "Root");
            string configDir = Path.Combine(testBase, "Config");
            string configPath = Path.Combine(configDir, "folders.json");

            Application wpfApp = new Application();
            wpfApp.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            try
            {
                Directory.CreateDirectory(configDir);
                Directory.CreateDirectory(rootDir);

                string dirAI = Path.Combine(rootDir, "AI");
                string dirSP = Path.Combine(rootDir, "SP");
                Directory.CreateDirectory(dirAI);
                Directory.CreateDirectory(dirSP);
                File.WriteAllText(Path.Combine(dirAI, "Pi助手.url"), "[InternetShortcut]\r\nURL=https://example.com\r\n");
                File.WriteAllText(Path.Combine(dirSP, "视频工具.url"), "[InternetShortcut]\r\nURL=https://example.org\r\n");

                using (FolderCatalogService catalog = new FolderCatalogService(configPath, rootDir))
                {
                    catalog.Initialize();
                    IList<FolderSnapshot> folders = catalog.GetFolders();
                    Assert(folders.Count == 2, "Expected 2 folders.");

                    RunTest("1. Smart cursor positioning prefers right, flips left/up at edges and mixed-DPI monitors", delegate
                    {
                        MonitorDisplayInfo mon100 = new MonitorDisplayInfo
                        {
                            MonitorRectPx = new Rect(0, 0, 1920, 1080),
                            WorkAreaRectPx = new Rect(0, 0, 1920, 1040),
                            DpiScaleX = 1.0,
                            DpiScaleY = 1.0
                        };

                        // Center cursor -> appears to the right of cursor, within work area
                        Point pCenter = PanelPositionCalculator.CalculateCursorPositionPx(new Point(500, 400), 420, 220, mon100);
                        Assert(pCenter.X > 500, "Panel should open to the right of cursor when room is sufficient.");
                        Assert(pCenter.Y >= 380 && pCenter.Y + 220 <= 1040, "Center cursor Y out of bounds.");

                        // Right-edge cursor -> flips to the LEFT of cursor
                        Point pRight = PanelPositionCalculator.CalculateCursorPositionPx(new Point(1880, 400), 420, 220, mon100);
                        Assert(pRight.X + 420 <= 1880, "When cursor is near right edge, panel must flip left of cursor! X=" + pRight.X);
                        Assert(pRight.X >= 6 && pRight.X + 420 <= 1920 - 6, "Flipped left panel out of work area.");

                        // Bottom-right corner cursor -> flips BOTH left of cursor AND above cursor
                        Point pBottomRight = PanelPositionCalculator.CalculateCursorPositionPx(new Point(1890, 1010), 420, 220, mon100);
                        Assert(pBottomRight.X + 420 <= 1890, "Bottom-right cursor should flip left.");
                        Assert(pBottomRight.Y + 220 <= 1010, "Bottom-right cursor should flip above cursor! Y=" + pBottomRight.Y);
                        Assert(pBottomRight.Y >= 6 && pBottomRight.Y + 220 <= 1040 - 6, "Flipped up panel overflowed work area.");

                        // Negative-X secondary monitor @ 150% DPI
                        MonitorDisplayInfo monNeg150 = new MonitorDisplayInfo
                        {
                            MonitorRectPx = new Rect(-1920, 0, 1920, 1080),
                            WorkAreaRectPx = new Rect(-1920, 0, 1920, 1020),
                            DpiScaleX = 1.5,
                            DpiScaleY = 1.5
                        };
                        Point pSecRight = PanelPositionCalculator.CalculateCursorPositionPx(new Point(-60, 300), 420, 220, monNeg150);
                        double panelWPx = 420 * 1.5;
                        Assert(pSecRight.X + panelWPx <= -60, "Secondary monitor right edge must flip left inside secondary monitor.");
                        Assert(pSecRight.X >= -1920 && pSecRight.X + panelWPx <= 0, "Panel leaked outside negative-X monitor.");
                    });

                    RunTest("2. Root overview -> click folder -> top-left Back button / Backspace -> hotkey toggle -> launch", delegate
                    {
                        RecordingLauncher launcher = new RecordingLauncher();
                        using (FolderPanelHost panelHost = new FolderPanelHost(launcher))
                        {
                            MonitorDisplayInfo monInfo = new MonitorDisplayInfo
                            {
                                MonitorRectPx = new Rect(0, 0, 1920, 1080),
                                WorkAreaRectPx = new Rect(0, 0, 1920, 1040),
                                DpiScaleX = 1.0,
                                DpiScaleY = 1.0
                            };

                            // Open root overview at cursor
                            string iconReqFolderId = null;
                            string pinReqFolderId = null;
                            panelHost.ChangeIconRequested += delegate(object s, FolderSnapshot f) { iconReqFolderId = f.Id; };
                            panelHost.PinFolderToTaskbarRequested += delegate(object s, FolderSnapshot f) { pinReqFolderId = f.Id; };

                            panelHost.ToggleRootOverviewAtCursor(folders, new Point(450, 350), monInfo);
                            PumpDispatcher(wpfApp.Dispatcher);
                            FolderPopupWindow popup = panelHost.PopupWindowForTest;
                            Assert(panelHost.IsPanelVisible && panelHost.IsRootOverviewVisible, "Root overview should open.");
                            Assert(popup != null && popup.IsRootOverviewMode, "Popup should be in root overview mode.");
                            Assert(!popup.IsBackButtonVisibleForTest, "Back button should be hidden on root overview.");
                            Assert(popup.RenderedItemCount == 2, "Expected 2 folder tiles in root overview, got " + popup.RenderedItemCount);

                            // Verify Root Overview tile right-click menu allows custom icon & taskbar pinning
                            IList<string> overviewHeaders = popup.GetOverviewFolderContextMenuHeadersForTest(0);
                            Assert(overviewHeaders.Contains("更换图标...") &&
                                   overviewHeaders.Contains("恢复默认图标") &&
                                   overviewHeaders.Contains("重命名") &&
                                   overviewHeaders.Contains("固定到任务栏...") &&
                                   overviewHeaders.Contains("打开所在文件夹") &&
                                   overviewHeaders.Contains("删除文件夹..."),
                                "Root overview folder context menu missing expected management actions.");
                            Assert(popup.SimulateOverviewFolderContextActionForTest(0, "更换图标..."), "Failed to trigger 更换图标...");
                            Assert(popup.SimulateOverviewFolderContextActionForTest(0, "固定到任务栏..."), "Failed to trigger 固定到任务栏...");
                            Assert(iconReqFolderId == folders[0].Id && pinReqFolderId == folders[0].Id,
                                "Overview context actions did not bubble folder events to host.");

                            // Drill into folder 0 ("AI")
                            Assert(popup.SimulateOverviewFolderClickForTest(0), "Failed to click folder tile 0 in overview.");
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(panelHost.IsPanelVisible && !panelHost.IsRootOverviewVisible, "Should have drilled into single folder.");
                            Assert(popup.IsBackButtonVisibleForTest, "Top-left Back button must be visible inside single folder.");
                            Assert(popup.RenderedItemCount == 1, "Expected 1 app inside AI folder.");

                            // Click top-left Back button -> returns to Root Overview
                            Assert(popup.SimulateBackButtonClickForTest(), "SimulateBackButtonClickForTest failed.");
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(panelHost.IsPanelVisible && panelHost.IsRootOverviewVisible, "Back button must return to root overview.");
                            Assert(!popup.IsBackButtonVisibleForTest, "Back button should hide on root overview.");

                            // Drill into folder 1 ("SP"), then press Backspace key -> returns to Root Overview
                            Assert(popup.SimulateOverviewFolderClickForTest(1), "Failed to click folder tile 1.");
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(popup.IsBackButtonVisibleForTest, "Expected Back button visible inside SP.");
                            Assert(popup.SimulateKeyDownForTest(Key.Back), "Backspace navigation failed.");
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(panelHost.IsRootOverviewVisible, "Backspace should return to root overview.");

                            // Pressing hotkey again toggles closed cleanly
                            panelHost.ToggleRootOverviewAtCursor(folders, new Point(450, 350), monInfo);
                            Stopwatch closeSw = Stopwatch.StartNew();
                            while (popup.IsVisible && closeSw.ElapsedMilliseconds < 600)
                            {
                                PumpDispatcher(wpfApp.Dispatcher);
                                Thread.Sleep(15);
                            }
                            Assert(!panelHost.IsPanelVisible && !popup.IsVisible, "Second hotkey press should collapse overview.");

                            // Reopen, drill in, launch app -> collapses panel & launches shortcut
                            panelHost.ToggleRootOverviewAtCursor(folders, new Point(450, 350), monInfo);
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(popup.SimulateOverviewFolderClickForTest(0), "Failed to open AI.");
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(popup.SimulateItemClickForTest(0), "Failed to click app tile.");
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(launcher.Launched.Count == 1 && !panelHost.IsPanelVisible,
                                "Launching app from drilled-down folder should execute and collapse panel.");
                        }
                    });

                    RunTest("3. Global hotkey registration (Ctrl+Alt+F8) and SettingsWindow persistence", delegate
                    {
                        using (ShellMessageWindow shellWin = new ShellMessageWindow())
                        {
                            // Choose Ctrl + Alt + F9 (very unlikely to collide on test host)
                            bool registered = shellWin.RegisterGlobalHotkey(true, NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT, 0x78);
                            Assert(registered, "RegisterGlobalHotkey(Ctrl+Alt+F9) failed.");
                            Assert(shellWin.RegisterGlobalHotkey(false, 0, 0), "Unregistering global hotkey failed.");
                        }

                        StartupRegistrationService fakeStartup = new StartupRegistrationService(
                            @"Software\TaskbarFolders_Unused", "TaskbarFolders", @"C:\Fake\TaskbarFolders.exe");
                        ThemeManager tm = new ThemeManager();
                        SettingsWindow settingsWin = new SettingsWindow(catalog, fakeStartup, tm.CurrentPalette);
                        try
                        {
                            settingsWin.Show();
                            PumpDispatcher(wpfApp.Dispatcher);

                            Assert(settingsWin.IsHotkeyEnabledForTest, "Global hotkey should default to enabled.");
                            Assert(settingsWin.HotkeyDisplayTextForTest == "Alt + Q",
                                "Default hotkey display text expected 'Alt + Q', got '" + settingsWin.HotkeyDisplayTextForTest + "'");

                            // Change to Ctrl + Shift + K (0x4B)
                            settingsWin.SetHotkeyForTest(true, NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT, 0x4B);
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(settingsWin.HotkeyDisplayTextForTest == "Ctrl + Shift + K",
                                "Updated hotkey text mismatch: " + settingsWin.HotkeyDisplayTextForTest);
                        }
                        finally
                        {
                            settingsWin.Close();
                            tm.Dispose();
                        }

                        using (FolderCatalogService reloaded = new FolderCatalogService(configPath, rootDir))
                        {
                            reloaded.Initialize();
                            AppSettings saved = reloaded.GetSettings();
                            Assert(saved.EnableGlobalHotkey, "EnableGlobalHotkey did not persist.");
                            Assert(saved.HotkeyModifiers == (NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT),
                                "HotkeyModifiers did not persist.");
                            Assert(saved.HotkeyVirtualKey == 0x4B, "HotkeyVirtualKey did not persist.");
                        }
                    });

                    RunTest("4. Outside click dismisses opened folder/overview popup while inside clicks & modal ops stay open", delegate
                    {
                        RecordingLauncher launcher = new RecordingLauncher();
                        using (FolderPanelHost panelHost = new FolderPanelHost(launcher))
                        {
                            MonitorDisplayInfo monInfo = new MonitorDisplayInfo
                            {
                                MonitorRectPx = new Rect(0, 0, 1920, 1080),
                                WorkAreaRectPx = new Rect(0, 0, 1920, 1040),
                                DpiScaleX = 1.0,
                                DpiScaleY = 1.0
                            };

                            // Test single pinned-style folder popup
                            TaskbarGeometry simGeo = new TaskbarGeometry();
                            simGeo.Edge = TaskbarEdge.Bottom;
                            simGeo.MonitorRectPx = monInfo.MonitorRectPx;
                            simGeo.WorkAreaRectPx = monInfo.WorkAreaRectPx;
                            simGeo.TaskbarRectPx = new Rect(0, 1040, 1920, 40);
                            simGeo.MonitorDpiScaleX = 1.0;
                            simGeo.MonitorDpiScaleY = 1.0;

                            FolderAnchorInfo anchor = new FolderAnchorInfo
                            {
                                FolderId = folders[0].Id,
                                FolderName = folders[0].FolderName,
                                ButtonScreenBoundsPx = new Rect(300, 1040, 40, 40),
                                ButtonBoundsDip = new Rect(300, 1040, 40, 40),
                                TaskbarBoundsPx = simGeo.TaskbarRectPx,
                                MonitorBoundsPx = simGeo.MonitorRectPx,
                                MonitorWorkAreaPx = simGeo.WorkAreaRectPx,
                                TaskbarEdge = TaskbarEdge.Bottom,
                                DpiScaleX = 1.0,
                                DpiScaleY = 1.0
                            };

                            panelHost.ToggleFolder(folders[0], anchor);
                            PumpDispatcher(wpfApp.Dispatcher);
                            FolderPopupWindow popup = panelHost.PopupWindowForTest;
                            Assert(panelHost.IsPanelVisible && popup.IsVisible, "Folder popup should be visible.");

                            NativeMethods.RECT rc;
                            Assert(NativeMethods.GetWindowRect(popup.WindowHandle, out rc), "GetWindowRect failed.");
                            int centerX = (rc.Left + rc.Right) / 2;
                            int centerY = (rc.Top + rc.Bottom) / 2;

                            // Click inside popup -> must NOT dismiss
                            Assert(!popup.SimulateOutsideClickForTest(centerX, centerY), "Inside click must not trigger outside dismissal.");
                            Assert(panelHost.IsPanelVisible, "Panel should remain visible after inside click.");

                            // Modal dialog open -> outside click suppressed
                            panelHost.BeginModalOperation();
                            Assert(!popup.SimulateOutsideClickForTest(10, 10), "Outside click must be suppressed while modal dialog is active.");
                            panelHost.EndModalOperation();
                            PumpDispatcher(wpfApp.Dispatcher);

                            // Click outside popup -> must dismiss even without Deactivated
                            Assert(popup.SimulateOutsideClickForTest(10, 10), "Outside click should trigger dismissal.");
                            Stopwatch closeSw = Stopwatch.StartNew();
                            while (popup.IsVisible && closeSw.ElapsedMilliseconds < 600)
                            {
                                PumpDispatcher(wpfApp.Dispatcher);
                                Thread.Sleep(15);
                            }
                            Assert(!panelHost.IsPanelVisible && !popup.IsVisible, "Popup must be closed after outside click.");

                            // Test root overview outside click dismissal
                            panelHost.ToggleRootOverviewAtCursor(folders, new Point(450, 350), monInfo);
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(panelHost.IsRootOverviewVisible && popup.IsVisible, "Root overview should open.");
                            Assert(popup.SimulateOutsideClickForTest(5, 5), "Outside click should dismiss root overview.");
                            closeSw.Restart();
                            while (popup.IsVisible && closeSw.ElapsedMilliseconds < 600)
                            {
                                PumpDispatcher(wpfApp.Dispatcher);
                                Thread.Sleep(15);
                            }
                            Assert(!panelHost.IsPanelVisible && !popup.IsVisible, "Root overview must close on outside click.");
                        }
                    });

                    RunTest("5. Alt+Q reopen at new cursor position during fade-out jumps directly without stale Position A flash", delegate
                    {
                        RecordingLauncher launcher = new RecordingLauncher();
                        using (FolderPanelHost panelHost = new FolderPanelHost(launcher))
                        {
                            MonitorDisplayInfo monInfo = new MonitorDisplayInfo
                            {
                                MonitorRectPx = new Rect(0, 0, 1920, 1080),
                                WorkAreaRectPx = new Rect(0, 0, 1920, 1040),
                                DpiScaleX = 1.0,
                                DpiScaleY = 1.0
                            };

                            // Open at Position A (300, 300)
                            panelHost.ToggleRootOverviewAtCursor(folders, new Point(300, 300), monInfo);
                            PumpDispatcher(wpfApp.Dispatcher);
                            FolderPopupWindow popup = panelHost.PopupWindowForTest;
                            Point posA = popup.LastComputedPositionPxForTest;
                            Assert(posA.X >= 300, "Position A should open to the right of (300,300).");

                            // Start closing (fade-out animation active) and immediately reopen at Position B (1700, 800)
                            panelHost.ToggleRootOverviewAtCursor(folders, new Point(300, 300), monInfo);
                            Assert(!panelHost.IsPanelVisible, "First toggle off should mark panel hidden.");

                            panelHost.ToggleRootOverviewAtCursor(folders, new Point(1700, 800), monInfo);
                            PumpDispatcher(wpfApp.Dispatcher);

                            Assert(panelHost.IsPanelVisible && panelHost.IsRootOverviewVisible && popup.IsVisible,
                                "Reopening during fade-out at Position B must leave overview open and visible.");

                            Point posB = popup.LastComputedPositionPxForTest;
                            Assert(posB.X > posA.X + 400, "Position B should reflect new cursor region, not stale Position A.");

                            NativeMethods.RECT rcB;
                            Assert(NativeMethods.GetWindowRect(popup.WindowHandle, out rcB), "GetWindowRect failed at Position B.");
                            Assert(Math.Abs(rcB.Left - posB.X) <= 4.0 && Math.Abs(rcB.Top - posB.Y) <= 4.0,
                                string.Format("Win32 window rect ({0},{1}) mismatch with computed Position B ({2},{3}).",
                                    rcB.Left, rcB.Top, posB.X, posB.Y));
                        }
                    });

                    RunTest("6. Multi-level nested subfolders: overview & taskbar drill-down, breadcrumb Back, launch & item add", delegate
                    {
                        string nestedBase = Path.Combine(testBase, "NestedTest");
                        string nestedRoot = Path.Combine(nestedBase, "Root");
                        string nestedCfg = Path.Combine(nestedBase, "Config", "folders.json");
                        Directory.CreateDirectory(nestedRoot);
                        Directory.CreateDirectory(Path.GetDirectoryName(nestedCfg));

                        string toolsDir = Path.Combine(nestedRoot, "工具");
                        string adobeDir = Path.Combine(toolsDir, "Adobe");
                        string pluginDir = Path.Combine(adobeDir, "插件");
                        string modelDir = Path.Combine(toolsDir, "建模");
                        Directory.CreateDirectory(pluginDir);
                        Directory.CreateDirectory(modelDir);

                        File.WriteAllText(Path.Combine(adobeDir, "PS.url"), "[InternetShortcut]\r\nURL=https://example.com/ps\r\n");
                        File.WriteAllText(Path.Combine(pluginDir, "Filter.url"), "[InternetShortcut]\r\nURL=https://example.com/filter\r\n");
                        File.WriteAllText(Path.Combine(modelDir, "Blender.url"), "[InternetShortcut]\r\nURL=https://example.com/blender\r\n");

                        string extDir = Path.Combine(nestedBase, "External");
                        Directory.CreateDirectory(extDir);
                        string extraUrl = Path.Combine(extDir, "Illustrator.url");
                        File.WriteAllText(extraUrl, "[InternetShortcut]\r\nURL=https://example.com/ai\r\n");

                        using (FolderCatalogService nestedCatalog = new FolderCatalogService(nestedCfg, nestedRoot))
                        {
                            nestedCatalog.Initialize();
                            AppItemManagementService itemMgr = new AppItemManagementService(nestedCatalog);
                            IList<FolderSnapshot> topFolders = nestedCatalog.GetFolders();
                            Assert(topFolders.Count == 1 && topFolders[0].FolderName == "工具", "Expected 1 top folder '工具'.");
                            Assert(topFolders[0].SubFolders.Count == 2, "Expected 2 subfolders under '工具'.");
                            Assert(topFolders[0].SubFolders[0].FolderName == "Adobe" && topFolders[0].SubFolders[0].SubFolders.Count == 1,
                                "Expected Adobe -> 插件 3-level nesting.");

                            RecordingLauncher launcher = new RecordingLauncher();
                            using (FolderPanelHost panelHost = new FolderPanelHost(launcher))
                            {
                                MonitorDisplayInfo monInfo = new MonitorDisplayInfo
                                {
                                    MonitorRectPx = new Rect(0, 0, 1920, 1080),
                                    WorkAreaRectPx = new Rect(0, 0, 1920, 1040),
                                    DpiScaleX = 1.0,
                                    DpiScaleY = 1.0
                                };

                                // A) Cursor-anchored Alt+Q multi-level drill-down & Back navigation
                                panelHost.ToggleRootOverviewAtCursor(topFolders, new Point(400, 350), monInfo);
                                PumpDispatcher(wpfApp.Dispatcher);
                                FolderPopupWindow popup = panelHost.PopupWindowForTest;
                                Assert(panelHost.IsRootOverviewVisible, "Expected root overview.");

                                Assert(popup.SimulateOverviewFolderClickForTest(0), "Click 工具 failed.");
                                PumpDispatcher(wpfApp.Dispatcher);
                                Assert(!popup.IsEmptyMessageVisible, "工具 folder containing subfolders must not appear empty.");
                                Assert(popup.RenderedItemCount == 2, "Expected 2 subfolder tiles inside 工具.");
                                Assert(popup.IsBackButtonVisibleForTest && popup.HeaderTitleForTest == "工具",
                                    "Expected header '工具' with back button.");

                                // Drill into Adobe (level 2)
                                Assert(popup.SimulateSubFolderClickForTest(0), "Click Adobe failed.");
                                PumpDispatcher(wpfApp.Dispatcher);
                                Assert(popup.HeaderTitleForTest == "工具 / Adobe", "Expected breadcrumb '工具 / Adobe', got " + popup.HeaderTitleForTest);
                                Assert(popup.RenderedItemCount == 2, "Expected 1 subfolder (插件) + 1 app (PS) inside Adobe.");

                                // Drill into 插件 (level 3)
                                Assert(popup.SimulateSubFolderClickForTest(0), "Click 插件 failed.");
                                PumpDispatcher(wpfApp.Dispatcher);
                                Assert(popup.HeaderTitleForTest == "工具 / Adobe / 插件", "Expected breadcrumb '工具 / Adobe / 插件'.");
                                Assert(popup.RenderedItemCount == 1, "Expected Filter.url inside 插件.");

                                // Step-by-step Back: Backspace -> Adobe -> Back button -> 工具 -> Back button -> Root Overview
                                Assert(popup.SimulateKeyDownForTest(Key.Back), "Backspace from level 3 failed.");
                                PumpDispatcher(wpfApp.Dispatcher);
                                Assert(popup.HeaderTitleForTest == "工具 / Adobe", "Backspace should return to '工具 / Adobe'.");

                                Assert(popup.SimulateBackButtonClickForTest(), "Back button from level 2 failed.");
                                PumpDispatcher(wpfApp.Dispatcher);
                                Assert(popup.HeaderTitleForTest == "工具", "Back button should return to '工具'.");

                                Assert(popup.SimulateBackButtonClickForTest(), "Back button from level 1 failed.");
                                PumpDispatcher(wpfApp.Dispatcher);
                                Assert(panelHost.IsRootOverviewVisible, "Back from level 1 should return to root overview.");
                                panelHost.Hide();
                                PumpDispatcher(wpfApp.Dispatcher);

                                // B) Taskbar-anchored open of 工具 -> Adobe -> Back button visibility & app add/launch
                                TaskbarGeometry simGeo = new TaskbarGeometry
                                {
                                    Edge = TaskbarEdge.Bottom,
                                    MonitorRectPx = monInfo.MonitorRectPx,
                                    WorkAreaRectPx = monInfo.WorkAreaRectPx,
                                    TaskbarRectPx = new Rect(0, 1040, 1920, 40),
                                    MonitorDpiScaleX = 1.0,
                                    MonitorDpiScaleY = 1.0
                                };
                                FolderAnchorInfo anchor = new FolderAnchorInfo
                                {
                                    FolderId = topFolders[0].Id,
                                    FolderName = topFolders[0].FolderName,
                                    ButtonScreenBoundsPx = new Rect(300, 1040, 40, 40),
                                    ButtonBoundsDip = new Rect(300, 1040, 40, 40),
                                    TaskbarBoundsPx = simGeo.TaskbarRectPx,
                                    MonitorBoundsPx = simGeo.MonitorRectPx,
                                    MonitorWorkAreaPx = simGeo.WorkAreaRectPx,
                                    TaskbarEdge = TaskbarEdge.Bottom,
                                    DpiScaleX = 1.0,
                                    DpiScaleY = 1.0
                                };

                                panelHost.ToggleFolder(topFolders[0], anchor);
                                PumpDispatcher(wpfApp.Dispatcher);
                                Assert(!popup.IsBackButtonVisibleForTest, "Top-level taskbar folder should hide Back button.");
                                Assert(popup.SimulateSubFolderClickForTest(0), "Taskbar folder -> Adobe drill-down failed.");
                                PumpDispatcher(wpfApp.Dispatcher);
                                Assert(popup.IsBackButtonVisibleForTest, "Nested subfolder under taskbar folder must show Back button.");
                                Assert(popup.HeaderTitleForTest == "工具 / Adobe", "Taskbar nested breadcrumb mismatch.");

                                // Add app into nested subfolder Adobe
                                ItemOperationResult addRes = itemMgr.AddShortcutFiles(panelHost.ActiveFolderId, new string[] { extraUrl });
                                Assert(addRes.Success, "AddShortcutFiles to nested subfolder failed: " + addRes.ErrorMessage);
                                Assert(File.Exists(Path.Combine(adobeDir, "Illustrator.url")), "Added file missing in nested folder.");
                                panelHost.UpdateAllFolders(nestedCatalog.GetFolders());
                                PumpDispatcher(wpfApp.Dispatcher);
                                Assert(popup.RenderedItemCount == 3, "Expected 1 subfolder + 2 apps in Adobe after live add.");

                                // Enter on first item (subfolder 0 = 插件) drills down; Enter on app launches
                                Assert(popup.SimulateBackButtonClickForTest(), "Back button should return from Adobe to 工具 in taskbar mode.");
                                PumpDispatcher(wpfApp.Dispatcher);
                                Assert(!popup.IsBackButtonVisibleForTest, "Returning to top-level taskbar folder should hide Back button again.");

                                Assert(popup.SimulateSubFolderClickForTest(1), "Click 建模 failed.");
                                PumpDispatcher(wpfApp.Dispatcher);
                                Assert(popup.SimulateKeyDownForTest(Key.Enter), "Enter on Blender.url failed.");
                                PumpDispatcher(wpfApp.Dispatcher);
                                Assert(launcher.Launched.Count == 1 && launcher.Launched[0].EndsWith("Blender.url", StringComparison.OrdinalIgnoreCase),
                                    "Launching item from nested subfolder failed.");
                            }
                        }
                    });
                }

                Console.WriteLine("ALL_HOTKEY_OVERVIEW_TESTS_PASSED");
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
                    // Ignore cleanup error.
                }
            }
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
