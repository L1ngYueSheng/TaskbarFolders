using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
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

namespace TaskbarFolders.Settings.Tests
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
                "TaskbarFolders_TF10_Test_" + Guid.NewGuid().ToString("N"));
            string rootA = Path.Combine(testBase, "RootA");
            string rootB = Path.Combine(testBase, "RootB");
            string configDir = Path.Combine(testBase, "Config");
            string configPath = Path.Combine(configDir, "folders.json");
            string hkcuTestRoot = @"Software\TaskbarFolders_TF10_Test_" + Guid.NewGuid().ToString("N");
            string hkcuTestRun = hkcuTestRoot + @"\Run";

            Application wpfApp = new Application();
            wpfApp.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            try
            {
                Directory.CreateDirectory(configDir);
                Directory.CreateDirectory(rootA);
                Directory.CreateDirectory(rootB);

                string oldFolder = Path.Combine(rootA, "旧目录A");
                Directory.CreateDirectory(oldFolder);
                string oldShortcut = Path.Combine(oldFolder, "OldApp.url");
                File.WriteAllText(oldShortcut, "[InternetShortcut]\r\nURL=https://example.com\r\n");

                string newFolder = Path.Combine(rootB, "新目录B");
                Directory.CreateDirectory(newFolder);
                string newShortcut = Path.Combine(newFolder, "NewApp.url");
                File.WriteAllText(newShortcut, "[InternetShortcut]\r\nURL=https://example.org\r\n");

                using (FolderCatalogService catalog = new FolderCatalogService(configPath, rootA))
                using (ThemeManager themeManager = new ThemeManager())
                using (TaskbarButtonBarHost barHost = new TaskbarButtonBarHost(wpfApp.Dispatcher))
                using (FolderPanelHost panelHost = new FolderPanelHost(new StubLauncher()))
                {
                    catalog.Initialize();
                    themeManager.ApplySettings(catalog.GetSettings());

                    Action syncAppearance = delegate
                    {
                        barHost.ApplyAppearance(themeManager.CurrentPalette, themeManager.EnableAcrylic);
                        panelHost.ApplyAppearance(
                            themeManager.CurrentPalette,
                            themeManager.EnableAcrylic,
                            themeManager.EnableAnimation,
                            themeManager.PanelMaxHeight);
                    };

                    SettingsWindow settingsWin = null;
                    catalog.SettingsChanged += delegate(object s, AppSettings next)
                    {
                        themeManager.ApplySettings(next);
                        if (settingsWin != null)
                        {
                            settingsWin.ApplyTheme(themeManager.CurrentPalette);
                        }
                    };
                    catalog.CatalogChanged += delegate(object s, CatalogChangedEventArgs e)
                    {
                        barHost.UpdateFolders(e.Folders);
                    };
                    themeManager.ThemeChanged += delegate
                    {
                        syncAppearance();
                        if (settingsWin != null)
                        {
                            settingsWin.ApplyTheme(themeManager.CurrentPalette);
                        }
                    };

                    syncAppearance();
                    barHost.Initialize();
                    barHost.UpdateFolders(catalog.GetFolders());
                    PumpDispatcher(wpfApp.Dispatcher);

                    StartupRegistrationService startupSvc = new StartupRegistrationService(
                        hkcuTestRun,
                        "TaskbarFolders",
                        @"C:\Program Files\任务栏文件夹\TaskbarFolders.exe");

                    settingsWin = new SettingsWindow(catalog, startupSvc, themeManager.CurrentPalette);
                    try
                    {
                        settingsWin.Show();
                        PumpDispatcher(wpfApp.Dispatcher);

                        RunTest("1. Settings modifications apply immediately and persist to folders.json", delegate
                        {
                            Assert(settingsWin.SelectedThemeModeForTest == ThemeMode.Auto, "Expected initial ThemeMode=Auto.");

                            settingsWin.SelectThemeModeForTest(ThemeMode.Light);
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(themeManager.CurrentPalette.IsLight, "ThemeManager should switch immediately to Light.");
                            Assert(catalog.GetSettings().ThemeMode == ThemeMode.Light, "Catalog settings should persist Light.");

                            settingsWin.SelectThemeModeForTest(ThemeMode.Dark);
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(!themeManager.CurrentPalette.IsLight, "ThemeManager should switch immediately to Dark.");

                            settingsWin.SetPanelMaxHeightForTest(620.0);
                            settingsWin.SetAnimationEnabledForTest(false);
                            settingsWin.SetAcrylicEnabledForTest(false);
                            PumpDispatcher(wpfApp.Dispatcher);

                            IList<FolderSnapshot> curFolders = catalog.GetFolders();
                            FolderAnchorInfo anchor = new FolderAnchorInfo
                            {
                                FolderId = curFolders[0].Id,
                                FolderName = curFolders[0].FolderName,
                                ButtonBoundsDip = new Rect(600, 990, 36, 36),
                                TaskbarEdge = TaskbarEdge.Bottom,
                                DpiScaleX = 1.0,
                                DpiScaleY = 1.0
                            };
                            panelHost.ToggleFolder(curFolders[0], anchor);
                            PumpDispatcher(wpfApp.Dispatcher);
                            FolderPopupWindow popup = panelHost.PopupWindowForTest;
                            Assert(popup != null && !popup.IsAnimationEnabledForTest, "Animation off should apply immediately to popup.");
                            Assert(!popup.IsAcrylicActiveForTest, "Acrylic off should apply immediately to popup.");
                            Assert(Math.Abs(popup.MaxContentHeight - 620.0) < 1.0 || popup.MaxContentHeight <= 620.0,
                                "Panel max height did not update cleanly: " + popup.MaxContentHeight);
                            panelHost.Hide();

                            // Restart persistence check
                            using (FolderCatalogService reloaded = new FolderCatalogService(configPath, rootA))
                            {
                                reloaded.Initialize();
                                AppSettings saved = reloaded.GetSettings();
                                Assert(saved.ThemeMode == ThemeMode.Dark, "Restart did not persist ThemeMode=Dark.");
                                Assert(Math.Abs(saved.PanelMaxHeight - 620.0) < 0.1, "Restart did not persist PanelMaxHeight=620.");
                                Assert(!saved.EnableAnimation, "Restart did not persist EnableAnimation=false.");
                                Assert(!saved.EnableAcrylic, "Restart did not persist EnableAcrylic=false.");
                            }
                        });

                        RunTest("2. Current-user HKCU Run autostart write, quoting, and removal", delegate
                        {
                            Assert(string.Equals(
                                StartupRegistrationService.DefaultRunSubKeyPath,
                                @"Software\Microsoft\Windows\CurrentVersion\Run",
                                StringComparison.OrdinalIgnoreCase),
                                "Unexpected default HKCU Run path.");

                            Assert(!settingsWin.IsAutoStartCheckedForTest, "Autostart should initially be off in isolated key.");
                            Assert(startupSvc.GetRegisteredCommand() == null, "Expected no registry entry initially.");

                            settingsWin.SetAutoStartForTest(true);
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(startupSvc.IsEnabled(), "Autostart toggle ON should write HKCU registry value.");
                            string regCmd = startupSvc.GetRegisteredCommand();
                            Assert(regCmd == "\"C:\\Program Files\\任务栏文件夹\\TaskbarFolders.exe\"",
                                "Expected quoted executable command, got: " + regCmd);

                            using (RegistryKey verifyKey = Registry.CurrentUser.OpenSubKey(hkcuTestRun, false))
                            {
                                Assert(verifyKey != null, "Expected HKCU subkey to exist.");
                                Assert(verifyKey.GetValue("TaskbarFolders") as string == regCmd, "HKCU value mismatch.");
                            }

                            StartupRegistrationService freshCheck = new StartupRegistrationService(
                                hkcuTestRun,
                                "TaskbarFolders",
                                @"C:\Program Files\任务栏文件夹\TaskbarFolders.exe");
                            Assert(freshCheck.IsEnabled(), "Fresh StartupRegistrationService should observe enabled autostart.");

                            settingsWin.SetAutoStartForTest(false);
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(!startupSvc.IsEnabled(), "Autostart toggle OFF should delete registry value.");
                            Assert(startupSvc.GetRegisteredCommand() == null, "Registry value should be null after disabling.");
                        });

                        RunTest("3. Root folder change shows non-migration notice, preserves old files, and rescans immediately", delegate
                        {
                            Assert(!string.IsNullOrEmpty(settingsWin.RootChangeNoticeTextForTest) &&
                                   settingsWin.RootChangeNoticeTextForTest.IndexOf("不会自动搬迁", StringComparison.Ordinal) >= 0,
                                "Settings UI must visibly state that switching root does not auto-migrate old folders.");

                            // Cancel path
                            settingsWin.ConfirmRootFolderChangeForTest = delegate { return false; };
                            Assert(!settingsWin.ApplyRootFolderChangeForTest(rootB), "Cancelled root change should return false.");
                            Assert(string.Equals(catalog.RootFolder, rootA, StringComparison.OrdinalIgnoreCase),
                                "Root folder should remain RootA after cancel.");

                            // Approve path
                            bool promptShown = false;
                            settingsWin.ConfirmRootFolderChangeForTest = delegate(string cur, string next)
                            {
                                promptShown = string.Equals(cur, rootA, StringComparison.OrdinalIgnoreCase) &&
                                    string.Equals(next, rootB, StringComparison.OrdinalIgnoreCase);
                                return true;
                            };

                            Assert(settingsWin.ApplyRootFolderChangeForTest(rootB), "Confirmed root change should succeed.");
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(promptShown, "Expected root folder confirmation callback.");
                            Assert(string.Equals(catalog.RootFolder, rootB, StringComparison.OrdinalIgnoreCase),
                                "Catalog RootFolder did not switch to RootB.");

                            IList<FolderSnapshot> switchedFolders = catalog.GetFolders();
                            Assert(switchedFolders.Count == 1 && switchedFolders[0].FolderName == "新目录B",
                                "Expected immediate rescan of RootB with 新目录B.");
                            Assert(switchedFolders[0].Items.Count == 1 && switchedFolders[0].Items[0].DisplayName == "NewApp",
                                "Expected NewApp inside 新目录B after immediate rescan.");

                            IList<string> barIds = barHost.GetDisplayedFolderIds();
                            Assert(barIds.Count == 1 && barIds[0] == switchedFolders[0].Id,
                                "Taskbar button bar did not update immediately to RootB folder.");

                            Assert(File.Exists(oldShortcut), "Old folder contents must remain untouched when switching root.");

                            // Restart loads RootB
                            using (FolderCatalogService restarted = new FolderCatalogService(configPath, rootA))
                            {
                                restarted.Initialize();
                                Assert(string.Equals(restarted.RootFolder, rootB, StringComparison.OrdinalIgnoreCase),
                                    "Persisted RootFolder should reload as RootB on restart.");
                                IList<FolderSnapshot> reloadedFolders = restarted.GetFolders();
                                Assert(reloadedFolders.Count == 1 && reloadedFolders[0].FolderName == "新目录B",
                                    "Restart should preserve RootB folders.");
                            }
                        });
                    }
                    finally
                    {
                        settingsWin.Close();
                    }
                }

                Console.WriteLine("ALL_TF10_TESTS_PASSED");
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
                    Registry.CurrentUser.DeleteSubKeyTree(hkcuTestRoot, false);
                }
                catch
                {
                    // Ignore HKCU test cleanup error.
                }
                try
                {
                    if (Directory.Exists(testBase))
                    {
                        Directory.Delete(testBase, true);
                    }
                }
                catch
                {
                    // Ignore temp dir cleanup error.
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
