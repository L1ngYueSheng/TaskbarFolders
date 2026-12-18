using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using TaskbarFolders.Data.Diagnostics;
using TaskbarFolders.Data.Models;

namespace TaskbarFolders.Data.Services
{
    /// <summary>
    /// Coordinates validated Create, Rename, ChangeIcon, and Recycle-Bin Delete operations for taskbar folders.
    /// </summary>
    public sealed class FolderManagementService
    {
        private static readonly HashSet<string> ReservedDeviceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        private readonly FolderCatalogService _catalog;
        private readonly IDirectoryDeleter _directoryDeleter;

        public FolderManagementService(FolderCatalogService catalog)
            : this(catalog, null)
        {
        }

        public FolderManagementService(FolderCatalogService catalog, IDirectoryDeleter directoryDeleter)
        {
            if (catalog == null)
            {
                throw new ArgumentNullException("catalog");
            }
            _catalog = catalog;
            _directoryDeleter = directoryDeleter ?? new RecycleBinDirectoryDeleter();
        }

        public static bool ValidateFolderName(string rawName, out string normalizedName, out string errorMessage)
        {
            normalizedName = null;
            errorMessage = null;

            if (string.IsNullOrEmpty(rawName) || rawName.Trim().Length == 0)
            {
                errorMessage = "文件夹名称不能为空。";
                return false;
            }

            string candidate = rawName.Trim();
            if (candidate.Length > 200)
            {
                errorMessage = "文件夹名称过长（最多 200 个字符）。";
                return false;
            }

            if (candidate == "." || candidate == "..")
            {
                errorMessage = "文件夹名称不能为“.”或“..”。";
                return false;
            }

            if (candidate.EndsWith(".", StringComparison.Ordinal))
            {
                errorMessage = "文件夹名称不能以英文句点“.”结尾。";
                return false;
            }

            char[] invalidChars = Path.GetInvalidFileNameChars();
            if (candidate.IndexOfAny(invalidChars) >= 0)
            {
                errorMessage = "文件夹名称包含非法字符（如 \\ / : * ? \" < > |）。";
                return false;
            }

            int dotIdx = candidate.IndexOf('.');
            string stem = dotIdx >= 0 ? candidate.Substring(0, dotIdx).TrimEnd() : candidate;
            if (ReservedDeviceNames.Contains(stem))
            {
                errorMessage = "“" + candidate + "”为系统保留名称，请更换其他名称。";
                return false;
            }

            normalizedName = candidate;
            return true;
        }

        public FolderOperationResult CreateFolder(string rawName)
        {
            string name;
            string validationError;
            if (!ValidateFolderName(rawName, out name, out validationError))
            {
                return FolderOperationResult.Fail(validationError);
            }

            try
            {
                string root = _catalog.RootFolder;
                if (!Directory.Exists(root))
                {
                    Directory.CreateDirectory(root);
                }

                string targetPath = Path.Combine(root, name);
                if (Directory.Exists(targetPath) || File.Exists(targetPath))
                {
                    return FolderOperationResult.Fail("已存在同名文件夹“" + name + "”。");
                }

                Directory.CreateDirectory(targetPath);
                _catalog.UnexcludeFolderName(name);
                _catalog.RefreshNow("FolderCreated");

                FolderSnapshot created = FindSnapshotByName(name);
                AppLogger.Info("Created taskbar folder: " + targetPath);
                return FolderOperationResult.Ok(created);
            }
            catch (Exception ex)
            {
                AppLogger.Error("Failed to create folder '" + name + "'.", ex);
                return FolderOperationResult.Fail("创建文件夹失败：" + ex.Message);
            }
        }

        public FolderOperationResult RenameFolder(string folderId, string rawNewName)
        {
            string newName;
            string validationError;
            if (!ValidateFolderName(rawNewName, out newName, out validationError))
            {
                return FolderOperationResult.Fail(validationError);
            }

            FolderSnapshot current = FindSnapshotById(folderId);
            if (current == null)
            {
                return FolderOperationResult.Fail("未找到要重命名的文件夹。");
            }

            if (string.Equals(current.FolderName, newName, StringComparison.Ordinal))
            {
                return FolderOperationResult.Ok(current);
            }

            try
            {
                string parentDir = Path.GetDirectoryName(current.FullPath) ?? _catalog.RootFolder;
                string newPath = Path.Combine(parentDir, newName);
                bool caseOnlyRename = string.Equals(current.FolderName, newName, StringComparison.OrdinalIgnoreCase);

                if (!caseOnlyRename && (Directory.Exists(newPath) || File.Exists(newPath)))
                {
                    return FolderOperationResult.Fail("已存在同名文件夹“" + newName + "”，请使用其他名称。");
                }

                if (caseOnlyRename)
                {
                    string tempPath = Path.Combine(parentDir, ".tf_rename_" + Guid.NewGuid().ToString("N"));
                    Directory.Move(current.FullPath, tempPath);
                    try
                    {
                        Directory.Move(tempPath, newPath);
                    }
                    catch
                    {
                        try { Directory.Move(tempPath, current.FullPath); } catch { }
                        throw;
                    }
                }
                else
                {
                    Directory.Move(current.FullPath, newPath);
                }

                _catalog.RenameFolderEntry(folderId, newName);
                FolderSnapshot updated = FindSnapshotById(folderId);
                AppLogger.Info(string.Format("Renamed folder '{0}' -> '{1}'.", current.FolderName, newName));
                return FolderOperationResult.Ok(updated);
            }
            catch (IOException ex)
            {
                AppLogger.Warn("IO error renaming folder '" + current.FolderName + "': " + ex.Message);
                return FolderOperationResult.Fail("重命名失败（文件夹或内部文件可能正在被占用）：" + ex.Message);
            }
            catch (UnauthorizedAccessException ex)
            {
                AppLogger.Warn("Access denied renaming folder '" + current.FolderName + "': " + ex.Message);
                return FolderOperationResult.Fail("重命名失败（权限不足或目录被占用）：" + ex.Message);
            }
            catch (Exception ex)
            {
                AppLogger.Error("Failed to rename folder '" + current.FolderName + "'.", ex);
                return FolderOperationResult.Fail("重命名文件夹失败：" + ex.Message);
            }
        }

        public FolderOperationResult ChangeFolderIcon(string folderId, string iconPath)
        {
            FolderSnapshot current = FindSnapshotById(folderId);
            if (current == null)
            {
                return FolderOperationResult.Fail("未找到目标文件夹。");
            }

            if (!string.IsNullOrEmpty(iconPath) && iconPath.Trim().Length > 0)
            {
                string trimmed = iconPath.Trim();
                if (!FolderConfigItem.IsSupportedIconPath(trimmed))
                {
                    return FolderOperationResult.Fail("不支持的图标格式，请选择 .ico、.png、.exe 或 .dll 文件。");
                }

                string filePart = ExtractIconFilePart(trimmed);
                if (!File.Exists(filePart))
                {
                    return FolderOperationResult.Fail("所选图标文件不存在：" + filePart);
                }
            }

            try
            {
                if (!_catalog.UpdateFolderIcon(folderId, iconPath))
                {
                    return FolderOperationResult.Fail("更新文件夹图标配置失败。");
                }
                FolderSnapshot updated = FindSnapshotById(folderId);
                return FolderOperationResult.Ok(updated);
            }
            catch (Exception ex)
            {
                AppLogger.Error("Failed to change folder icon for '" + current.FolderName + "'.", ex);
                return FolderOperationResult.Fail("更换图标失败：" + ex.Message);
            }
        }

        public FolderOperationResult DeleteFolder(string folderId, Func<FolderSnapshot, bool> confirmDelete)
        {
            FolderSnapshot current = FindSnapshotById(folderId);
            if (current == null)
            {
                return FolderOperationResult.Fail("未找到要删除的文件夹。");
            }

            if (confirmDelete == null || !confirmDelete(current))
            {
                return FolderOperationResult.Cancel();
            }

            if (Directory.Exists(current.FullPath))
            {
                FolderOperationResult deleteDiskResult = _directoryDeleter.DeleteDirectory(current.FullPath);
                if (!deleteDiskResult.Success)
                {
                    return deleteDiskResult;
                }
            }

            _catalog.RemoveFolderEntry(folderId);
            AppLogger.Info("Deleted folder (moved to Recycle Bin & removed from config): " + current.FolderName);
            return FolderOperationResult.Ok(null);
        }

        private FolderSnapshot FindSnapshotById(string folderId)
        {
            if (string.IsNullOrEmpty(folderId))
            {
                return null;
            }
            IList<FolderSnapshot> folders = _catalog.GetFolders();
            for (int i = 0; i < folders.Count; i++)
            {
                if (string.Equals(folders[i].Id, folderId, StringComparison.OrdinalIgnoreCase))
                {
                    return folders[i];
                }
            }
            return null;
        }

        private FolderSnapshot FindSnapshotByName(string folderName)
        {
            IList<FolderSnapshot> folders = _catalog.GetFolders();
            for (int i = 0; i < folders.Count; i++)
            {
                if (string.Equals(folders[i].FolderName, folderName, StringComparison.OrdinalIgnoreCase))
                {
                    return folders[i];
                }
            }
            return null;
        }

        private static string ExtractIconFilePart(string raw)
        {
            string pathPart = raw;
            int commaIdx = raw.LastIndexOf(',');
            if (commaIdx > 0)
            {
                string suffix = raw.Substring(commaIdx + 1).Trim();
                int idx;
                if (int.TryParse(suffix, NumberStyles.Integer, CultureInfo.InvariantCulture, out idx))
                {
                    pathPart = raw.Substring(0, commaIdx).Trim();
                }
            }
            return Environment.ExpandEnvironmentVariables(pathPart);
        }
    }
}
