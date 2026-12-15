using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using TaskbarFolders.Data.Models;
using TaskbarFolders.Data.Services;
using TaskbarFolders.Launcher;
using TaskbarFolders.Launcher.Models;
using TaskbarFolders.Panel;
using TaskbarFolders.Panel.Models;
using TaskbarFolders.Panel.UI;
using TaskbarFolders.Shell.Host;
using TaskbarFolders.Shell.Models;

namespace TaskbarFolders.AppItems.Tests
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string testBase = Path.Combine(
                Path.GetTempPath(),
                "TaskbarFolders_TF07_Test_" + Guid.NewGuid().ToString("N"));
            string rootDir = Path.Combine(testBase, "Root");
            string configDir = Path.Combine(testBase, "Config");
            string configPath = Path.Combine(configDir, "folders.json");
            string startMenuSim = Path.Combine(testBase, "StartMenuSim");
            string desktopSim = Path.Combine(testBase, "DesktopSim");

            Application wpfApp = new Application();
            wpfApp.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            try
            {
                Directory.CreateDirectory(configDir);
                Directory.CreateDirectory(rootDir);
                Directory.CreateDirectory(startMenuSim);
                Directory.CreateDirectory(desktopSim);

                string notepadExe = @"C:\Windows\notepad.exe";
                string desktopLnk = Path.Combine(desktopSim, "桌面记事本.lnk");
                Assert(ShortcutResolver.CreateShortcutFile(desktopLnk, notepadExe), "Failed to create DesktopSim .lnk");

                string startMenuLnk = Path.Combine(startMenuSim, "系统计算器.lnk");
                Assert(ShortcutResolver.CreateShortcutFile(startMenuLnk, @"C:\Windows\System32\calc.exe"), "Failed to create StartMenuSim .lnk");

                string urlFile = Path.Combine(desktopSim, "官方指南.url");
                File.WriteAllText(urlFile, "[InternetShortcut]\r\nURL=https://example.com\r\n", Encoding.UTF8);

                string folderId;

                using (FolderCatalogService catalog = new FolderCatalogService(configPath, rootDir))
                using (TaskbarButtonBarHost barHost = new TaskbarButtonBarHost(wpfApp.Dispatcher))
                using (FolderPanelHost panelHost = new FolderPanelHost(new ShellShortcutLauncher()))
                {
                    FolderManagementService folderMgr = new FolderManagementService(catalog);
                    AppItemManagementService itemMgr = new AppItemManagementService(catalog, ShortcutResolver.CreateShortcutFile);

                    catalog.CatalogChanged += delegate(object s, CatalogChangedEventArgs e)
                    {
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
                        barHost.UpdateFolders(e.Folders);
                    };
                    barHost.FolderButtonClicked += delegate(object s, FolderButtonClickedEventArgs e)
                    {
                        panelHost.ToggleFolder(e.Folder, e.Anchor);
                        barHost.SetActiveFolder(panelHost.ActiveFolderId);
                    };
                    barHost.ExternalFilesDropped += delegate(object s, FolderFilesDroppedEventArgs e)
                    {
                        itemMgr.AddShortcutFiles(e.FolderId, e.FilePaths);
                    };
                    panelHost.ExternalFilesDropped += delegate(object s, ExternalFilesDroppedEventArgs e)
                    {
                        itemMgr.AddShortcutFiles(e.FolderId, e.FilePaths);
                    };
                    panelHost.ItemsReorderedRequested += delegate(object s, ItemsReorderedEventArgs e)
                    {
                        itemMgr.ReorderItems(e.FolderId, e.OrderedFileNames);
                    };
                    panelHost.RemoveItemRequested += delegate(object s, AppShortcutItem item)
                    {
                        itemMgr.RemoveItem(panelHost.ActiveFolderId, item.FileName);
                    };

                    catalog.Initialize();
                    barHost.Initialize();

                    FolderOperationResult createFolderRes = folderMgr.CreateFolder("工作应用");
                    Assert(createFolderRes.Success, "Failed to create folder: " + createFolderRes.ErrorMessage);
                    folderId = createFolderRes.Folder.Id;
                    barHost.UpdateFolders(catalog.GetFolders());
                    PumpDispatcher(wpfApp.Dispatcher);

                    Assert(barHost.TriggerButtonClickForTest(folderId), "Failed to open panel.");
                    PumpDispatcher(wpfApp.Dispatcher);
                    FolderPopupWindow popup = panelHost.PopupWindowForTest;
                    Assert(popup.HasAddAppButtonForTest, "'+ 添加应用' button should be visible in panel footer.");

                    RunTest("1. Drop .lnk/.url/.exe onto panel and bar button copies without moving originals", delegate
                    {
                        Stopwatch sw = Stopwatch.StartNew();
                        Assert(popup.SimulateExternalFileDropForTest(new string[] { desktopLnk }), "Panel file drop failed.");
                        PumpDispatcher(wpfApp.Dispatcher);
                        sw.Stop();
                        Assert(sw.ElapsedMilliseconds <= 1000, "Dropped .lnk did not appear within 1s.");
                        Assert(File.Exists(desktopLnk), "Original desktop .lnk MUST NOT be moved!");
                        Assert(File.Exists(Path.Combine(createFolderRes.Folder.FullPath, "桌面记事本.lnk")),
                            "Copied .lnk missing in folder.");

                        // Drop .url onto taskbar folder button
                        Assert(barHost.TriggerExternalFileDropForTest(folderId, new string[] { urlFile }),
                            "Bar button file drop failed.");
                        PumpDispatcher(wpfApp.Dispatcher);
                        Assert(File.Exists(urlFile), "Original .url MUST NOT be moved!");

                        // Add .exe and second .lnk via AppItemManagementService (simulating '+ 添加应用' dialog output)
                        ItemOperationResult addRes = itemMgr.AddShortcutFiles(folderId, new string[] { startMenuLnk, notepadExe });
                        Assert(addRes.Success && addRes.AffectedCount == 2, "AddShortcutFiles failed: " + addRes.ErrorMessage);
                        PumpDispatcher(wpfApp.Dispatcher);

                        Assert(File.Exists(startMenuLnk), "Original Start Menu .lnk MUST NOT be moved!");
                        Assert(File.Exists(notepadExe), "Original notepad.exe MUST NOT be moved!");
                        Assert(File.Exists(Path.Combine(createFolderRes.Folder.FullPath, "notepad.lnk")),
                            "Adding .exe should create a .lnk shortcut inside folder.");
                        Assert(popup.RenderedItemCount == 4, "Expected 4 apps in panel, got " + popup.RenderedItemCount);
                    });

                    RunTest("2. In-panel drag-reorder updates UI and itemsOrder immediately", delegate
                    {
                        IList<string> before = popup.GetRenderedDisplayNamesForTest();
                        IList<AppShortcutItem> currentItems = catalog.GetFolders()[0].Items;
                        string lastFileName = currentItems[currentItems.Count - 1].FileName;
                        string lastDisplayName = currentItems[currentItems.Count - 1].DisplayName;

                        Assert(popup.SimulateItemReorderForTest(lastFileName, 0), "SimulateItemReorderForTest failed.");
                        PumpDispatcher(wpfApp.Dispatcher);

                        IList<string> after = popup.GetRenderedDisplayNamesForTest();
                        Assert(after.Count == before.Count && after[0] == lastDisplayName,
                            "Moved item should now appear first in panel.");
                    });

                    RunTest("3. Rename app inside panel updates display name, disk shortcut, and itemsOrder slot", delegate
                    {
                        IList<AppShortcutItem> items = catalog.GetFolders()[0].Items;
                        string targetFile = items[0].FileName;
                        string expectedExt = Path.GetExtension(targetFile);

                        ItemOperationResult renameRes = itemMgr.RenameItem(folderId, targetFile, "我的常用工具");
                        Assert(renameRes.Success, "RenameItem failed: " + renameRes.ErrorMessage);
                        PumpDispatcher(wpfApp.Dispatcher);

                        IList<string> names = popup.GetRenderedDisplayNamesForTest();
                        Assert(names[0] == "我的常用工具", "Panel display name did not update synchronously.");
                        Assert(!File.Exists(Path.Combine(createFolderRes.Folder.FullPath, targetFile)),
                            "Old shortcut filename still exists after rename.");
                        Assert(File.Exists(Path.Combine(createFolderRes.Folder.FullPath, "我的常用工具" + expectedExt)),
                            "Renamed shortcut file missing on disk.");

                        // Invalid & duplicate rename rejection
                        ItemOperationResult badRes = itemMgr.RenameItem(folderId, "我的常用工具" + expectedExt, "bad:name");
                        Assert(!badRes.Success && !string.IsNullOrEmpty(badRes.ErrorMessage), "Invalid app name should fail.");
                    });
                }

                // Restart persistence verification + context menu remove check
                RunTest("4. Restart preserves itemsOrder & renamed app; context menu remove leaves originals intact", delegate
                {
                    using (FolderCatalogService catalog2 = new FolderCatalogService(configPath, rootDir))
                    using (TaskbarButtonBarHost barHost2 = new TaskbarButtonBarHost(wpfApp.Dispatcher))
                    using (FolderPanelHost panelHost2 = new FolderPanelHost(new ShellShortcutLauncher()))
                    {
                        AppItemManagementService itemMgr2 = new AppItemManagementService(catalog2, ShortcutResolver.CreateShortcutFile);
                        catalog2.CatalogChanged += delegate(object s, CatalogChangedEventArgs e)
                        {
                            if (panelHost2.IsPanelVisible && e.Folders.Count > 0)
                            {
                                panelHost2.UpdateFolder(e.Folders[0]);
                            }
                        };
                        barHost2.FolderButtonClicked += delegate(object s, FolderButtonClickedEventArgs e)
                        {
                            panelHost2.ToggleFolder(e.Folder, e.Anchor);
                        };
                        panelHost2.RemoveItemRequested += delegate(object s, AppShortcutItem item)
                        {
                            itemMgr2.RemoveItem(panelHost2.ActiveFolderId, item.FileName);
                        };

                        catalog2.Initialize();
                        barHost2.Initialize();
                        barHost2.UpdateFolders(catalog2.GetFolders());
                        PumpDispatcher(wpfApp.Dispatcher);

                        IList<FolderSnapshot> reloaded = catalog2.GetFolders();
                        Assert(reloaded.Count == 1 && reloaded[0].Items.Count == 4, "Expected 4 persisted items after restart.");
                        Assert(reloaded[0].Items[0].DisplayName == "我的常用工具",
                            "Reordered & renamed item did not persist at index 0 after restart.");

                        Assert(barHost2.TriggerButtonClickForTest(folderId), "Failed to open panel after restart.");
                        PumpDispatcher(wpfApp.Dispatcher);

                        FolderPopupWindow popup2 = panelHost2.PopupWindowForTest;
                        IList<string> menuHeaders = popup2.GetTileContextMenuHeadersForTest(0);
                        Assert(menuHeaders.Contains("打开所在位置") &&
                               menuHeaders.Contains("以管理员身份运行") &&
                               menuHeaders.Contains("重命名") &&
                               menuHeaders.Contains("从文件夹移除"),
                            "Tile context menu missing TF-07 items.");

                        // Remove item 1 (系统计算器 or 桌面记事本) via context menu
                        string removedFileName = reloaded[0].Items[1].FileName;
                        Assert(popup2.SimulateContextMenuActionForTest(1, "从文件夹移除"),
                            "Context menu remove failed.");
                        PumpDispatcher(wpfApp.Dispatcher);

                        Assert(popup2.RenderedItemCount == 3, "Expected 3 items after removal.");
                        Assert(!File.Exists(Path.Combine(reloaded[0].FullPath, removedFileName)),
                            "Removed shortcut file still present in folder.");
                        Assert(File.Exists(desktopLnk) && File.Exists(startMenuLnk) && File.Exists(notepadExe),
                            "Original Desktop/Start Menu shortcuts or target exe MUST remain untouched!");
                    }
                });

                Console.WriteLine();
                Console.WriteLine("ALL TF-07 APP MANAGEMENT TESTS PASSED.");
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

        private static FolderSnapshot FindById(IList<FolderSnapshot> list, string id)
        {
            if (list == null || string.IsNullOrEmpty(id))
            {
                return null;
            }
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return list[i];
                }
            }
            return null;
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
