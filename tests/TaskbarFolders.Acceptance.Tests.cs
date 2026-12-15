using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using TaskbarFolders.Data.Models;
using TaskbarFolders.Data.Services;
using TaskbarFolders.Launcher;
using TaskbarFolders.Launcher.Interop;
using TaskbarFolders.Panel;
using TaskbarFolders.Panel.UI;
using TaskbarFolders.Shell.Host;
using TaskbarFolders.Shell.Models;

namespace TaskbarFolders.Acceptance.Tests
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string testBase = Path.Combine(
                Path.GetTempPath(),
                "TaskbarFolders_TF11_Accept_" + Guid.NewGuid().ToString("N"));
            string rootDir = Path.Combine(testBase, "UserRoot");
            string configDir = Path.Combine(testBase, "AppConfig");
            string configPath = Path.Combine(configDir, "folders.json");
            string assetsDir = Path.Combine(testBase, "CustomAssets");
            string markerPath = Path.Combine(testBase, "launch_marker.txt");
            string hkcuTestRoot = @"Software\TaskbarFolders_TF11_Test_" + Guid.NewGuid().ToString("N");
            string hkcuTestRun = hkcuTestRoot + @"\Run";

            string repoRoot = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".."));
            string appIco = Path.Combine(repoRoot, "assets", "app.ico");
            string customPng = Path.Combine(assetsDir, "tool_icon.png");

            Application wpfApp = new Application();
            wpfApp.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            try
            {
                Directory.CreateDirectory(configDir);
                Directory.CreateDirectory(assetsDir);
                CreateSamplePng(customPng);

                string idWork = null;
                string idFun = null;

                // Phase 1: First startup (empty) -> create 3 folders -> change 2 icons -> add 3/2/5 apps -> launch & Explorer edits -> Explorer restart
                using (FolderCatalogService catalog = new FolderCatalogService(configPath, rootDir))
                using (TaskbarButtonBarHost barHost = new TaskbarButtonBarHost(wpfApp.Dispatcher))
                using (FolderPanelHost panelHost = new FolderPanelHost(new ShellShortcutLauncher()))
                {
                    catalog.CatalogChanged += delegate(object s, CatalogChangedEventArgs e)
                    {
                        wpfApp.Dispatcher.BeginInvoke(new Action(delegate
                        {
                            barHost.UpdateFolders(e.Folders);
                            if (panelHost.IsPanelVisible)
                            {
                                FolderSnapshot match = FindById(e.Folders, panelHost.ActiveFolderId);
                                if (match != null)
                                {
                                    panelHost.UpdateFolder(match);
                                }
                                else
                                {
                                    panelHost.Hide();
                                }
                            }
                        }));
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

                    // A. First launch empty state
                    catalog.Initialize();
                    barHost.Initialize();
                    barHost.UpdateFolders(catalog.GetFolders());
                    PumpDispatcher(wpfApp.Dispatcher);

                    Assert(Directory.Exists(rootDir), "Root folder should auto-create on first launch.");
                    Assert(File.Exists(configPath), "folders.json should auto-create on first launch.");
                    Assert(catalog.GetFolders().Count == 0, "Expected 0 initial folders.");
                    Assert(!barHost.IsBarVisible, "Taskbar bar should remain hidden in empty state.");
                    Console.WriteLine("[PASS] Scenario A: First-launch auto-creation & empty state");

                    // B. Create 3 folders, change 2 icons, populate 3 / 2 / 5 apps
                    FolderManagementService folderMgr = new FolderManagementService(catalog);
                    AppItemManagementService itemMgr = new AppItemManagementService(catalog, ShortcutResolver.CreateShortcutFile);

                    Assert(folderMgr.CreateFolder("工作").Success, "Create 工作 failed.");
                    Assert(folderMgr.CreateFolder("工具").Success, "Create 工具 failed.");
                    Assert(folderMgr.CreateFolder("娱乐").Success, "Create 娱乐 failed.");

                    IList<FolderSnapshot> created = catalog.GetFolders();
                    Assert(created.Count == 3, "Expected 3 created folders.");
                    FolderSnapshot fWork = FindByName(created, "工作");
                    FolderSnapshot fTool = FindByName(created, "工具");
                    FolderSnapshot fFun = FindByName(created, "娱乐");
                    idWork = fWork.Id;
                    idFun = fFun.Id;

                    if (File.Exists(appIco))
                    {
                        Assert(folderMgr.ChangeFolderIcon(fWork.Id, appIco).Success, "Change icon 1 (.ico) failed.");
                    }
                    Assert(folderMgr.ChangeFolderIcon(fTool.Id, customPng).Success, "Change icon 2 (.png) failed.");

                    string workLaunchLnk = Path.Combine(assetsDir, "WriteMarker.lnk");
                    string cmdExe = Path.Combine(Environment.SystemDirectory, "cmd.exe");
                    CreateLnkWithArgs(
                        workLaunchLnk,
                        cmdExe,
                        "/c echo TF11_LAUNCH_OK>\"" + markerPath + "\"",
                        testBase,
                        cmdExe,
                        0,
                        7); // SW_SHOWMINNOACTIVE avoids flashing a console window during automated tests

                    string notepadExe = Path.Combine(Environment.SystemDirectory, "notepad.exe");
                    string urlFile1 = CreateUrlFile(assetsDir, "Docs.url", "https://example.com");
                    string urlFile2 = CreateUrlFile(assetsDir, "Portal.url", "https://example.org");
                    string urlFile3 = CreateUrlFile(assetsDir, "Media.url", "https://example.net");

                    Assert(itemMgr.AddShortcutFiles(fWork.Id, new string[] { workLaunchLnk, urlFile1, notepadExe }).Success,
                        "Adding 3 apps to 工作 failed.");
                    Assert(itemMgr.AddShortcutFiles(fTool.Id, new string[] { urlFile2, notepadExe }).Success,
                        "Adding 2 apps to 工具 failed.");
                    Assert(itemMgr.AddShortcutFiles(fFun.Id, new string[] { urlFile1, urlFile2, urlFile3, notepadExe, cmdExe }).Success,
                        "Adding 5 apps to 娱乐 failed.");

                    PumpDispatcher(wpfApp.Dispatcher);
                    Assert(barHost.ButtonCount == 3 && barHost.IsBarVisible, "Expected 3 visible buttons on bar.");

                    // C. Click each button one-by-one, inspect popup panel & launch real shortcut
                    Assert(barHost.TriggerButtonClickForTest(fWork.Id), "Click 工作 failed.");
                    PumpDispatcher(wpfApp.Dispatcher);
                    FolderPopupWindow popup = panelHost.PopupWindowForTest;
                    Assert(panelHost.IsPanelVisible && popup != null && popup.RenderedItemCount == 3,
                        "Expected 3 items when opening 工作.");
                    IntPtr panelHwnd1 = popup.WindowHandle;

                    Assert(barHost.TriggerButtonClickForTest(fTool.Id), "Click 工具 failed.");
                    PumpDispatcher(wpfApp.Dispatcher);
                    Assert(panelHost.IsPanelVisible && popup.RenderedItemCount == 2,
                        string.Format("Expected 2 items when opening 工具 (visible={0}, count={1}).",
                            panelHost.IsPanelVisible,
                            popup.RenderedItemCount));
                    Assert(popup.WindowHandle == panelHwnd1, "Popup must reuse single window instance.");

                    Assert(barHost.TriggerButtonClickForTest(fFun.Id), "Click 娱乐 failed.");
                    PumpDispatcher(wpfApp.Dispatcher);
                    Assert(panelHost.IsPanelVisible && popup.RenderedItemCount == 5,
                        "Expected 5 items when opening 娱乐.");

                    // Switch back to 工作 and launch WriteMarker (real ShellExecuteEx -> cmd.exe creates markerPath)
                    Assert(barHost.TriggerButtonClickForTest(fWork.Id), "Switch back to 工作 failed.");
                    PumpDispatcher(wpfApp.Dispatcher);
                    IList<AppShortcutItem> workItems = FindByName(catalog.GetFolders(), "工作").Items;
                    int markerIdx = FindItemIndex(workItems, "WriteMarker");
                    Assert(markerIdx >= 0, "Expected WriteMarker item inside 工作.");
                    Assert(popup.SimulateItemClickForTest(markerIdx), "Failed to launch WriteMarker.");
                    PumpDispatcher(wpfApp.Dispatcher);
                    Assert(!panelHost.IsPanelVisible, "Panel must collapse after launching shortcut.");
                    WaitUntil(delegate { return File.Exists(markerPath); }, 4000,
                        "Expected cmd.exe launched from .lnk to write marker file.");
                    Assert(File.ReadAllText(markerPath).IndexOf("TF11_LAUNCH_OK", StringComparison.Ordinal) >= 0,
                        "Unexpected marker content.");
                    Thread.Sleep(150);
                    PumpDispatcher(wpfApp.Dispatcher);
                    Console.WriteLine("[PASS] Scenario B & C: 3 folders, 2 custom icons, 3/2/5 apps, popup switch & real launch");

                    // D. Simulate Explorer rename folder, delete shortcut, delete folder -> FileSystemWatcher sync
                    string funOldDir = Path.Combine(rootDir, "娱乐");
                    string funNewDir = Path.Combine(rootDir, "影音娱乐");
                    Directory.Move(funOldDir, funNewDir);

                    WaitUntil(delegate
                    {
                        PumpDispatcher(wpfApp.Dispatcher);
                        return FindByName(catalog.GetFolders(), "影音娱乐") != null;
                    }, 3000, "Explorer folder rename did not sync within 3s.");

                    FolderSnapshot syncedRenamed = FindByName(catalog.GetFolders(), "影音娱乐");
                    Assert(string.Equals(syncedRenamed.Id, idFun, StringComparison.OrdinalIgnoreCase),
                        "Renamed folder should retain original config Id.");

                    string oneShortcut = syncedRenamed.Items[0].FullPath;
                    File.Delete(oneShortcut);
                    WaitUntil(delegate
                    {
                        PumpDispatcher(wpfApp.Dispatcher);
                        FolderSnapshot cur = FindById(catalog.GetFolders(), idFun);
                        return cur != null && cur.Items.Count == 4;
                    }, 3000, "Explorer shortcut delete did not sync within 3s.");

                    Directory.Delete(Path.Combine(rootDir, "工具"), true);
                    WaitUntil(delegate
                    {
                        PumpDispatcher(wpfApp.Dispatcher);
                        return catalog.GetFolders().Count == 2 && barHost.ButtonCount == 2;
                    }, 3000, "Explorer folder delete did not sync within 3s.");
                    Console.WriteLine("[PASS] Scenario D: Explorer rename/delete FileSystemWatcher sync");

                    // E1. Explorer restart rebuild + theme + autostart settings persistence
                    barHost.RebuildAfterExplorerRestart();
                    PumpDispatcher(wpfApp.Dispatcher);
                    Assert(barHost.RebuildCount == 1 && barHost.ButtonCount == 2 && barHost.IsBarVisible,
                        "Explorer restart should rebuild bar cleanly with 2 buttons.");

                    AppSettings customSettings = new AppSettings();
                    customSettings.ThemeMode = ThemeMode.Light;
                    customSettings.PanelMaxHeight = 520.0;
                    customSettings.EnableAnimation = false;
                    customSettings.EnableAcrylic = false;
                    catalog.UpdateSettings(customSettings);

                    StartupRegistrationService startupSvc = new StartupRegistrationService(
                        hkcuTestRun,
                        "TaskbarFolders",
                        @"C:\Portable\TaskbarFolders.exe");
                    startupSvc.SetEnabled(true);
                    Assert(startupSvc.IsEnabled(), "Autostart check failed.");
                }

                // Phase 2: Full app restart check (fresh instances loading same folders.json & rootDir)
                using (FolderCatalogService restartedCatalog = new FolderCatalogService(configPath, rootDir))
                using (TaskbarButtonBarHost restartedBar = new TaskbarButtonBarHost(wpfApp.Dispatcher))
                {
                    restartedCatalog.Initialize();
                    restartedBar.Initialize();
                    restartedBar.UpdateFolders(restartedCatalog.GetFolders());
                    PumpDispatcher(wpfApp.Dispatcher);

                    IList<FolderSnapshot> loaded = restartedCatalog.GetFolders();
                    Assert(loaded.Count == 2, "Expected 2 persisted folders after restart.");
                    FolderSnapshot rwWork = FindById(loaded, idWork);
                    FolderSnapshot rwFun = FindById(loaded, idFun);
                    Assert(rwWork != null && rwWork.FolderName == "工作" && rwWork.Items.Count == 3,
                        "Work folder state not preserved on restart.");
                    if (File.Exists(appIco))
                    {
                        Assert(string.Equals(rwWork.IconPath, appIco, StringComparison.OrdinalIgnoreCase),
                            "Custom folder icon did not persist across restart.");
                    }
                    Assert(rwFun != null && rwFun.FolderName == "影音娱乐" && rwFun.Items.Count == 4,
                        "Renamed folder state not preserved on restart.");

                    AppSettings loadedSettings = restartedCatalog.GetSettings();
                    Assert(loadedSettings.ThemeMode == ThemeMode.Light &&
                           Math.Abs(loadedSettings.PanelMaxHeight - 520.0) < 0.1 &&
                           !loadedSettings.EnableAnimation &&
                           !loadedSettings.EnableAcrylic,
                        "Settings did not persist across restart.");

                    Assert(restartedBar.ButtonCount == 2 && restartedBar.IsBarVisible,
                        "Restarted taskbar bar should show 2 folder buttons.");

                    StartupRegistrationService checkStartup = new StartupRegistrationService(
                        hkcuTestRun,
                        "TaskbarFolders",
                        @"C:\Portable\TaskbarFolders.exe");
                    Assert(checkStartup.IsEnabled(), "HKCU autostart should remain registered across restart.");
                    checkStartup.SetEnabled(false);
                }

                Console.WriteLine("[PASS] Scenario E: Explorer restart, app restart & autostart persistence");
                Console.WriteLine("ALL_TF11_ACCEPTANCE_TESTS_PASSED");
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
                    // Ignore registry cleanup failure.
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
                    // Ignore temp dir cleanup failure.
                }
            }
        }

        private static void CreateLnkWithArgs(
            string lnkPath,
            string targetExe,
            string arguments,
            string workDir,
            string iconPath,
            int iconIndex,
            int showCmd)
        {
            ShellLinkInterop.IShellLinkW link = (ShellLinkInterop.IShellLinkW)new ShellLinkInterop.ShellLink();
            IPersistFile pf = (IPersistFile)link;
            try
            {
                link.SetPath(targetExe);
                link.SetArguments(arguments ?? string.Empty);
                link.SetWorkingDirectory(workDir ?? string.Empty);
                link.SetShowCmd(showCmd);
                if (!string.IsNullOrEmpty(iconPath))
                {
                    link.SetIconLocation(iconPath, iconIndex);
                }
                pf.Save(lnkPath, true);
            }
            finally
            {
                Marshal.ReleaseComObject(pf);
                Marshal.ReleaseComObject(link);
            }
        }

        private static string CreateUrlFile(string dir, string fileName, string url)
        {
            string p = Path.Combine(dir, fileName);
            File.WriteAllText(p, "[InternetShortcut]\r\nURL=" + url + "\r\n");
            return p;
        }

        private static void CreateSamplePng(string path)
        {
            using (Bitmap bmp = new Bitmap(48, 48))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.SteelBlue);
                g.FillEllipse(Brushes.White, 10, 10, 28, 28);
                bmp.Save(path, ImageFormat.Png);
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
            return null;
        }

        private static FolderSnapshot FindById(IList<FolderSnapshot> folders, string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return null;
            }
            for (int i = 0; i < folders.Count; i++)
            {
                if (string.Equals(folders[i].Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return folders[i];
                }
            }
            return null;
        }

        private static int FindItemIndex(IList<AppShortcutItem> items, string displayName)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (string.Equals(items[i].DisplayName, displayName, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
            return -1;
        }

        private static void WaitUntil(Func<bool> predicate, int timeoutMs, string failMessage)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (predicate())
                {
                    return;
                }
                Thread.Sleep(40);
            }
            if (!predicate())
            {
                throw new TimeoutException(failMessage);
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

        private static void Assert(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }
    }
}
