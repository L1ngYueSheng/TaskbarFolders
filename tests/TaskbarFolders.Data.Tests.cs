using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using TaskbarFolders.Data.Models;
using TaskbarFolders.Data.Services;
using TaskbarFolders.Data.Storage;

namespace TaskbarFolders.Data.Tests
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            string testBase = Path.Combine(
                Path.GetTempPath(),
                "TaskbarFolders_TF02_Test_" + Guid.NewGuid().ToString("N"));
            string rootDir = Path.Combine(testBase, "Root");
            string configDir = Path.Combine(testBase, "Config");
            string configPath = Path.Combine(configDir, "folders.json");

            try
            {
                Directory.CreateDirectory(configDir);

                RunTest("1. Initial auto-creation of root folder and atomic folders.json", delegate
                {
                    using (FolderCatalogService svc = new FolderCatalogService(configPath, rootDir))
                    {
                        svc.Initialize();
                        Assert(Directory.Exists(rootDir), "Root folder was not created.");
                        Assert(File.Exists(configPath), "folders.json was not created.");
                        string[] leftoverTmps = Directory.GetFiles(configDir, "*.tmp");
                        Assert(leftoverTmps.Length == 0, "Leftover .tmp files found after atomic save.");
                        string json = File.ReadAllText(configPath, Encoding.UTF8);
                        Assert(json.Contains("\"version\": 1"), "folders.json missing version 1.");
                        Assert(svc.GetFolders().Count == 0, "Expected 0 initial folders.");
                    }
                });

                RunTest("2. FileSystemWatcher detects new first-level folder within 500ms", delegate
                {
                    using (FolderCatalogService svc = new FolderCatalogService(configPath, rootDir))
                    {
                        ManualResetEventSlim changedEvent = new ManualResetEventSlim(false);
                        CatalogChangedEventArgs lastArgs = null;
                        svc.CatalogChanged += delegate(object s, CatalogChangedEventArgs e)
                        {
                            lastArgs = e;
                            changedEvent.Set();
                        };
                        svc.Initialize();

                        Stopwatch sw = Stopwatch.StartNew();
                        Directory.CreateDirectory(Path.Combine(rootDir, "工作"));
                        Assert(changedEvent.Wait(1000), "CatalogChanged did not fire within 1000ms for new folder.");
                        sw.Stop();
                        Assert(sw.ElapsedMilliseconds <= 500, "Sync latency exceeded 500ms: " + sw.ElapsedMilliseconds + "ms");

                        IList<FolderSnapshot> folders = svc.GetFolders();
                        Assert(folders.Count == 1, "Expected 1 folder, got " + folders.Count);
                        Assert(folders[0].FolderName == "工作", "Expected folder '工作'.");
                        string json = File.ReadAllText(configPath, Encoding.UTF8);
                        Assert(json.Contains("\"folderName\": \"工作\""), "folders.json missing UTF-8 Chinese folder name.");
                        Console.WriteLine("    Sync latency: " + sw.ElapsedMilliseconds + "ms");
                    }
                });

                RunTest("3. Rename first-level folder preserves Id and IconPath", delegate
                {
                    using (FolderCatalogService svc = new FolderCatalogService(configPath, rootDir))
                    {
                        svc.Initialize();
                        IList<FolderSnapshot> initial = svc.GetFolders();
                        Assert(initial.Count == 1, "Expected 1 folder before rename test.");
                        string originalId = initial[0].Id;
                        string iconPath = @"C:\Windows\System32\shell32.dll";
                        Assert(svc.UpdateFolderIcon(originalId, iconPath), "UpdateFolderIcon failed.");

                        ManualResetEventSlim changedEvent = new ManualResetEventSlim(false);
                        svc.CatalogChanged += delegate { changedEvent.Set(); };

                        Stopwatch sw = Stopwatch.StartNew();
                        Directory.Move(Path.Combine(rootDir, "工作"), Path.Combine(rootDir, "办公"));
                        Assert(changedEvent.Wait(1000), "CatalogChanged did not fire within 1000ms for folder rename.");
                        sw.Stop();
                        Assert(sw.ElapsedMilliseconds <= 500, "Rename sync latency exceeded 500ms: " + sw.ElapsedMilliseconds + "ms");

                        IList<FolderSnapshot> after = svc.GetFolders();
                        Assert(after.Count == 1, "Expected 1 folder after rename.");
                        Assert(after[0].FolderName == "办公", "Expected renamed folder '办公'.");
                        Assert(after[0].Id == originalId, "Folder Id changed across rename.");
                        Assert(after[0].IconPath == iconPath, "Folder IconPath lost across rename.");
                        Console.WriteLine("    Rename sync latency: " + sw.ElapsedMilliseconds + "ms");
                    }
                });

                RunTest("4. Adding .lnk, .url, .exe updates panel items and ignores .txt", delegate
                {
                    using (FolderCatalogService svc = new FolderCatalogService(configPath, rootDir))
                    {
                        ManualResetEventSlim changedEvent = new ManualResetEventSlim(false);
                        svc.CatalogChanged += delegate { changedEvent.Set(); };
                        svc.Initialize();

                        string folderPath = Path.Combine(rootDir, "办公");
                        Stopwatch sw = Stopwatch.StartNew();
                        File.WriteAllText(Path.Combine(folderPath, "记事本.lnk"), "dummy lnk");
                        File.WriteAllText(Path.Combine(folderPath, "官网.url"), "[InternetShortcut]\r\nURL=https://example.com\r\n");
                        File.WriteAllText(Path.Combine(folderPath, "Tool.exe"), "dummy exe");
                        File.WriteAllText(Path.Combine(folderPath, "ignore.txt"), "not an app");

                        Assert(WaitUntil(delegate
                        {
                            IList<FolderSnapshot> f = svc.GetFolders();
                            return f.Count == 1 && f[0].Items.Count == 3;
                        }, 1000), "Catalog did not reflect 3 shortcut items within 1000ms.");
                        sw.Stop();

                        IList<AppShortcutItem> items = svc.GetFolders()[0].Items;
                        Assert(items.Count == 3, "Expected exactly 3 items (.txt must be ignored).");
                        Assert(ContainsDisplayName(items, "记事本"), "Missing 记事本.");
                        Assert(ContainsDisplayName(items, "官网"), "Missing 官网.");
                        Assert(ContainsDisplayName(items, "Tool"), "Missing Tool.");
                        Assert(!ContainsDisplayName(items, "ignore"), ".txt file was incorrectly included.");
                        Console.WriteLine("    Shortcut add sync latency: " + sw.ElapsedMilliseconds + "ms");
                    }
                });

                RunTest("5. Second-level subdirectories expose SubFolders without polluting top-level folders or parent Items", delegate
                {
                    using (FolderCatalogService svc = new FolderCatalogService(configPath, rootDir))
                    {
                        svc.Initialize();
                        string subDir = Path.Combine(Path.Combine(rootDir, "办公"), "子目录");
                        Directory.CreateDirectory(subDir);
                        File.WriteAllText(Path.Combine(subDir, "nested.lnk"), "nested");
                        File.WriteAllText(Path.Combine(subDir, "nested.exe"), "nested");

                        Thread.Sleep(350);
                        svc.RefreshNow("VerifyNestedSubFolders");

                        IList<FolderSnapshot> folders = svc.GetFolders();
                        Assert(folders.Count == 1, "Second-level subdirectory became a top-level folder.");
                        Assert(folders[0].Items.Count == 3, "Nested shortcuts leaked into parent folder items.");
                        Assert(folders[0].SubFolders != null && folders[0].SubFolders.Count == 1,
                            "Expected 1 child subfolder under 办公.");
                        Assert(folders[0].SubFolders[0].FolderName == "子目录",
                            "Child subfolder name mismatch.");
                        Assert(folders[0].SubFolders[0].Items != null && folders[0].SubFolders[0].Items.Count == 2,
                            "Expected 2 shortcut items inside child subfolder.");
                    }
                });

                RunTest("6. Deleting a shortcut syncs within 500ms", delegate
                {
                    using (FolderCatalogService svc = new FolderCatalogService(configPath, rootDir))
                    {
                        ManualResetEventSlim changedEvent = new ManualResetEventSlim(false);
                        svc.CatalogChanged += delegate { changedEvent.Set(); };
                        svc.Initialize();

                        string targetFile = Path.Combine(Path.Combine(rootDir, "办公"), "Tool.exe");
                        Stopwatch sw = Stopwatch.StartNew();
                        File.Delete(targetFile);
                        Assert(changedEvent.Wait(1000), "CatalogChanged did not fire on shortcut delete.");
                        sw.Stop();
                        Assert(sw.ElapsedMilliseconds <= 500, "Delete shortcut latency exceeded 500ms: " + sw.ElapsedMilliseconds + "ms");

                        IList<AppShortcutItem> items = svc.GetFolders()[0].Items;
                        Assert(items.Count == 2, "Expected 2 items after deletion.");
                        Console.WriteLine("    Shortcut delete sync latency: " + sw.ElapsedMilliseconds + "ms");
                    }
                });

                RunTest("7. Deleting first-level folder syncs within 500ms", delegate
                {
                    using (FolderCatalogService svc = new FolderCatalogService(configPath, rootDir))
                    {
                        ManualResetEventSlim changedEvent = new ManualResetEventSlim(false);
                        svc.CatalogChanged += delegate { changedEvent.Set(); };
                        svc.Initialize();

                        Stopwatch sw = Stopwatch.StartNew();
                        Directory.Delete(Path.Combine(rootDir, "办公"), true);
                        Assert(changedEvent.Wait(1000), "CatalogChanged did not fire on folder delete.");
                        sw.Stop();
                        Assert(sw.ElapsedMilliseconds <= 500, "Folder delete latency exceeded 500ms: " + sw.ElapsedMilliseconds + "ms");

                        Assert(svc.GetFolders().Count == 0, "Expected 0 folders after deletion.");
                        Console.WriteLine("    Folder delete sync latency: " + sw.ElapsedMilliseconds + "ms");
                    }
                });

                RunTest("8. Manual folders.json edits (order, iconPath, itemsOrder) apply on restart", delegate
                {
                    string alphaDir = Path.Combine(rootDir, "Alpha");
                    string betaDir = Path.Combine(rootDir, "Beta");
                    Directory.CreateDirectory(alphaDir);
                    Directory.CreateDirectory(betaDir);
                    File.WriteAllText(Path.Combine(betaDir, "A.lnk"), "a");
                    File.WriteAllText(Path.Combine(betaDir, "B.lnk"), "b");

                    string manualJson = @"{
  ""version"": 1,
  ""folders"": [
    {
      ""id"": ""11111111-1111-1111-1111-111111111111"",
      ""folderName"": ""Beta"",
      ""iconPath"": ""C:\\icons\\beta.png"",
      ""order"": 0,
      ""itemsOrder"": [""B.lnk"", ""A.lnk""]
    },
    {
      ""id"": ""22222222-2222-2222-2222-222222222222"",
      ""folderName"": ""Alpha"",
      ""iconPath"": ""C:\\icons\\alpha.ico"",
      ""order"": 1,
      ""itemsOrder"": []
    }
  ]
}";
                    File.WriteAllText(configPath, manualJson, new UTF8Encoding(false));

                    using (FolderCatalogService svc = new FolderCatalogService(configPath, rootDir))
                    {
                        svc.Initialize();
                        IList<FolderSnapshot> folders = svc.GetFolders();
                        Assert(folders.Count == 2, "Expected 2 folders after manual folders.json edit.");
                        Assert(folders[0].FolderName == "Beta", "Expected Beta first (order=0).");
                        Assert(folders[0].IconPath == @"C:\icons\beta.png", "Expected Beta iconPath preserved.");
                        Assert(folders[0].Items.Count == 2, "Expected 2 items in Beta.");
                        Assert(folders[0].Items[0].FileName == "B.lnk", "Expected itemsOrder to place B.lnk first.");
                        Assert(folders[0].Items[1].FileName == "A.lnk", "Expected A.lnk second.");
                        Assert(folders[1].FolderName == "Alpha", "Expected Alpha second (order=1).");
                        Assert(folders[1].IconPath == @"C:\icons\alpha.ico", "Expected Alpha iconPath preserved.");
                    }
                });

                RunTest("9. Corrupted folders.json recovers cleanly without crash", delegate
                {
                    File.WriteAllText(configPath, "{ broken json !!!", new UTF8Encoding(false));
                    using (FolderCatalogService svc = new FolderCatalogService(configPath, rootDir))
                    {
                        svc.Initialize();
                        IList<FolderSnapshot> folders = svc.GetFolders();
                        Assert(folders.Count == 2, "Expected folders recovered from disk or .bak.");
                        string[] corruptBackups = Directory.GetFiles(configDir, "folders.json.corrupt-*");
                        Assert(corruptBackups.Length >= 1, "Expected corrupt snapshot backup file.");
                    }
                });

                Console.WriteLine();
                Console.WriteLine("ALL TF-02 DATA & WATCHER TESTS PASSED.");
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
                    if (Directory.Exists(testBase))
                    {
                        Directory.Delete(testBase, true);
                    }
                }
                catch
                {
                    // Best-effort cleanup.
                }
            }
        }

        private static void RunTest(string name, Action body)
        {
            Console.WriteLine("[RUN] " + name);
            body();
            Console.WriteLine("  PASS");
        }

        private static bool ContainsDisplayName(IList<AppShortcutItem> items, string displayName)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (string.Equals(items[i].DisplayName, displayName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool WaitUntil(Func<bool> predicate, int timeoutMs)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (predicate())
                {
                    return true;
                }
                Thread.Sleep(25);
            }
            return predicate();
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
