using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using TaskbarFolders.Data.Models;
using TaskbarFolders.Data.Services;
using TaskbarFolders.Shell.Host;

namespace TaskbarFolders.Management.Tests
{
    internal sealed class TempDirectDirectoryDeleter : IDirectoryDeleter
    {
        public FolderOperationResult DeleteDirectory(string fullPath)
        {
            if (Directory.Exists(fullPath))
            {
                Directory.Delete(fullPath, true);
            }
            return FolderOperationResult.Ok(null);
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string repoRoot = args != null && args.Length > 0
                ? args[0]
                : AppDomain.CurrentDomain.BaseDirectory;
            string appIcoPath = Path.Combine(repoRoot, @"assets\app.ico");

            string testBase = Path.Combine(
                Path.GetTempPath(),
                "TaskbarFolders_TF06_Test_" + Guid.NewGuid().ToString("N"));
            string rootDir = Path.Combine(testBase, "Root");
            string configDir = Path.Combine(testBase, "Config");
            string configPath = Path.Combine(configDir, "folders.json");

            Application wpfApp = new Application();
            wpfApp.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            try
            {
                Directory.CreateDirectory(configDir);
                Directory.CreateDirectory(rootDir);

                RunTest("1. End-to-end Create -> ChangeIcon -> Rename -> Restart -> Delete Confirm/Approve", delegate
                {
                    string createdId;
                    using (FolderCatalogService catalog = new FolderCatalogService(configPath, rootDir))
                    using (TaskbarButtonBarHost barHost = new TaskbarButtonBarHost(wpfApp.Dispatcher))
                    {
                        FolderManagementService mgr = new FolderManagementService(catalog, new TempDirectDirectoryDeleter());
                        catalog.CatalogChanged += delegate(object s, CatalogChangedEventArgs e)
                        {
                            barHost.UpdateFolders(e.Folders);
                        };

                        catalog.Initialize();
                        barHost.Initialize();
                        barHost.UpdateFolders(catalog.GetFolders());
                        PumpDispatcher(wpfApp.Dispatcher);

                        // Create
                        FolderOperationResult createRes = mgr.CreateFolder("开发工具");
                        Assert(createRes.Success && createRes.Folder != null, "CreateFolder failed: " + createRes.ErrorMessage);
                        createdId = createRes.Folder.Id;
                        Assert(Directory.Exists(Path.Combine(rootDir, "开发工具")), "Created directory missing on disk.");
                        PumpDispatcher(wpfApp.Dispatcher);
                        Assert(barHost.ButtonCount == 1 && barHost.IsBarVisible, "Taskbar button bar did not show created folder.");

                        IList<string> headers = barHost.GetButtonContextMenuHeadersForTest(createdId);
                        Assert(headers.Contains("新建文件夹") &&
                               headers.Contains("重命名") &&
                               headers.Contains("更换图标") &&
                               headers.Contains("打开文件夹") &&
                               headers.Contains("从任务栏移除") &&
                               headers.Contains("删除文件夹..."),
                            "Button context menu missing TF-06 management items.");

                        // Change Icon
                        if (File.Exists(appIcoPath))
                        {
                            FolderOperationResult iconRes = mgr.ChangeFolderIcon(createdId, appIcoPath);
                            Assert(iconRes.Success && iconRes.Folder.IconPath == appIcoPath,
                                "ChangeFolderIcon failed: " + iconRes.ErrorMessage);
                        }

                        // Rename
                        FolderOperationResult renameRes = mgr.RenameFolder(createdId, "研发工具");
                        Assert(renameRes.Success && renameRes.Folder != null, "RenameFolder failed: " + renameRes.ErrorMessage);
                        Assert(renameRes.Folder.Id == createdId, "Id changed across rename.");
                        Assert(renameRes.Folder.FolderName == "研发工具", "FolderName did not update.");
                        if (File.Exists(appIcoPath))
                        {
                            Assert(renameRes.Folder.IconPath == appIcoPath, "IconPath lost across rename.");
                        }
                        Assert(!Directory.Exists(Path.Combine(rootDir, "开发工具")) &&
                               Directory.Exists(Path.Combine(rootDir, "研发工具")),
                            "Disk directory rename did not happen.");

                        PumpDispatcher(wpfApp.Dispatcher);
                        double w;
                        string tooltip;
                        bool hasIcon;
                        Assert(barHost.TryGetButtonMetrics(createdId, out w, out tooltip, out hasIcon), "Metrics lookup failed.");
                        Assert(tooltip == "研发工具" && hasIcon, "Button tooltip/icon did not refresh after rename.");
                    }

                    // Restart persistence check + Delete confirmation cancel & approve
                    using (FolderCatalogService catalog2 = new FolderCatalogService(configPath, rootDir))
                    using (TaskbarButtonBarHost barHost2 = new TaskbarButtonBarHost(wpfApp.Dispatcher))
                    {
                        FolderManagementService mgr2 = new FolderManagementService(catalog2, new TempDirectDirectoryDeleter());
                        catalog2.CatalogChanged += delegate(object s, CatalogChangedEventArgs e)
                        {
                            barHost2.UpdateFolders(e.Folders);
                        };
                        catalog2.Initialize();
                        barHost2.Initialize();
                        barHost2.UpdateFolders(catalog2.GetFolders());
                        PumpDispatcher(wpfApp.Dispatcher);

                        IList<FolderSnapshot> reloaded = catalog2.GetFolders();
                        Assert(reloaded.Count == 1 && reloaded[0].FolderName == "研发工具",
                            "Renamed folder did not persist across restart.");
                        if (File.Exists(appIcoPath))
                        {
                            Assert(reloaded[0].IconPath == appIcoPath, "IconPath did not persist across restart.");
                        }

                        // Cancel confirmation -> must NOT delete
                        bool confirmCalled = false;
                        FolderOperationResult cancelRes = mgr2.DeleteFolder(reloaded[0].Id, delegate
                        {
                            confirmCalled = true;
                            return false;
                        });
                        Assert(confirmCalled && cancelRes.Cancelled && !cancelRes.Success,
                            "Declined delete confirmation should return Cancelled.");
                        Assert(Directory.Exists(Path.Combine(rootDir, "研发工具")),
                            "Folder must NOT be deleted when confirmation is declined.");
                        Assert(catalog2.GetFolders().Count == 1, "Config entry must remain when confirmation is declined.");

                        // Approve confirmation -> deletes disk + config + button bar
                        FolderOperationResult delRes = mgr2.DeleteFolder(reloaded[0].Id, delegate { return true; });
                        Assert(delRes.Success, "Approved DeleteFolder failed: " + delRes.ErrorMessage);
                        PumpDispatcher(wpfApp.Dispatcher);
                        Assert(!Directory.Exists(Path.Combine(rootDir, "研发工具")), "Folder still exists after approved delete.");
                        Assert(catalog2.GetFolders().Count == 0 && barHost2.ButtonCount == 0 && !barHost2.IsBarVisible,
                            "Config or button bar did not clear after delete.");
                    }

                    // Final restart check after delete
                    using (FolderCatalogService catalog3 = new FolderCatalogService(configPath, rootDir))
                    {
                        catalog3.Initialize();
                        Assert(catalog3.GetFolders().Count == 0, "Deleted folder reappeared after restart.");
                    }
                });

                RunTest("2. Validation rejects empty, illegal chars, reserved names, duplicates, and bad icon files", delegate
                {
                    using (FolderCatalogService catalog = new FolderCatalogService(configPath, rootDir))
                    {
                        catalog.Initialize();
                        FolderManagementService mgr = new FolderManagementService(catalog, new TempDirectDirectoryDeleter());

                        AssertFail(mgr.CreateFolder(""), "empty name");
                        AssertFail(mgr.CreateFolder("   "), "whitespace name");
                        AssertFail(mgr.CreateFolder("."), "dot");
                        AssertFail(mgr.CreateFolder(".."), "double dot");
                        AssertFail(mgr.CreateFolder("end."), "trailing dot");
                        AssertFail(mgr.CreateFolder("a:b"), "colon");
                        AssertFail(mgr.CreateFolder("a/b"), "slash");
                        AssertFail(mgr.CreateFolder("x*y"), "asterisk");
                        AssertFail(mgr.CreateFolder("CON"), "reserved CON");

                        FolderOperationResult okA = mgr.CreateFolder("工作");
                        FolderOperationResult okB = mgr.CreateFolder("娱乐");
                        Assert(okA.Success && okB.Success, "Valid folders failed to create.");

                        AssertFail(mgr.CreateFolder("工作"), "duplicate create");
                        AssertFail(mgr.CreateFolder("WORK".Replace("WORK", "工作")), "duplicate create 2");
                        AssertFail(mgr.RenameFolder(okA.Folder.Id, "娱乐"), "duplicate rename");
                        AssertFail(mgr.RenameFolder(okA.Folder.Id, "bad|name"), "illegal rename");
                        AssertFail(mgr.ChangeFolderIcon(okA.Folder.Id, @"C:\nonexistent\icon.png"), "missing icon");

                        string txtFile = Path.Combine(testBase, "not_icon.txt");
                        File.WriteAllText(txtFile, "text");
                        AssertFail(mgr.ChangeFolderIcon(okA.Folder.Id, txtFile), "unsupported .txt icon");
                    }
                });

                RunTest("3. Occupied/locked directory fails cleanly with visible error on Rename and real RecycleBin Delete", delegate
                {
                    using (FolderCatalogService catalog = new FolderCatalogService(configPath, rootDir))
                    {
                        catalog.Initialize();
                        FolderManagementService realMgr = new FolderManagementService(catalog);

                        FolderOperationResult occRes = realMgr.CreateFolder("占用测试");
                        Assert(occRes.Success, "Failed to create 占用测试.");
                        string lockFilePath = Path.Combine(occRes.Folder.FullPath, "locked.dat");

                        using (FileStream lockStream = new FileStream(lockFilePath, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                        {
                            lockStream.WriteByte(42);
                            lockStream.Flush();

                            FolderOperationResult renameFail = realMgr.RenameFolder(occRes.Folder.Id, "新名字");
                            Assert(!renameFail.Success && !string.IsNullOrEmpty(renameFail.ErrorMessage),
                                "Expected RenameFolder to fail cleanly while folder is locked.");
                            Assert(Directory.Exists(occRes.Folder.FullPath), "Original folder vanished on failed rename.");

                            FolderOperationResult deleteFail = realMgr.DeleteFolder(occRes.Folder.Id, delegate { return true; });
                            Assert(!deleteFail.Success && !deleteFail.Cancelled && !string.IsNullOrEmpty(deleteFail.ErrorMessage),
                                "Expected real RecycleBin DeleteFolder to fail cleanly while folder is locked.");
                            Assert(Directory.Exists(occRes.Folder.FullPath), "Locked folder should still exist on disk.");
                            Assert(FindByName(catalog.GetFolders(), "占用测试") != null,
                                "Config entry must remain when disk deletion fails.");
                            Console.WriteLine("    Occupied rename error: " + renameFail.ErrorMessage);
                            Console.WriteLine("    Occupied delete error: " + deleteFail.ErrorMessage);
                        }
                    }
                });

                Console.WriteLine();
                Console.WriteLine("ALL TF-06 FOLDER MANAGEMENT TESTS PASSED.");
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

        private static FolderSnapshot FindByName(IList<FolderSnapshot> list, string name)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].FolderName, name, StringComparison.OrdinalIgnoreCase))
                {
                    return list[i];
                }
            }
            return null;
        }

        private static void AssertFail(FolderOperationResult res, string caseLabel)
        {
            Assert(!res.Success && !string.IsNullOrEmpty(res.ErrorMessage),
                "Expected failure with Chinese error message for " + caseLabel);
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
