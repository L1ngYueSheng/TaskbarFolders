using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using TaskbarFolders.Data.Models;
using TaskbarFolders.Data.Services;
using TaskbarFolders.Launcher;
using TaskbarFolders.Launcher.Models;
using TaskbarFolders.Panel;
using TaskbarFolders.Panel.UI;
using TaskbarFolders.Shell.Host;
using TaskbarFolders.Shell.Models;
using TaskbarFolders.Shell.Theme;
using TaskbarFolders.Shell.UI;

namespace TaskbarFolders.Theme.Tests
{
    internal sealed class MockThemeLauncher : IShortcutLauncher
    {
        public readonly List<string> Launched = new List<string>();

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
                "TaskbarFolders_TF08_Test_" + Guid.NewGuid().ToString("N"));
            string rootDir = Path.Combine(testBase, "Root");
            string configDir = Path.Combine(testBase, "Config");
            string configPath = Path.Combine(configDir, "folders.json");

            Application wpfApp = new Application();
            wpfApp.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            try
            {
                Directory.CreateDirectory(configDir);
                Directory.CreateDirectory(rootDir);

                string dirA = Path.Combine(rootDir, "工作");
                string dirB = Path.Combine(rootDir, "娱乐");
                Directory.CreateDirectory(dirA);
                Directory.CreateDirectory(dirB);
                File.WriteAllText(Path.Combine(dirA, "App1.lnk"), "1");
                File.WriteAllText(Path.Combine(dirA, "App2.lnk"), "2");
                File.WriteAllText(Path.Combine(dirB, "Game1.lnk"), "g");

                bool simulatedSystemLight = false;
                MockThemeLauncher mockLauncher = new MockThemeLauncher();

                using (FolderCatalogService catalog = new FolderCatalogService(configPath, rootDir))
                using (ThemeManager themeMgr = new ThemeManager(delegate { return simulatedSystemLight; }))
                using (TaskbarButtonBarHost barHost = new TaskbarButtonBarHost(wpfApp.Dispatcher))
                using (FolderPanelHost panelHost = new FolderPanelHost(mockLauncher))
                {
                    themeMgr.ThemeChanged += delegate(object s, ThemePalette palette)
                    {
                        barHost.ApplyAppearance(palette, themeMgr.EnableAcrylic);
                        panelHost.ApplyAppearance(palette, themeMgr.EnableAcrylic, themeMgr.EnableAnimation, themeMgr.PanelMaxHeight);
                    };
                    catalog.SettingsChanged += delegate(object s, AppSettings settings)
                    {
                        themeMgr.ApplySettings(settings);
                    };
                    barHost.FolderButtonClicked += delegate(object s, FolderButtonClickedEventArgs e)
                    {
                        panelHost.ToggleFolder(e.Folder, e.Anchor);
                        barHost.SetActiveFolder(panelHost.ActiveFolderId);
                    };
                    panelHost.PanelVisibilityChanged += delegate
                    {
                        barHost.SetActiveFolder(panelHost.ActiveFolderId);
                    };

                    catalog.Initialize();
                    AppSettings initial = catalog.GetSettings();
                    themeMgr.ApplySettings(initial);
                    barHost.Initialize();
                    barHost.ApplyAppearance(themeMgr.CurrentPalette, themeMgr.EnableAcrylic);
                    panelHost.ApplyAppearance(themeMgr.CurrentPalette, themeMgr.EnableAcrylic, themeMgr.EnableAnimation, themeMgr.PanelMaxHeight);
                    barHost.UpdateFolders(catalog.GetFolders());
                    PumpDispatcher(wpfApp.Dispatcher);

                    IList<FolderSnapshot> folders = catalog.GetFolders();
                    Assert(barHost.TriggerButtonClickForTest(folders[0].Id), "Failed to open panel.");
                    PumpDispatcher(wpfApp.Dispatcher);

                    FolderPopupWindow popup = panelHost.PopupWindowForTest;
                    TaskbarButtonBarWindow barWindow = barHost.BarWindowForTest;

                    RunTest("1. Auto system theme switching updates bar and panel live, plus Light/Dark manual overrides", delegate
                    {
                        Color darkPanelBg = popup.CurrentPanelBackgroundColorForTest;
                        Color darkBarBg = barWindow.CurrentBackgroundColorForTest;
                        Assert(!themeMgr.IsEffectiveLightTheme, "Expected initial Dark theme.");

                        // Switch simulated OS theme -> Light
                        simulatedSystemLight = true;
                        themeMgr.NotifySystemThemeChanged();
                        PumpDispatcher(wpfApp.Dispatcher);
                        Assert(themeMgr.IsEffectiveLightTheme, "ThemeManager did not switch to Light on OS change.");
                        Color lightPanelBg = popup.CurrentPanelBackgroundColorForTest;
                        Color lightBarBg = barWindow.CurrentBackgroundColorForTest;
                        Assert(lightPanelBg != darkPanelBg, "Popup panel background did not update on Light switch.");
                        Assert(lightBarBg != darkBarBg, "Taskbar bar background did not update on Light switch.");

                        // Manual Dark override while OS is Light
                        AppSettings s = catalog.GetSettings();
                        s.ThemeMode = ThemeMode.Dark;
                        catalog.UpdateSettings(s);
                        PumpDispatcher(wpfApp.Dispatcher);
                        Assert(!themeMgr.IsEffectiveLightTheme, "Manual Dark override failed while OS is Light.");

                        // Manual Light override while OS is Dark
                        simulatedSystemLight = false;
                        themeMgr.NotifySystemThemeChanged();
                        s.ThemeMode = ThemeMode.Light;
                        catalog.UpdateSettings(s);
                        PumpDispatcher(wpfApp.Dispatcher);
                        Assert(themeMgr.IsEffectiveLightTheme, "Manual Light override failed while OS is Dark.");
                    });

                    RunTest("2. Distinct Hover / Selected / Pressed visual states in Light and Dark palettes", delegate
                    {
                        ThemePalette[] palettes = new ThemePalette[]
                        {
                            ThemePalette.CreateLight(false),
                            ThemePalette.CreateDark(false),
                            ThemePalette.CreateLight(true),
                            ThemePalette.CreateDark(true)
                        };

                        for (int i = 0; i < palettes.Length; i++)
                        {
                            ThemePalette p = palettes[i];
                            Assert(p.HoverBackground.Color.A > 0 && p.SelectedBackground.Color.A > 0 && p.PressedBackground.Color.A > 0,
                                "State backgrounds must be visible.");
                            Assert(p.HoverBackground.Color != p.SelectedBackground.Color &&
                                   p.SelectedBackground.Color != p.PressedBackground.Color &&
                                   p.HoverBackground.Color != p.PressedBackground.Color,
                                "Hover, Selected, and Pressed must have distinct visual colors.");
                        }
                    });

                    RunTest("3. Acrylic enabled + forced-unavailable/disabled fallback without visual breakage", delegate
                    {
                        AppSettings s = catalog.GetSettings();
                        s.EnableAcrylic = true;
                        catalog.UpdateSettings(s);
                        PumpDispatcher(wpfApp.Dispatcher);
                        Assert(popup.ActualWidth > 100 && popup.ActualHeight > 80, "Popup dimensions invalid with acrylic enabled.");

                        // Force acrylic unavailable -> must fall back cleanly to solid translucent without exception
                        popup.ForceAcrylicUnavailableForTest = true;
                        barWindow.ForceAcrylicUnavailableForTest = true;
                        PumpDispatcher(wpfApp.Dispatcher);
                        Assert(!popup.IsAcrylicActiveForTest && !barWindow.IsAcrylicActiveForTest,
                            "Forced-unavailable acrylic should deactivate composition backdrop.");
                        Assert(popup.CurrentPanelBackgroundColorForTest.A > 200,
                            "Fallback background should remain readable.");
                        Assert(popup.ActualWidth > 100 && popup.ActualHeight > 80,
                            "Popup dimensions broken after acrylic fallback.");

                        popup.ForceAcrylicUnavailableForTest = false;
                        barWindow.ForceAcrylicUnavailableForTest = false;

                        // Explicit disable acrylic setting
                        s.EnableAcrylic = false;
                        catalog.UpdateSettings(s);
                        PumpDispatcher(wpfApp.Dispatcher);
                        Assert(!popup.IsAcrylicActiveForTest && !barWindow.IsAcrylicActiveForTest,
                            "Disabled acrylic should keep backdrop off.");
                        Assert(popup.CurrentPanelBackgroundColorForTest.A >= 230,
                            "Non-acrylic background should use solid translucent alpha.");
                    });

                    RunTest("4. Animations <= 150ms and full interaction parity when animations disabled", delegate
                    {
                        Assert(popup.OpenAnimationDurationMs <= 150 && popup.CloseAnimationDurationMs <= 150,
                            "Open/close animation durations must not exceed 150ms.");

                        // Animated close + pump dispatcher until 100ms fade-out completes
                        Assert(panelHost.IsPanelVisible, "Panel should currently be visible.");
                        Assert(popup.SimulateKeyDownForTest(Key.Escape), "Esc failed.");
                        Stopwatch closeSw = Stopwatch.StartNew();
                        while (popup.IsVisible && closeSw.ElapsedMilliseconds < 600)
                        {
                            PumpDispatcher(wpfApp.Dispatcher);
                            Thread.Sleep(15);
                        }
                        PumpDispatcher(wpfApp.Dispatcher);
                        Assert(!panelHost.IsPanelVisible && !popup.IsVisible, "Animated close left panel visible.");

                        // Disable animation
                        AppSettings s = catalog.GetSettings();
                        s.EnableAnimation = false;
                        s.PanelMaxHeight = 360.0;
                        catalog.UpdateSettings(s);
                        PumpDispatcher(wpfApp.Dispatcher);
                        Assert(!popup.IsAnimationEnabledForTest, "EnableAnimation=false did not propagate.");

                        // Reopen -> switch folder -> keyboard navigate -> Enter launch -> Esc close
                        Thread.Sleep(280);
                        Assert(barHost.TriggerButtonClickForTest(folders[0].Id), "Open folder A failed with animations disabled.");
                        PumpDispatcher(wpfApp.Dispatcher);
                        Assert(panelHost.IsPanelVisible && popup.IsVisible, "Panel failed to open with animations disabled.");

                        Assert(barHost.TriggerButtonClickForTest(folders[1].Id), "Switch to folder B failed with animations disabled.");
                        PumpDispatcher(wpfApp.Dispatcher);
                        Assert(panelHost.ActiveFolderId == folders[1].Id, "Switch failed with animations disabled.");

                        mockLauncher.Launched.Clear();
                        Assert(popup.SimulateKeyDownForTest(Key.Right), "Right failed.");
                        Assert(popup.SelectedIndex == 1, "Expected SelectedIndex 1.");
                        Assert(popup.SimulateKeyDownForTest(Key.Enter), "Enter failed.");
                        PumpDispatcher(wpfApp.Dispatcher);
                        Assert(mockLauncher.Launched.Count == 1, "Enter launch failed with animations disabled.");
                        Assert(!panelHost.IsPanelVisible && !popup.IsVisible, "Panel did not close synchronously with animations disabled.");

                        // Open and Esc close with animations disabled
                        Thread.Sleep(280);
                        Assert(barHost.TriggerButtonClickForTest(folders[1].Id), "Reopen failed.");
                        PumpDispatcher(wpfApp.Dispatcher);
                        Assert(popup.SimulateKeyDownForTest(Key.Escape), "Esc failed with animations disabled.");
                        PumpDispatcher(wpfApp.Dispatcher);
                        Assert(!panelHost.IsPanelVisible && !popup.IsVisible, "Esc close failed with animations disabled.");
                    });
                }

                RunTest("5. Appearance settings persist across FolderCatalogService restart", delegate
                {
                    using (FolderCatalogService catalog2 = new FolderCatalogService(configPath, rootDir))
                    {
                        catalog2.Initialize();
                        AppSettings loaded = catalog2.GetSettings();
                        Assert(loaded.ThemeMode == ThemeMode.Light, "ThemeMode did not persist.");
                        Assert(!loaded.EnableAcrylic, "EnableAcrylic did not persist.");
                        Assert(!loaded.EnableAnimation, "EnableAnimation did not persist.");
                        Assert(Math.Abs(loaded.PanelMaxHeight - 360.0) < 0.1, "PanelMaxHeight did not persist.");
                    }
                });

                Console.WriteLine();
                Console.WriteLine("ALL TF-08 THEME & APPEARANCE TESTS PASSED.");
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
