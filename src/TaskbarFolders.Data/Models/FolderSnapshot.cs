using System;
using System.Collections.Generic;

namespace TaskbarFolders.Data.Models
{
    /// <summary>
    /// Immutable-by-convention runtime view of a taskbar folder, its child subfolders,
    /// and its ordered shortcut items.
    /// </summary>
    public sealed class FolderSnapshot
    {
        public string Id { get; set; }
        public string FolderName { get; set; }
        public string FullPath { get; set; }
        public string IconPath { get; set; }
        public int Order { get; set; }
        public IList<string> ItemsOrder { get; set; }
        public IList<AppShortcutItem> Items { get; set; }
        public IList<FolderSnapshot> SubFolders { get; set; }

        public FolderSnapshot()
        {
            ItemsOrder = new List<string>();
            Items = new List<AppShortcutItem>();
            SubFolders = new List<FolderSnapshot>();
        }

        public static FolderSnapshot FindByIdRecursive(IList<FolderSnapshot> folders, string id)
        {
            if (folders == null || string.IsNullOrEmpty(id))
            {
                return null;
            }

            for (int i = 0; i < folders.Count; i++)
            {
                FolderSnapshot f = folders[i];
                if (f == null)
                {
                    continue;
                }
                if (string.Equals(f.Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return f;
                }
                if (f.SubFolders != null && f.SubFolders.Count > 0)
                {
                    FolderSnapshot nested = FindByIdRecursive(f.SubFolders, id);
                    if (nested != null)
                    {
                        return nested;
                    }
                }
            }
            return null;
        }

        public static FolderSnapshot FindByFullPathRecursive(IList<FolderSnapshot> folders, string fullPath)
        {
            if (folders == null || string.IsNullOrEmpty(fullPath))
            {
                return null;
            }

            for (int i = 0; i < folders.Count; i++)
            {
                FolderSnapshot f = folders[i];
                if (f == null)
                {
                    continue;
                }
                if (!string.IsNullOrEmpty(f.FullPath) &&
                    string.Equals(f.FullPath, fullPath, StringComparison.OrdinalIgnoreCase))
                {
                    return f;
                }
                if (f.SubFolders != null && f.SubFolders.Count > 0)
                {
                    FolderSnapshot nested = FindByFullPathRecursive(f.SubFolders, fullPath);
                    if (nested != null)
                    {
                        return nested;
                    }
                }
            }
            return null;
        }
    }
}
