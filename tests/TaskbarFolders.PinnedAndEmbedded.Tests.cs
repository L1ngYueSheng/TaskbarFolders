using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Media;
using System.Windows.Threading;
using TaskbarFolders.Data.Models;
using TaskbarFolders.Data.Services;
using TaskbarFolders.Launcher;
using TaskbarFolders.Launcher.Models;
using TaskbarFolders.Panel;
using TaskbarFolders.Shell.Host;
using TaskbarFolders.Shell.Interop;
using TaskbarFolders.Shell.Models;
using TaskbarFolders.Shell.Theme;
using TaskbarFolders.Shell.UI;

namespace TaskbarFolders.PinnedAndEmbedded.Tests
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
                "TaskbarFolders_PinEmb_Test_" + Guid.NewGuid().ToString("N"));
            string rootDir = Path.Combine(testBase, "Root");
            string configDir = Path.Combine(testBase, "Config");
            string configPath = Path.Combine(configDir, "folders.json");
            string pinnedDir = Path.Combine(testBase, "Pinned");
            string assetsDir = Path.Combine(testBase, "Assets");
            string repoRoot = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".."));
            string distExe = Path.Combine(repoRoot, "dist", "TaskbarFolders-Portable", "TaskbarFolders.exe");

            System.Windows.Application wpfApp = new System.Windows.Application();
            wpfApp.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            try
            {
                Directory.CreateDirectory(configDir);
                Directory.CreateDirectory(rootDir);
                Directory.CreateDirectory(pinnedDir);
                Directory.CreateDirectory(assetsDir);

                string pngPath = Path.Combine(assetsDir, "custom.png");
                using (Bitmap bmp = new Bitmap(48, 48))
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(System.Drawing.Color.RoyalBlue);
                    bmp.Save(pngPath, ImageFormat.Png);
                }

                Directory.CreateDirectory(Path.Combine(rootDir, "工作"));
                Directory.CreateDirectory(Path.Combine(rootDir, "工具"));

                using (FolderCatalogService catalog = new FolderCatalogService(configPath, rootDir))
                {
                    catalog.Initialize();
                    IList<FolderSnapshot> folders = catalog.GetFolders();
                    Assert(folders.Count == 2, "Expected 2 folders.");
                    FolderSnapshot fWork = folders[0];
                    FolderSnapshot fTool = folders[1];
                    catalog.UpdateFolderIcon(fTool.Id, pngPath);
                    folders = catalog.GetFolders();
                    fWork = folders[0];
                    fTool = folders[1];

                    RunTest("1. PinnedShortcutService generates distinct AppUserModelID shortcuts and PNG->ICO icons", delegate
                    {
                        Assert(File.Exists(distExe), "Expected built TaskbarFolders.exe at " + distExe);
                        PinnedShortcutService.SyncAllShortcuts(folders, distExe, pinnedDir);

                        string lnkWork = Path.Combine(pinnedDir, fWork.FolderName + ".lnk");
                        string lnkTool = Path.Combine(pinnedDir, fTool.FolderName + ".lnk");
                        Assert(File.Exists(lnkWork), "Missing pinned shortcut for 工作.");
                        Assert(File.Exists(lnkTool), "Missing pinned shortcut for 工具.");

                        ResolvedShortcut resWork = ShortcutResolver.Resolve(lnkWork);
                        ResolvedShortcut resTool = ShortcutResolver.Resolve(lnkTool);
                        Assert(resWork.Arguments.IndexOf(fWork.Id, StringComparison.OrdinalIgnoreCase) >= 0,
                            "Expected --open-folder Id argument in 工作.lnk: " + resWork.Arguments);
                        Assert(resTool.Arguments.IndexOf(fTool.Id, StringComparison.OrdinalIgnoreCase) >= 0,
                            "Expected --open-folder Id argument in 工具.lnk: " + resTool.Arguments);

                        Assert(!string.IsNullOrEmpty(resTool.IconLocation) &&
                               resTool.IconLocation.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) &&
                               File.Exists(resTool.IconLocation),
                            "PNG custom icon should wrap into a valid .ico cache file for taskbar shortcuts.");

                        string aumidWork = PinnedShortcutService.ReadAppUserModelId(lnkWork);
                        string aumidTool = PinnedShortcutService.ReadAppUserModelId(lnkTool);
                        Assert(aumidWork == PinnedShortcutService.BuildAppUserModelId(fWork.Id),
                            "Unexpected AppUserModelID for 工作: " + aumidWork);
                        Assert(aumidTool == PinnedShortcutService.BuildAppUserModelId(fTool.Id),
                            "Unexpected AppUserModelID for 工具: " + aumidTool);
                        Assert(!string.Equals(aumidWork, aumidTool, StringComparison.OrdinalIgnoreCase),
                            "Each folder shortcut must have a unique AppUserModelID so Windows does not merge taskbar pins.");
                    });

                    RunTest("2. ShellMessageWindow decodes WM_COPYDATA open-folder request with cursor coordinates", delegate
                    {
                        using (ShellMessageWindow shellWin = new ShellMessageWindow())
                        {
                            OpenFolderRequestEventArgs received = null;
                            shellWin.OpenFolderRequested += delegate(object s, OpenFolderRequestEventArgs e)
                            {
                                received = e;
                            };

                            string payload = string.Format(CultureInfo.InvariantCulture, "{0}|{1}|{2}", fWork.Id, 642, 1055);
                            byte[] bytes = Encoding.UTF8.GetBytes(payload);
                            IntPtr ptr = Marshal.AllocHGlobal(bytes.Length);
                            try
                            {
                                Marshal.Copy(bytes, 0, ptr, bytes.Length);
                                NativeMethods.COPYDATASTRUCT cds = new NativeMethods.COPYDATASTRUCT();
                                cds.dwData = NativeMethods.OpenFolderCopyDataTag;
                                cds.cbData = bytes.Length;
                                cds.lpData = ptr;
                                NativeMethods.SendMessage(shellWin.Handle, NativeMethods.WM_COPYDATA, IntPtr.Zero, ref cds);
                            }
                            finally
                            {
                                Marshal.FreeHGlobal(ptr);
                            }

                            Assert(received != null, "Expected WM_COPYDATA OpenFolderRequested event.");
                            Assert(received.FolderId == fWork.Id, "FolderId mismatch in WM_COPYDATA.");
                            Assert(received.HasCursorPosition && received.CursorX == 642 && received.CursorY == 1055,
                                "Cursor coordinate mismatch in WM_COPYDATA.");
                        }
                    });

                    RunTest("3. Default Hidden mode (native-only), FloatingAboveTaskbar switch, legacy EmbeddedInTaskbar fallback, and persistence", delegate
                    {
                        using (ThemeManager themeMgr = new ThemeManager())
                        using (TaskbarButtonBarHost barHost = new TaskbarButtonBarHost(wpfApp.Dispatcher))
                        {
                            catalog.SettingsChanged += delegate(object s, AppSettings next)
                            {
                                themeMgr.ApplySettings(next);
                                barHost.SetBarMode(next.ButtonBarMode);
                                barHost.ApplyAppearance(themeMgr.CurrentPalette, themeMgr.EnableAcrylic);
                            };

                            AppSettings initSettings = catalog.GetSettings();
                            Assert(initSettings.ButtonBarMode == ButtonBarMode.Hidden,
                                "Default ButtonBarMode should be Hidden (native pinned icons without overlapping overlay).");

                            themeMgr.ApplySettings(initSettings);
                            barHost.SetBarMode(initSettings.ButtonBarMode);
                            barHost.ApplyAppearance(themeMgr.CurrentPalette, themeMgr.EnableAcrylic);
                            barHost.Initialize();
                            barHost.UpdateFolders(folders);
                            PumpDispatcher(wpfApp.Dispatcher);

                            Assert(!barHost.IsBarVisible, "Default Hidden mode must not render an overlay bar on taskbar.");

                            StartupRegistrationService fakeStartup = new StartupRegistrationService(
                                @"Software\TaskbarFolders_Unused", "TaskbarFolders", distExe);
                            SettingsWindow settingsWin = new SettingsWindow(catalog, fakeStartup, themeMgr.CurrentPalette);
                            try
                            {
                                settingsWin.Show();
                                PumpDispatcher(wpfApp.Dispatcher);

                                settingsWin.SelectBarModeForTest(ButtonBarMode.FloatingAboveTaskbar);
                                PumpDispatcher(wpfApp.Dispatcher);
                                Assert(barHost.IsBarVisible, "FloatingAboveTaskbar mode must show floating taskbar bar.");

                                settingsWin.SelectBarModeForTest(ButtonBarMode.Hidden);
                                PumpDispatcher(wpfApp.Dispatcher);
                                Assert(!barHost.IsBarVisible, "Hidden mode must hide taskbar bar cleanly.");
                            }
                            finally
                            {
                                settingsWin.Close();
                            }
                        }

                        // Persist FloatingAboveTaskbar across restart
                        AppSettings toSave = catalog.GetSettings();
                        toSave.ButtonBarMode = ButtonBarMode.FloatingAboveTaskbar;
                        catalog.UpdateSettings(toSave);

                        using (FolderCatalogService reloaded = new FolderCatalogService(configPath, rootDir))
                        {
                            reloaded.Initialize();
                            Assert(reloaded.GetSettings().ButtonBarMode == ButtonBarMode.FloatingAboveTaskbar,
                                "ButtonBarMode did not persist across restart.");
                        }

                        // Legacy EmbeddedInTaskbar in folders.json must cleanly migrate to Hidden
                        string rawJson = File.ReadAllText(configPath, Encoding.UTF8);
                        File.WriteAllText(
                            configPath,
                            rawJson.Replace("\"FloatingAboveTaskbar\"", "\"EmbeddedInTaskbar\""),
                            Encoding.UTF8);
                        using (FolderCatalogService legacyLoad = new FolderCatalogService(configPath, rootDir))
                        {
                            legacyLoad.Initialize();
                            Assert(legacyLoad.GetSettings().ButtonBarMode == ButtonBarMode.Hidden,
                                "Legacy EmbeddedInTaskbar setting should map cleanly to Hidden.");
                        }
                    });
                }

                Console.WriteLine("ALL_PINNED_AND_EMBEDDED_TESTS_PASSED");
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
