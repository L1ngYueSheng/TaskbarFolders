using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using TaskbarFolders.Data.Models;
using TaskbarFolders.Data.Services;
using TaskbarFolders.Panel;
using TaskbarFolders.Shell.Host;
using TaskbarFolders.Shell.Interop;
using TaskbarFolders.Shell.Models;

namespace TaskbarFolders.Shell.Tests
{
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
                "TaskbarFolders_TF03_Test_" + Guid.NewGuid().ToString("N"));
            string rootDir = Path.Combine(testBase, "Root");
            string configDir = Path.Combine(testBase, "Config");
            string configPath = Path.Combine(configDir, "folders.json");

            Application wpfApp = new Application();
            wpfApp.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            try
            {
                Directory.CreateDirectory(configDir);
                Directory.CreateDirectory(rootDir);

                string dirWork = Path.Combine(rootDir, "工作");
                string dirTools = Path.Combine(rootDir, "工具");
                string dirFun = Path.Combine(rootDir, "娱乐");
                string dirDocs = Path.Combine(rootDir, "文档");
                Directory.CreateDirectory(dirWork);
                Directory.CreateDirectory(dirTools);
                Directory.CreateDirectory(dirFun);
                Directory.CreateDirectory(dirDocs);

                // Put dummy shortcuts inside folders so Panel stub receives real items.
                File.WriteAllText(Path.Combine(dirWork, "编辑器.lnk"), "work");
                File.WriteAllText(Path.Combine(dirFun, "音乐.url"), "[InternetShortcut]\r\nURL=https://example.com\r\n");

                using (FolderCatalogService catalog = new FolderCatalogService(configPath, rootDir))
                {
                    catalog.Initialize();
                    IList<FolderSnapshot> initial = catalog.GetFolders();
                    Assert(initial.Count == 4, "Expected 4 initial folders.");

                    FolderSnapshot work = FindByName(initial, "工作");
                    FolderSnapshot tools = FindByName(initial, "工具");
                    FolderSnapshot fun = FindByName(initial, "娱乐");
                    FolderSnapshot docs = FindByName(initial, "文档");

                    // Set explicit order: 工作, 工具, 娱乐, 文档
                    catalog.ReorderFolders(new List<string> { work.Id, tools.Id, fun.Id, docs.Id });
                    if (File.Exists(appIcoPath))
                    {
                        catalog.UpdateFolderIcon(work.Id, appIcoPath);
                    }
                    catalog.UpdateFolderIcon(tools.Id, @"C:\Windows\System32\shell32.dll,3");
                    catalog.UpdateFolderIcon(fun.Id, @"C:\Windows\notepad.exe");
                    // docs keeps default folder icon (null)

                    using (TaskbarButtonBarHost barHost = new TaskbarButtonBarHost(wpfApp.Dispatcher))
                    using (FolderPanelHostStub panelHost = new FolderPanelHostStub())
                    {
                        WireHostToServices(catalog, barHost, panelHost);
                        barHost.Initialize();
                        barHost.UpdateFolders(catalog.GetFolders());
                        PumpDispatcher(wpfApp.Dispatcher);

                        RunTest("1. Four folders rendered on taskbar bar with icons, tooltips, compact width", delegate
                        {
                            Assert(barHost.IsBarVisible, "Bar should be visible when folders exist.");
                            Assert(barHost.ButtonCount == 4, "Expected 4 buttons, got " + barHost.ButtonCount);

                            IntPtr hwnd = barHost.BarWindowHandle;
                            Assert(hwnd != IntPtr.Zero, "Bar HWND should be non-zero.");
                            Assert(NativeMethods.IsWindow(hwnd), "Bar HWND must be a valid Win32 window.");
                            Assert(NativeMethods.IsWindowVisible(hwnd), "Bar HWND must be visible.");

                            TaskbarGeometry geo = TaskbarGeometryHelper.QueryTaskbarGeometry();
                            NativeMethods.RECT rcBar;
                            Assert(NativeMethods.GetWindowRect(hwnd, out rcBar), "GetWindowRect failed for bar.");
                            Assert(rcBar.Left >= geo.MonitorRectPx.Left - 1 && rcBar.Right <= geo.MonitorRectPx.Right + 1,
                                "Bar horizontal bounds outside monitor.");
                            Assert(rcBar.Top >= geo.MonitorRectPx.Top - 1 && rcBar.Bottom <= geo.MonitorRectPx.Bottom + 1,
                                "Bar vertical bounds outside monitor.");
                            Console.WriteLine(string.Format("    Bar HWND=0x{0:X}, Rect=({1},{2},{3},{4})",
                                hwnd.ToInt64(), rcBar.Left, rcBar.Top, rcBar.Right, rcBar.Bottom));

                            IList<string> displayedIds = barHost.GetDisplayedFolderIds();
                            Assert(displayedIds.Count == 4, "Expected 4 displayed IDs.");
                            Assert(displayedIds[0] == work.Id && displayedIds[1] == tools.Id &&
                                   displayedIds[2] == fun.Id && displayedIds[3] == docs.Id,
                                "Displayed button order did not match configured order.");

                            string[] expectedNames = new string[] { "工作", "工具", "娱乐", "文档" };
                            for (int i = 0; i < displayedIds.Count; i++)
                            {
                                double widthDip;
                                string tooltip;
                                bool hasIcon;
                                Assert(barHost.TryGetButtonMetrics(displayedIds[i], out widthDip, out tooltip, out hasIcon),
                                    "Missing button metrics for " + expectedNames[i]);
                                Assert(widthDip >= 32.0 && widthDip <= 40.0,
                                    "Button width out of compact 32-40px range: " + widthDip);
                                Assert(tooltip == expectedNames[i],
                                    "Tooltip mismatch: expected '" + expectedNames[i] + "', got '" + tooltip + "'");
                                Assert(hasIcon, "Button icon missing for " + expectedNames[i]);
                            }
                        });

                        RunTest("2. Click triggers matching folder panel anchor and switches cleanly", delegate
                        {
                            Assert(barHost.TriggerButtonClickForTest(work.Id), "Click trigger failed for 工作.");
                            Assert(panelHost.IsPanelVisible, "Panel should be visible after click.");
                            Assert(panelHost.ActiveFolderId == work.Id, "Active folder mismatch after first click.");
                            Assert(panelHost.LastAnchor != null && panelHost.LastAnchor.FolderName == "工作",
                                "Anchor metadata mismatch for 工作.");
                            Assert(panelHost.LastAnchor.ButtonScreenBoundsPx.Width > 0 &&
                                   panelHost.LastAnchor.ButtonScreenBoundsPx.Height > 0,
                                "ButtonScreenBoundsPx should be positive.");

                            Assert(barHost.TriggerButtonClickForTest(fun.Id), "Click trigger failed for 娱乐.");
                            Assert(panelHost.IsPanelVisible, "Panel should stay open when switching folders.");
                            Assert(panelHost.ActiveFolderId == fun.Id, "Active folder did not switch to 娱乐.");
                            Assert(panelHost.LastFolder.FolderName == "娱乐", "Switched folder data mismatch.");

                            Assert(barHost.TriggerButtonClickForTest(fun.Id), "Second click failed for 娱乐.");
                            Assert(!panelHost.IsPanelVisible, "Second click on same button should collapse panel.");
                        });

                        RunTest("3. Drag-reorder writes back to config and persists across restart", delegate
                        {
                            Assert(barHost.TriggerReorderForTest(docs.Id, 0), "TriggerReorderForTest failed.");
                            PumpDispatcher(wpfApp.Dispatcher);

                            IList<string> reordered = barHost.GetDisplayedFolderIds();
                            Assert(reordered[0] == docs.Id && reordered[1] == work.Id &&
                                   reordered[2] == tools.Id && reordered[3] == fun.Id,
                                "Reordered UI sequence mismatch before restart.");
                        });

                        RunTest("4. Remove from taskbar excludes config entry while preserving disk folder", delegate
                        {
                            Assert(barHost.TriggerRemoveForTest(fun.Id), "TriggerRemoveForTest failed.");
                            PumpDispatcher(wpfApp.Dispatcher);

                            Assert(barHost.ButtonCount == 3, "Expected 3 buttons after removing 娱乐.");
                            Assert(Directory.Exists(dirFun), "Disk folder 娱乐 MUST be preserved after taskbar removal!");
                        });

                        RunTest("5. TaskbarCreated rebuild and display change reposition recover bar cleanly", delegate
                        {
                            IntPtr beforeHwnd = barHost.BarWindowHandle;
                            barHost.RebuildAfterExplorerRestart();
                            PumpDispatcher(wpfApp.Dispatcher);

                            Assert(barHost.RebuildCount == 1, "Expected RebuildCount == 1.");
                            Assert(barHost.IsBarVisible, "Bar should be visible after rebuild.");
                            Assert(barHost.ButtonCount == 3, "Expected 3 buttons after rebuild.");
                            IntPtr afterHwnd = barHost.BarWindowHandle;
                            Assert(afterHwnd != IntPtr.Zero && NativeMethods.IsWindow(afterHwnd),
                                "Rebuilt bar window handle invalid.");
                            Assert(afterHwnd != beforeHwnd, "Expected new window handle after Explorer restart rebuild.");

                            barHost.OnDisplayOrTaskbarChanged();
                            PumpDispatcher(wpfApp.Dispatcher);
                            Assert(barHost.IsBarVisible, "Bar should remain visible after display/taskbar change.");
                        });
                    }
                }

                // Restart simulation: recreate catalog + bar host from persisted folders.json.
                RunTest("6. Restart preserves reordered buttons and excluded folder state", delegate
                {
                    using (FolderCatalogService catalog2 = new FolderCatalogService(configPath, rootDir))
                    using (TaskbarButtonBarHost barHost2 = new TaskbarButtonBarHost(wpfApp.Dispatcher))
                    {
                        catalog2.Initialize();
                        barHost2.Initialize();
                        barHost2.UpdateFolders(catalog2.GetFolders());
                        PumpDispatcher(wpfApp.Dispatcher);

                        IList<FolderSnapshot> reloaded = catalog2.GetFolders();
                        Assert(reloaded.Count == 3, "Expected 3 folders after restart, got " + reloaded.Count);
                        Assert(reloaded[0].FolderName == "文档" &&
                               reloaded[1].FolderName == "工作" &&
                               reloaded[2].FolderName == "工具",
                            "Persisted folder order after restart mismatch.");
                        Assert(Directory.Exists(dirFun), "Excluded disk folder 娱乐 should still exist after restart.");
                    }
                });

                Console.WriteLine();
                Console.WriteLine("ALL TF-03 SHELL & TASKBAR BAR TESTS PASSED.");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("TEST SUITE FAILED: " + ex);
                return 1;
            }
            finally
            {
                try
                {
                    wpfApp.Shutdown(0);
                }
                catch
                {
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
                }
            }
        }

        private static void WireHostToServices(
            FolderCatalogService catalog,
            TaskbarButtonBarHost barHost,
            FolderPanelHostStub panelHost)
        {
            catalog.CatalogChanged += delegate(object s, CatalogChangedEventArgs e)
            {
                barHost.UpdateFolders(e.Folders);
            };
            barHost.FolderButtonClicked += delegate(object s, FolderButtonClickedEventArgs e)
            {
                panelHost.ToggleFolder(e.Folder, e.Anchor);
                barHost.SetActiveFolder(panelHost.ActiveFolderId);
            };
            barHost.FoldersReorderedRequested += delegate(object s, IList<string> orderedIds)
            {
                catalog.ReorderFolders(orderedIds);
            };
            barHost.RemoveFolderRequested += delegate(object s, FolderSnapshot folder)
            {
                if (string.Equals(panelHost.ActiveFolderId, folder.Id, StringComparison.OrdinalIgnoreCase))
                {
                    panelHost.Hide();
                }
                catalog.ExcludeFolder(folder.Id);
            };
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
