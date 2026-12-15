using System;
using System.Collections.Generic;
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

namespace TaskbarFolders.Panel.Tests
{
    internal sealed class RecordingLauncher : IShortcutLauncher
    {
        public readonly List<string> LaunchedPaths = new List<string>();

        public ResolvedShortcut Resolve(string shortcutPath)
        {
            return ShortcutResolver.Resolve(shortcutPath);
        }

        public bool Launch(string shortcutPath, bool runAsAdministrator)
        {
            return LaunchDetailed(shortcutPath, runAsAdministrator).Success;
        }

        public LaunchResult LaunchDetailed(string shortcutPath, bool runAsAdministrator)
        {
            LaunchedPaths.Add(shortcutPath);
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
                "TaskbarFolders_TF04_Test_" + Guid.NewGuid().ToString("N"));
            string rootDir = Path.Combine(testBase, "Root");
            string configDir = Path.Combine(testBase, "Config");
            string configPath = Path.Combine(configDir, "folders.json");

            Application wpfApp = new Application();
            wpfApp.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            try
            {
                Directory.CreateDirectory(configDir);
                Directory.CreateDirectory(rootDir);

                string dirEmpty = Path.Combine(rootDir, "空目录");
                string dir4 = Path.Combine(rootDir, "四项");
                string dir10 = Path.Combine(rootDir, "十项");
                string dir30 = Path.Combine(rootDir, "三十项");

                Directory.CreateDirectory(dirEmpty);
                Directory.CreateDirectory(dir4);
                Directory.CreateDirectory(dir10);
                Directory.CreateDirectory(dir30);

                CreateDummyApps(dir4, 3, "App");
                File.WriteAllText(
                    Path.Combine(dir4, "超长名称测试应用程序快捷方式第一二三四五六七八九十.lnk"),
                    "longname");
                CreateDummyApps(dir10, 10, "TenApp");
                CreateDummyApps(dir30, 30, "ThirtyApp");

                using (FolderCatalogService catalog = new FolderCatalogService(configPath, rootDir))
                {
                    catalog.Initialize();
                    IList<FolderSnapshot> folders = catalog.GetFolders();
                    FolderSnapshot fEmpty = FindByName(folders, "空目录");
                    FolderSnapshot f4 = FindByName(folders, "四项");
                    FolderSnapshot f10 = FindByName(folders, "十项");
                    FolderSnapshot f30 = FindByName(folders, "三十项");

                    RecordingLauncher mockLauncher = new RecordingLauncher();
                    using (TaskbarButtonBarHost barHost = new TaskbarButtonBarHost(wpfApp.Dispatcher))
                    using (FolderPanelHost panelHost = new FolderPanelHost(mockLauncher))
                    {
                        barHost.FolderButtonClicked += delegate(object s, FolderButtonClickedEventArgs e)
                        {
                            panelHost.ToggleFolder(e.Folder, e.Anchor);
                            barHost.SetActiveFolder(panelHost.ActiveFolderId);
                        };
                        panelHost.PanelVisibilityChanged += delegate
                        {
                            barHost.SetActiveFolder(panelHost.ActiveFolderId);
                        };

                        barHost.Initialize();
                        barHost.UpdateFolders(folders);
                        PumpDispatcher(wpfApp.Dispatcher);

                        RunTest("1. PanelPositionCalculator clamping and multi-edge anchoring", delegate
                        {
                            TaskbarGeometry simGeo = new TaskbarGeometry();
                            simGeo.Edge = TaskbarEdge.Bottom;
                            simGeo.MonitorRectPx = new Rect(0, 0, 1920, 1080);
                            simGeo.WorkAreaRectPx = new Rect(0, 0, 1920, 1040);
                            simGeo.TaskbarRectPx = new Rect(0, 1040, 1920, 40);

                            FolderAnchorInfo rightEdgeAnchor = new FolderAnchorInfo
                            {
                                ButtonBoundsDip = new Rect(1880, 998, 36, 36),
                                TaskbarEdge = TaskbarEdge.Bottom,
                                DpiScaleX = 1.0,
                                DpiScaleY = 1.0
                            };
                            Point rightPos = PanelPositionCalculator.CalculatePositionDip(rightEdgeAnchor, 420, 200, simGeo);
                            Assert(rightPos.X + 420 <= 1920 - 6.0 + 0.1, "Panel overflowed right work area edge.");
                            Assert(rightPos.Y + 200 <= rightEdgeAnchor.ButtonBoundsDip.Top, "Bottom taskbar panel should sit above button.");

                            FolderAnchorInfo leftEdgeAnchor = new FolderAnchorInfo
                            {
                                ButtonBoundsDip = new Rect(2, 998, 36, 36),
                                TaskbarEdge = TaskbarEdge.Bottom,
                                DpiScaleX = 1.0,
                                DpiScaleY = 1.0
                            };
                            Point leftPos = PanelPositionCalculator.CalculatePositionDip(leftEdgeAnchor, 420, 200, simGeo);
                            Assert(leftPos.X >= 6.0 - 0.1, "Panel overflowed left work area edge.");

                            simGeo.Edge = TaskbarEdge.Top;
                            simGeo.WorkAreaRectPx = new Rect(0, 40, 1920, 1040);
                            simGeo.TaskbarRectPx = new Rect(0, 0, 1920, 40);
                            FolderAnchorInfo topAnchor = new FolderAnchorInfo
                            {
                                ButtonBoundsDip = new Rect(900, 44, 36, 36),
                                TaskbarEdge = TaskbarEdge.Top,
                                DpiScaleX = 1.0,
                                DpiScaleY = 1.0
                            };
                            Point topPos = PanelPositionCalculator.CalculatePositionDip(topAnchor, 420, 200, simGeo);
                            Assert(topPos.Y >= topAnchor.ButtonBoundsDip.Bottom, "Top taskbar panel should open below button.");

                            // Live desktop anchor test
                            Assert(barHost.TriggerButtonClickForTest(f4.Id), "Failed to click f4 button.");
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(panelHost.IsPanelVisible, "Panel should be visible.");
                            IntPtr panelHwnd = panelHost.PanelWindowHandle;
                            Assert(panelHwnd != IntPtr.Zero && NativeMethods.IsWindowVisible(panelHwnd), "Panel HWND not visible.");

                            TaskbarGeometry realGeo = TaskbarGeometryHelper.QueryTaskbarGeometry();
                            NativeMethods.RECT rcPanel;
                            Assert(NativeMethods.GetWindowRect(panelHwnd, out rcPanel), "GetWindowRect failed on popup panel.");
                            Assert(rcPanel.Left >= realGeo.WorkAreaRectPx.Left - 2 && rcPanel.Right <= realGeo.WorkAreaRectPx.Right + 2,
                                "Live popup panel horizontal bounds outside work area.");
                            Assert(rcPanel.Top >= realGeo.WorkAreaRectPx.Top - 2 && rcPanel.Bottom <= realGeo.WorkAreaRectPx.Bottom + 2,
                                "Live popup panel vertical bounds outside work area.");
                            Console.WriteLine(string.Format("    Live Panel HWND=0x{0:X}, Rect=({1},{2},{3},{4})",
                                panelHwnd.ToInt64(), rcPanel.Left, rcPanel.Top, rcPanel.Right, rcPanel.Bottom));
                            panelHost.Hide();
                            PumpDispatcher(wpfApp.Dispatcher);
                        });

                        RunTest("2. Layouts for 0, 4, 10, and 30 applications", delegate
                        {
                            // 0 apps
                            Assert(barHost.TriggerButtonClickForTest(fEmpty.Id), "Click fEmpty failed.");
                            PumpDispatcher(wpfApp.Dispatcher);
                            FolderPopupWindow popup = panelHost.PopupWindowForTest;
                            Assert(popup.IsEmptyMessageVisible, "Empty message should be visible.");
                            Assert(popup.EmptyMessageText == "空文件夹，将应用快捷方式拖入此文件夹",
                                "Empty message text mismatch: " + popup.EmptyMessageText);

                            // 4 apps
                            Assert(barHost.TriggerButtonClickForTest(f4.Id), "Click f4 failed.");
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(!popup.IsEmptyMessageVisible, "Empty message should hide when items exist.");
                            Assert(popup.CurrentColumns == 4, "Expected 4 columns for 4 apps, got " + popup.CurrentColumns);
                            Assert(popup.RenderedItemCount == 4, "Expected 4 tiles.");
                            Assert(popup.ScrollableHeight <= 0.1, "4 apps should not require vertical scrolling.");
                            double iconW, iconH;
                            TextTrimming trimming;
                            TextWrapping wrapping;
                            Assert(popup.TryGetTileMetrics(0, out iconW, out iconH, out trimming, out wrapping), "Tile metrics failed.");
                            Assert(Math.Abs(iconW - 48.0) < 0.1 && Math.Abs(iconH - 48.0) < 0.1, "Icon size must be 48x48.");
                            Assert(trimming == TextTrimming.CharacterEllipsis && wrapping == TextWrapping.NoWrap,
                                "App name must be single-line ellipsized.");

                            // 10 apps
                            Assert(barHost.TriggerButtonClickForTest(f10.Id), "Click f10 failed.");
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(popup.CurrentColumns == 5, "Expected 5 columns for 10 apps, got " + popup.CurrentColumns);
                            Assert(popup.RenderedItemCount == 10, "Expected 10 tiles.");

                            // 30 apps
                            Assert(barHost.TriggerButtonClickForTest(f30.Id), "Click f30 failed.");
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(popup.CurrentColumns == 6, "Expected 6 columns for 30 apps, got " + popup.CurrentColumns);
                            Assert(popup.RenderedItemCount == 30, "Expected 30 tiles.");
                            Assert(popup.ScrollableHeight > 0.0, "30 apps should enable scrolling (ScrollableHeight > 0).");
                            Console.WriteLine(string.Format("    30-item ScrollableHeight={0:F1}, MaxContentHeight={1:F1}",
                                popup.ScrollableHeight, popup.MaxContentHeight));
                            panelHost.Hide();
                            PumpDispatcher(wpfApp.Dispatcher);
                        });

                        RunTest("3. Single popup instance and clean folder switching", delegate
                        {
                            Assert(barHost.TriggerButtonClickForTest(f4.Id), "Click f4 failed.");
                            PumpDispatcher(wpfApp.Dispatcher);
                            IntPtr hwndA = panelHost.PanelWindowHandle;
                            Assert(panelHost.ActiveFolderId == f4.Id, "Expected f4 active.");

                            Assert(barHost.TriggerButtonClickForTest(f10.Id), "Switch to f10 failed.");
                            PumpDispatcher(wpfApp.Dispatcher);
                            IntPtr hwndB = panelHost.PanelWindowHandle;
                            Assert(hwndA == hwndB && hwndA != IntPtr.Zero, "Panel must reuse single window instance.");
                            Assert(panelHost.ActiveFolderId == f10.Id, "Expected f10 active after switch.");
                            Assert(panelHost.PopupWindowForTest.RenderedItemCount == 10, "Expected 10 items after switch.");
                        });

                        RunTest("4. All close rules (same button, Esc, Deactivated anti-bounce, tile click)", delegate
                        {
                            // Same button closes
                            Assert(barHost.TriggerButtonClickForTest(f10.Id), "Second click f10 failed.");
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(!panelHost.IsPanelVisible, "Second click on same button must close panel.");

                            // Esc closes
                            Assert(barHost.TriggerButtonClickForTest(f4.Id), "Open f4 failed.");
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(panelHost.IsPanelVisible, "f4 should be open.");
                            Assert(panelHost.PopupWindowForTest.SimulateKeyDownForTest(Key.Escape), "Esc handling failed.");
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(!panelHost.IsPanelVisible, "Esc must close panel.");

                            // Wait past anti-bounce window then test Deactivated + anti-bounce guard
                            Thread.Sleep(280);
                            Assert(barHost.TriggerButtonClickForTest(f4.Id), "Reopen f4 failed.");
                            PumpDispatcher(wpfApp.Dispatcher);
                            panelHost.PopupWindowForTest.SimulateDeactivatedForTest();
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(!panelHost.IsPanelVisible, "Deactivated must close panel.");

                            // Immediate same-button toggle within 250ms must NOT bounce back open
                            Assert(barHost.TriggerButtonClickForTest(f4.Id), "Anti-bounce toggle failed.");
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(!panelHost.IsPanelVisible, "Anti-bounce guard failed: panel reopened on same-button close click.");

                            // Tile click launches and closes
                            Thread.Sleep(280);
                            mockLauncher.LaunchedPaths.Clear();
                            Assert(barHost.TriggerButtonClickForTest(f4.Id), "Open f4 for click test failed.");
                            PumpDispatcher(wpfApp.Dispatcher);
                            string expectedPath = f4.Items[2].FullPath;
                            Assert(panelHost.PopupWindowForTest.SimulateItemClickForTest(2), "Tile click failed.");
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(!panelHost.IsPanelVisible, "Tile click must close panel.");
                            Assert(mockLauncher.LaunchedPaths.Count == 1 && mockLauncher.LaunchedPaths[0] == expectedPath,
                                "Launcher did not receive exact clicked shortcut path.");
                        });

                        RunTest("5. Full keyboard flow: select -> navigate -> Enter launch -> collapse", delegate
                        {
                            Thread.Sleep(280);
                            mockLauncher.LaunchedPaths.Clear();
                            Assert(barHost.TriggerButtonClickForTest(f10.Id), "Open f10 for keyboard test failed.");
                            PumpDispatcher(wpfApp.Dispatcher);

                            FolderPopupWindow popup = panelHost.PopupWindowForTest;
                            Assert(popup.SelectedIndex == 0, "Initial SelectedIndex should be 0.");
                            Assert(popup.SimulateKeyDownForTest(Key.Right), "Right failed.");
                            Assert(popup.SelectedIndex == 1, "Expected SelectedIndex 1 after Right.");
                            Assert(popup.SimulateKeyDownForTest(Key.Down), "Down failed.");
                            Assert(popup.SelectedIndex == 6, "Expected SelectedIndex 6 after Down in 5-col grid.");
                            Assert(popup.SimulateKeyDownForTest(Key.Left), "Left failed.");
                            Assert(popup.SelectedIndex == 5, "Expected SelectedIndex 5 after Left.");

                            string expectedKbPath = f10.Items[5].FullPath;
                            Assert(popup.SimulateKeyDownForTest(Key.Enter), "Enter failed.");
                            PumpDispatcher(wpfApp.Dispatcher);

                            Assert(mockLauncher.LaunchedPaths.Count == 1 && mockLauncher.LaunchedPaths[0] == expectedKbPath,
                                "Keyboard Enter did not launch selected item [5].");
                            Assert(!panelHost.IsPanelVisible, "Panel must collapse after keyboard Enter launch.");
                        });
                    }
                }

                Console.WriteLine();
                Console.WriteLine("ALL TF-04 POPUP PANEL TESTS PASSED.");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("TEST SUITE FAILED: " + ex);
                return 1;
            }
            finally
            {
                try { wpfApp.Shutdown(0); } catch { }
                try
                {
                    if (Directory.Exists(testBase))
                    {
                        Directory.Delete(testBase, true);
                    }
                }
                catch { }
            }
        }

        private static void CreateDummyApps(string dir, int count, string prefix)
        {
            for (int i = 1; i <= count; i++)
            {
                string name = string.Format("{0}_{1:00}.lnk", prefix, i);
                File.WriteAllText(Path.Combine(dir, name), "dummy");
            }
        }

        private static FolderSnapshot FindByName(IList<FolderSnapshot> folders, string name)
        {
            for (int i = 0; i < folders.Count; i++)
            {
                if (string.Equals(folders[i].FolderName, name, StringComparison.OrdinalIgnoreCase))
                {
                    return folders[i];
                }
            }
            throw new InvalidOperationException("Folder not found: " + name);
        }

        private static void PumpDispatcher(Dispatcher dispatcher)
        {
            DispatcherFrame frame = new DispatcherFrame();
            dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
            {
                frame.Continue = false;
            }));
            Dispatcher.PushFrame(frame);
        }

        private static void RunTest(string name, Action body)
        {
            Console.WriteLine("[RUN] " + name);
            body();
            Console.WriteLine("  PASS");
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException("ASSERTION FAILED: " + message);
            }
        }
    }
}
