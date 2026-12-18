using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using TaskbarFolders.Data.Diagnostics;
using TaskbarFolders.Data.Models;

namespace TaskbarFolders.Data.Services
{
    /// <summary>
    /// Coordinates validated Add (copy/shortcut creation), Reorder, Rename, and Remove
    /// operations for application items inside a taskbar folder.
    /// </summary>
    public sealed class AppItemManagementService
    {
        private readonly FolderCatalogService _catalog;
        private readonly Func<string, string, bool> _exeShortcutCreator;

        public AppItemManagementService(FolderCatalogService catalog)
            : this(catalog, null)
        {
        }

        public AppItemManagementService(
            FolderCatalogService catalog,
            Func<string, string, bool> exeShortcutCreator)
        {
            if (catalog == null)
            {
                throw new ArgumentNullException("catalog");
            }
            _catalog = catalog;
            _exeShortcutCreator = exeShortcutCreator;
        }

        /// <summary>
        /// Copies .lnk/.url files into the folder (or creates a .lnk for .exe files).
        /// Original source files are never moved or modified.
        /// </summary>
        public ItemOperationResult AddShortcutFiles(string folderId, IEnumerable<string> sourcePaths)
        {
            FolderSnapshot folder = FindFolderById(folderId);
            if (folder == null)
            {
                return ItemOperationResult.Fail("未找到目标文件夹。");
            }

            if (sourcePaths == null)
            {
                return ItemOperationResult.Fail("未选择任何文件。");
            }

            string folderPrefix = EnsureTrailingSeparator(Path.GetFullPath(folder.FullPath));
            int added = 0;
            int unsupportedOrSkipped = 0;
            string lastFileName = null;
            string lastError = null;

            foreach (string rawPath in sourcePaths)
            {
                if (string.IsNullOrEmpty(rawPath) || !File.Exists(rawPath))
                {
                    unsupportedOrSkipped++;
                    continue;
                }

                string sourceFull = Path.GetFullPath(rawPath);
                if (sourceFull.StartsWith(folderPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    unsupportedOrSkipped++;
                    continue;
                }

                string ext = Path.GetExtension(sourceFull);
                if (!AppShortcutItem.IsSupportedShortcutFile(sourceFull))
                {
                    unsupportedOrSkipped++;
                    continue;
                }

                try
                {
                    string baseName = Path.GetFileNameWithoutExtension(sourceFull);
                    if (string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase) && _exeShortcutCreator != null)
                    {
                        string lnkDest = GetUniqueDestinationPath(folder.FullPath, baseName, ".lnk");
                        if (_exeShortcutCreator(lnkDest, sourceFull))
                        {
                            added++;
                            lastFileName = Path.GetFileName(lnkDest);
                        }
                        else
                        {
                            lastError = "为“" + Path.GetFileName(sourceFull) + "”创建快捷方式失败。";
                        }
                    }
                    else
                    {
                        string destPath = GetUniqueDestinationPath(folder.FullPath, baseName, ext);
                        File.Copy(sourceFull, destPath, false);
                        added++;
                        lastFileName = Path.GetFileName(destPath);
                    }
                }
                catch (Exception ex)
                {
                    AppLogger.Error("Failed to add shortcut '" + sourceFull + "' into '" + folder.FullPath + "'.", ex);
                    lastError = "添加“" + Path.GetFileName(sourceFull) + "”失败：" + ex.Message;
                }
            }

            if (added > 0)
            {
                _catalog.RefreshNow("ItemsAdded");
                AppLogger.Info(string.Format("Added {0} item(s) to folder '{1}'.", added, folder.FolderName));
                return ItemOperationResult.Ok(added, lastFileName);
            }

            if (!string.IsNullOrEmpty(lastError))
            {
                return ItemOperationResult.Fail(lastError);
            }
            if (unsupportedOrSkipped > 0)
            {
                return ItemOperationResult.Fail("仅支持添加 .lnk、.url 或 .exe 应用文件（且不能重复添加当前文件夹内的文件）。");
            }
            return ItemOperationResult.Fail("未添加任何应用。");
        }

        public ItemOperationResult ReorderItems(string folderId, IList<string> orderedFileNames)
        {
            if (string.IsNullOrEmpty(folderId) || orderedFileNames == null)
            {
                return ItemOperationResult.Fail("排序参数无效。");
            }

            try
            {
                if (!_catalog.UpdateItemsOrder(folderId, orderedFileNames))
                {
                    return ItemOperationResult.Fail("未找到目标文件夹。");
                }
                return ItemOperationResult.Ok(orderedFileNames.Count);
            }
            catch (Exception ex)
            {
                AppLogger.Error("Failed to reorder items in folder " + folderId, ex);
                return ItemOperationResult.Fail("保存应用顺序失败：" + ex.Message);
            }
        }

        public ItemOperationResult RenameItem(string folderId, string oldFileName, string rawNewDisplayName)
        {
            FolderSnapshot folder = FindFolderById(folderId);
            if (folder == null)
            {
                return ItemOperationResult.Fail("未找到目标文件夹。");
            }

            if (string.IsNullOrEmpty(oldFileName))
            {
                return ItemOperationResult.Fail("原应用文件名无效。");
            }

            string normalizedDisplayName;
            string validationError;
            if (!FolderManagementService.ValidateFolderName(rawNewDisplayName, out normalizedDisplayName, out validationError))
            {
                return ItemOperationResult.Fail(validationError.Replace("文件夹名称", "应用名称"));
            }

            if (!IsSafeBareFileName(oldFileName))
            {
                return ItemOperationResult.Fail("应用文件名无效。");
            }
            string oldPath = Path.GetFullPath(Path.Combine(folder.FullPath, oldFileName));
            string folderPrefix = EnsureTrailingSeparator(Path.GetFullPath(folder.FullPath));
            if (!oldPath.StartsWith(folderPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return ItemOperationResult.Fail("拒绝重命名文件夹之外的文件。");
            }
            if (!File.Exists(oldPath))
            {
                return ItemOperationResult.Fail("快捷方式文件不存在：" + oldFileName);
            }

            string ext = Path.GetExtension(oldFileName);
            string newFileName = normalizedDisplayName + ext;
            if (string.Equals(oldFileName, newFileName, StringComparison.Ordinal))
            {
                return ItemOperationResult.Ok(1, newFileName);
            }

            string newPath = Path.Combine(folder.FullPath, newFileName);
            bool caseOnlyRename = string.Equals(oldFileName, newFileName, StringComparison.OrdinalIgnoreCase);
            if (!caseOnlyRename && File.Exists(newPath))
            {
                return ItemOperationResult.Fail("已存在同名应用“" + normalizedDisplayName + "”，请使用其他名称。");
            }

            try
            {
                if (caseOnlyRename)
                {
                    string tempPath = Path.Combine(folder.FullPath, ".tf_item_" + Guid.NewGuid().ToString("N") + ext);
                    File.Move(oldPath, tempPath);
                    try
                    {
                        File.Move(tempPath, newPath);
                    }
                    catch
                    {
                        try { File.Move(tempPath, oldPath); } catch { }
                        throw;
                    }
                }
                else
                {
                    File.Move(oldPath, newPath);
                }

                if (!_catalog.RenameItemOrderEntry(folderId, oldFileName, newFileName))
                {
                    _catalog.RefreshNow("ItemRenamed");
                }
                AppLogger.Info(string.Format("Renamed shortcut '{0}' -> '{1}' in folder '{2}'.", oldFileName, newFileName, folder.FolderName));
                return ItemOperationResult.Ok(1, newFileName);
            }
            catch (Exception ex)
            {
                AppLogger.Error("Failed to rename item '" + oldFileName + "'.", ex);
                return ItemOperationResult.Fail("重命名应用失败：" + ex.Message);
            }
        }

        public ItemOperationResult RemoveItem(string folderId, string fileName)
        {
            if (!IsSafeBareFileName(fileName))
            {
                return ItemOperationResult.Fail("应用文件名无效。");
            }

            FolderSnapshot folder = FindFolderById(folderId);
            if (folder == null)
            {
                return ItemOperationResult.Fail("未找到目标文件夹。");
            }

            try
            {
                string folderPrefix = EnsureTrailingSeparator(Path.GetFullPath(folder.FullPath));
                string itemFull = Path.GetFullPath(Path.Combine(folder.FullPath, fileName));
                if (!itemFull.StartsWith(folderPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    return ItemOperationResult.Fail("拒绝删除目标文件夹之外的文件。");
                }

                if (File.Exists(itemFull))
                {
                    File.Delete(itemFull);
                }

                if (!_catalog.RemoveItemOrderEntry(folderId, fileName))
                {
                    _catalog.RefreshNow("ItemRemoved");
                }
                AppLogger.Info(string.Format("Removed shortcut '{0}' from folder '{1}'.", fileName, folder.FolderName));
                return ItemOperationResult.Ok(1, fileName);
            }
            catch (Exception ex)
            {
                AppLogger.Error("Failed to remove shortcut '" + fileName + "'.", ex);
                return ItemOperationResult.Fail("从文件夹移除失败：" + ex.Message);
            }
        }

        private FolderSnapshot FindFolderById(string folderId)
        {
            return FolderSnapshot.FindByIdRecursive(_catalog.GetFolders(), folderId);
        }

        private static string GetUniqueDestinationPath(string folderPath, string baseName, string ext)
        {
            string candidate = Path.Combine(folderPath, baseName + ext);
            if (!File.Exists(candidate))
            {
                return candidate;
            }

            int suffix = 2;
            while (suffix < 1000)
            {
                string next = Path.Combine(
                    folderPath,
                    string.Format(CultureInfo.InvariantCulture, "{0} ({1}){2}", baseName, suffix, ext));
                if (!File.Exists(next))
                {
                    return next;
                }
                suffix++;
            }

            return Path.Combine(folderPath, baseName + "_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ext);
        }

        private static bool IsSafeBareFileName(string name)
        {
            if (string.IsNullOrEmpty(name) ||
                name.IndexOf('\\') >= 0 ||
                name.IndexOf('/') >= 0 ||
                name == "." ||
                name == "..")
            {
                return false;
            }
            try
            {
                return string.Equals(Path.GetFileName(name), name, StringComparison.Ordinal);
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        private static string EnsureTrailingSeparator(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }
            if (path.EndsWith("\\", StringComparison.Ordinal) || path.EndsWith("/", StringComparison.Ordinal))
            {
                return path;
            }
            return path + Path.DirectorySeparatorChar;
        }
    }
}
