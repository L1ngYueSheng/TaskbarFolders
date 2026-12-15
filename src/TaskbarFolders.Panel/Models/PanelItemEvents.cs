using System;
using System.Collections.Generic;
using TaskbarFolders.Data.Models;

namespace TaskbarFolders.Panel.Models
{
    /// <summary>
    /// Event payload emitted when items inside a folder popup panel are drag-reordered.
    /// </summary>
    public sealed class ItemsReorderedEventArgs : EventArgs
    {
        public string FolderId { get; private set; }
        public IList<string> OrderedFileNames { get; private set; }

        public ItemsReorderedEventArgs(string folderId, IList<string> orderedFileNames)
        {
            FolderId = folderId;
            OrderedFileNames = orderedFileNames ?? new List<string>();
        }
    }

    /// <summary>
    /// Event payload emitted when external files are dropped onto the popup panel.
    /// </summary>
    public sealed class ExternalFilesDroppedEventArgs : EventArgs
    {
        public string FolderId { get; private set; }
        public string[] FilePaths { get; private set; }

        public ExternalFilesDroppedEventArgs(string folderId, string[] filePaths)
        {
            FolderId = folderId;
            FilePaths = filePaths ?? new string[0];
        }
    }

    /// <summary>
    /// Event payload emitted when the user selects "重命名" on an application tile.
    /// </summary>
    public sealed class RenameItemRequestedEventArgs : EventArgs
    {
        public string FolderId { get; private set; }
        public AppShortcutItem Item { get; private set; }

        public RenameItemRequestedEventArgs(string folderId, AppShortcutItem item)
        {
            FolderId = folderId;
            Item = item;
        }
    }
}
