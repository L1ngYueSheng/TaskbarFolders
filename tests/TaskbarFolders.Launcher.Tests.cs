using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Microsoft.CSharp;
using TaskbarFolders.Data.Models;
using TaskbarFolders.Data.Services;
using TaskbarFolders.Launcher;
using TaskbarFolders.Launcher.Interop;
using TaskbarFolders.Launcher.Models;
using TaskbarFolders.Panel;
using TaskbarFolders.Panel.UI;
using TaskbarFolders.Shell.Host;
using TaskbarFolders.Shell.Models;

namespace TaskbarFolders.Launcher.Tests
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string testBase = Path.Combine(
                Path.GetTempPath(),
                "TaskbarFolders_TF05_Test_" + Guid.NewGuid().ToString("N"));
            string rootDir = Path.Combine(testBase, "Root");
            string configDir = Path.Combine(testBase, "Config");
            string configPath = Path.Combine(configDir, "folders.json");
            string targetDir = Path.Combine(testBase, "中文 空格 路径");
            string workDir = Path.Combine(testBase, "工作 目录");
            string folderDir = Path.Combine(rootDir, "常用 应用");

            Application wpfApp = new Application();
            wpfApp.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            try
            {
                Directory.CreateDirectory(configDir);
                Directory.CreateDirectory(targetDir);
                Directory.CreateDirectory(workDir);
                Directory.CreateDirectory(folderDir);

                string targetExe = Path.Combine(targetDir, "测试 程序.exe");
                CompileProbeExecutable(targetExe);

                string lnkMarker = Path.Combine(testBase, "lnk_marker.txt");
                string lnkPath = Path.Combine(folderDir, "我的 应用.lnk");
                string lnkArgs = "--marker \"" + lnkMarker + "\" --msg \"中文参数 空格\"";
                CreateShortcut(
                    lnkPath,
                    targetExe,
                    lnkArgs,
                    workDir,
                    @"C:\Windows\System32\shell32.dll",
                    14);

                string directExePath = Path.Combine(folderDir, "直启 工具.exe");
                File.Copy(targetExe, directExePath, true);

                string urlPath = Path.Combine(folderDir, "文档 站点.url");
                File.WriteAllText(
                    urlPath,
                    "[InternetShortcut]\r\nURL=https://example.com/docs?q=测试\r\nIconFile=C:\\Windows\\System32\\shell32.dll\r\nIconIndex=13\r\n",
                    Encoding.UTF8);

                string brokenLnkPath = Path.Combine(folderDir, "失效 快捷方式.lnk");
                CreateShortcut(
                    brokenLnkPath,
                    Path.Combine(testBase, "Missing_TF05\\ghost_app.exe"),
                    "--test",
                    testBase,
                    null,
                    0);

                RunTest("1. Resolve and ShellExecuteEx launch .lnk with Chinese/space paths, args, and workdir", delegate
                {
                    ResolvedShortcut resolved = ShortcutResolver.Resolve(lnkPath);
                    Assert(!resolved.IsBroken, "Valid .lnk should not be marked broken: " + resolved.BrokenReason);
                    Assert(resolved.Kind == ShortcutKind.Lnk, "Expected ShortcutKind.Lnk.");
                    Assert(resolved.DisplayName == "我的 应用", "DisplayName should strip .lnk extension.");
                    Assert(string.Equals(resolved.TargetPath, targetExe, StringComparison.OrdinalIgnoreCase),
                        "TargetPath mismatch: " + resolved.TargetPath);
                    Assert(resolved.Arguments == lnkArgs, "Arguments mismatch: " + resolved.Arguments);
                    Assert(string.Equals(resolved.WorkingDirectory, workDir, StringComparison.OrdinalIgnoreCase),
                        "WorkingDirectory mismatch: " + resolved.WorkingDirectory);
                    Assert(resolved.IconIndex == 14, "IconIndex mismatch.");

                    ShellShortcutLauncher realLauncher = new ShellShortcutLauncher();
                    LaunchResult res = realLauncher.LaunchDetailed(lnkPath, false);
                    Assert(res.Success, "Real ShellExecuteEx launch failed for .lnk: " + res.ErrorMessage);
                    Assert(WaitForFile(lnkMarker, 4000), "Probe executable did not write marker file.");

                    string markerContent = File.ReadAllText(lnkMarker, Encoding.UTF8);
                    Assert(markerContent.Contains("CWD=" + workDir), "Working directory mismatch in launched process: " + markerContent);
                    Assert(markerContent.Contains("ARG=中文参数 空格"), "Chinese/space argument missing in launched process: " + markerContent);
                });

                RunTest("2. Resolve and launch direct .exe via ShellExecuteEx", delegate
                {
                    ResolvedShortcut resolved = ShortcutResolver.Resolve(directExePath);
                    Assert(!resolved.IsBroken && resolved.Kind == ShortcutKind.Exe, "Expected valid .exe.");

                    string defaultMarker = Path.Combine(folderDir, "default_marker.txt");
                    ShellShortcutLauncher realLauncher = new ShellShortcutLauncher();
                    LaunchResult res = realLauncher.LaunchDetailed(directExePath, false);
                    Assert(res.Success, "Real ShellExecuteEx launch failed for .exe: " + res.ErrorMessage);
                    Assert(WaitForFile(defaultMarker, 4000), "Direct .exe did not write default marker.");
                });

                RunTest("3. Resolve .url and verify ShellExecuteEx request for default browser & Explorer /select", delegate
                {
                    ResolvedShortcut resolved = ShortcutResolver.Resolve(urlPath);
                    Assert(!resolved.IsBroken && resolved.Kind == ShortcutKind.Url, "Expected valid .url.");
                    Assert(resolved.TargetUrl == "https://example.com/docs?q=测试", "TargetUrl mismatch: " + resolved.TargetUrl);

                    List<ShellExecuteRequest> captured = new List<ShellExecuteRequest>();
                    ShellShortcutLauncher dryLauncher = new ShellShortcutLauncher(delegate(ShellExecuteRequest req)
                    {
                        captured.Add(req);
                        return LaunchResult.Ok();
                    });

                    LaunchResult urlLaunch = dryLauncher.LaunchDetailed(urlPath, false);
                    Assert(urlLaunch.Success, ".url dry launch failed.");
                    Assert(captured.Count == 1, "Expected 1 captured request.");
                    Assert(captured[0].File == "https://example.com/docs?q=测试" && captured[0].Verb == "open",
                        "Unexpected .url ShellExecuteRequest.");

                    LaunchResult locRes = dryLauncher.OpenShortcutLocation(lnkPath);
                    Assert(locRes.Success, "OpenShortcutLocation failed.");
                    Assert(captured.Count == 2, "Expected 2nd captured request.");
                    Assert(captured[1].File == "explorer.exe" &&
                           captured[1].Parameters == "/select,\"" + Path.GetFullPath(lnkPath) + "\"",
                        "Unexpected Explorer /select parameters: " + captured[1].Parameters);
                });

                RunTest("4. Broken .lnk detection, UI warning badge, error prompt, context menu & remove", delegate
                {
                    ResolvedShortcut broken = ShortcutResolver.Resolve(brokenLnkPath);
                    Assert(broken.IsBroken, "Missing-target .lnk must be marked broken.");
                    Assert(!string.IsNullOrEmpty(broken.BrokenReason), "BrokenReason should not be empty.");

                    ShellShortcutLauncher realLauncher = new ShellShortcutLauncher();
                    LaunchResult failRes = realLauncher.LaunchDetailed(brokenLnkPath, false);
                    Assert(!failRes.Success && !failRes.UserCancelled && !string.IsNullOrEmpty(failRes.ErrorMessage),
                        "Broken shortcut must return explicit failure message.");

                    using (FolderCatalogService catalog = new FolderCatalogService(configPath, rootDir))
                    using (TaskbarButtonBarHost barHost = new TaskbarButtonBarHost(wpfApp.Dispatcher))
                    using (FolderPanelHost panelHost = new FolderPanelHost(realLauncher))
                    {
                        List<string> uiErrors = new List<string>();
                        panelHost.LaunchErrorOccurred += delegate(object s, string msg)
                        {
                            uiErrors.Add(msg);
                        };
                        panelHost.RemoveItemRequested += delegate(object s, AppShortcutItem item)
                        {
                            if (File.Exists(item.FullPath))
                            {
                                File.Delete(item.FullPath);
                            }
                            catalog.RefreshNow("TestRemoveItem");
                        };
                        barHost.FolderButtonClicked += delegate(object s, FolderButtonClickedEventArgs e)
                        {
                            panelHost.ToggleFolder(e.Folder, e.Anchor);
                        };
                        catalog.CatalogChanged += delegate(object s, CatalogChangedEventArgs e)
                        {
                            if (panelHost.IsPanelVisible && e.Folders.Count > 0)
                            {
                                panelHost.UpdateFolder(e.Folders[0]);
                            }
                            barHost.UpdateFolders(e.Folders);
                        };

                        catalog.Initialize();
                        barHost.Initialize();
                        barHost.UpdateFolders(catalog.GetFolders());
                        PumpDispatcher(wpfApp.Dispatcher);

                        IList<FolderSnapshot> folders = catalog.GetFolders();
                        Assert(folders.Count == 1 && folders[0].Items.Count == 4,
                            "Expected 1 folder with 4 items (.lnk, .url, .exe, broken .lnk).");

                        Assert(barHost.TriggerButtonClickForTest(folders[0].Id), "Failed to open folder panel.");
                        PumpDispatcher(wpfApp.Dispatcher);

                        FolderPopupWindow popup = panelHost.PopupWindowForTest;
                        int brokenIdx = -1;
                        int validLnkIdx = -1;
                        for (int i = 0; i < folders[0].Items.Count; i++)
                        {
                            Assert(popup.HasTileIconForTest(i), "Tile icon missing at index " + i);
                            if (folders[0].Items[i].DisplayName == "失效 快捷方式")
                            {
                                brokenIdx = i;
                            }
                            if (folders[0].Items[i].DisplayName == "我的 应用")
                            {
                                validLnkIdx = i;
                            }
                        }

                        Assert(brokenIdx >= 0 && validLnkIdx >= 0, "Expected tiles not found.");
                        Assert(popup.IsTileMarkedBrokenForTest(brokenIdx), "Broken shortcut tile not marked in UI.");
                        Assert(!popup.IsTileMarkedBrokenForTest(validLnkIdx), "Valid shortcut tile incorrectly marked broken.");

                        IList<string> headers = popup.GetTileContextMenuHeadersForTest(validLnkIdx);
                        Assert(headers.Contains("打开所在位置") &&
                               headers.Contains("以管理员身份运行") &&
                               headers.Contains("从文件夹移除"),
                            "Tile context menu missing required items.");

                        // Clicking broken shortcut must report error cleanly without crashing
                        uiErrors.Clear();
                        Assert(popup.SimulateItemClickForTest(brokenIdx), "Click simulation on broken tile failed.");
                        PumpDispatcher(wpfApp.Dispatcher);
                        Assert(uiErrors.Count == 1 && !string.IsNullOrEmpty(uiErrors[0]),
                            "Clicking broken shortcut did not raise visible error notification.");
                        Assert(!panelHost.IsPanelVisible, "Panel should close after clicking item.");

                        // Re-open and remove valid .lnk via context menu; target .exe must stay untouched!
                        Thread.Sleep(280);
                        Assert(barHost.TriggerButtonClickForTest(folders[0].Id), "Failed to reopen folder panel.");
                        PumpDispatcher(wpfApp.Dispatcher);

                        IList<FolderSnapshot> current = catalog.GetFolders();
                        int removeIdx = -1;
                        for (int i = 0; i < current[0].Items.Count; i++)
                        {
                            if (current[0].Items[i].DisplayName == "我的 应用")
                            {
                                removeIdx = i;
                                break;
                            }
                        }
                        Assert(removeIdx >= 0, "我的 应用 not found before remove.");
                        Assert(popup.SimulateContextMenuActionForTest(removeIdx, "从文件夹移除"),
                            "Context menu remove action failed.");
                        PumpDispatcher(wpfApp.Dispatcher);

                        Assert(!File.Exists(lnkPath), "Removed .lnk file should be deleted from folder.");
                        Assert(File.Exists(targetExe), "Original target .exe MUST NOT be deleted when removing shortcut!");
                    }
                });

                Console.WriteLine();
                Console.WriteLine("ALL TF-05 LAUNCHER & RESOLVER TESTS PASSED.");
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

        private static void CompileProbeExecutable(string outputExePath)
        {
            string probeSource = @"
using System;
using System.IO;
using System.Text;

public static class ProbeProgram
{
    public static void Main(string[] args)
    {
        string markerPath = null;
        StringBuilder sb = new StringBuilder();
        sb.AppendLine(""CWD="" + Environment.CurrentDirectory);
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == ""--marker"" && i + 1 < args.Length)
            {
                markerPath = args[i + 1];
                i++;
                continue;
            }
            if (args[i] == ""--msg"" && i + 1 < args.Length)
            {
                sb.AppendLine(""ARG="" + args[i + 1]);
                i++;
                continue;
            }
            sb.AppendLine(""ARG="" + args[i]);
        }
        if (string.IsNullOrEmpty(markerPath))
        {
            markerPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ""default_marker.txt"");
        }
        File.WriteAllText(markerPath, sb.ToString(), new UTF8Encoding(false));
    }
}";
            CSharpCodeProvider provider = new CSharpCodeProvider();
            CompilerParameters cp = new CompilerParameters();
            cp.GenerateExecutable = true;
            cp.OutputAssembly = outputExePath;
            cp.CompilerOptions = "/target:winexe /platform:x64";
            cp.ReferencedAssemblies.Add("System.dll");

            CompilerResults cr = provider.CompileAssemblyFromSource(cp, probeSource);
            if (cr.Errors.HasErrors)
            {
                StringBuilder err = new StringBuilder();
                foreach (CompilerError ce in cr.Errors)
                {
                    err.AppendLine(ce.ToString());
                }
                throw new InvalidOperationException("Failed to compile probe exe: " + err);
            }
        }

        private static void CreateShortcut(
            string lnkPath,
            string targetPath,
            string arguments,
            string workingDir,
            string iconPath,
            int iconIndex)
        {
            ShellLinkInterop.IShellLinkW link = null;
            IPersistFile pf = null;
            try
            {
                link = (ShellLinkInterop.IShellLinkW)new ShellLinkInterop.ShellLink();
                link.SetPath(targetPath);
                if (!string.IsNullOrEmpty(arguments))
                {
                    link.SetArguments(arguments);
                }
                if (!string.IsNullOrEmpty(workingDir))
                {
                    link.SetWorkingDirectory(workingDir);
                }
                if (!string.IsNullOrEmpty(iconPath))
                {
                    link.SetIconLocation(iconPath, iconIndex);
                }
                pf = (IPersistFile)link;
                pf.Save(lnkPath, true);
            }
            finally
            {
                if (pf != null && Marshal.IsComObject(pf))
                {
                    Marshal.ReleaseComObject(pf);
                }
                if (link != null && Marshal.IsComObject(link))
                {
                    Marshal.ReleaseComObject(link);
                }
            }
        }

        private static bool WaitForFile(string path, int timeoutMs)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (File.Exists(path))
                {
                    try
                    {
                        using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                        {
                            if (fs.Length > 0)
                            {
                                return true;
                            }
                        }
                    }
                    catch
                    {
                    }
                }
                Thread.Sleep(50);
            }
            return false;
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
