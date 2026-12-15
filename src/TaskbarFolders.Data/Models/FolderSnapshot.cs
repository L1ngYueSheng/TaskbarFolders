using System.Collections.Generic;

namespace TaskbarFolders.Data.Models
{
    /// <summary>
    /// Immutable-by-convention runtime view of a taskbar folder and its ordered shortcut items.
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

        public FolderSnapshot()
        {
            ItemsOrder = new List<string>();
            Items = new List<AppShortcutItem>();
        }
    }
}
