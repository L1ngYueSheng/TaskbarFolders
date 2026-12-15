using System;
using TaskbarFolders.Data.Models;

namespace TaskbarFolders.Shell.Models
{
    /// <summary>
    /// Event payload emitted when the user left-clicks a taskbar folder button.
    /// </summary>
    public sealed class FolderButtonClickedEventArgs : EventArgs
    {
        public FolderSnapshot Folder { get; private set; }
        public FolderAnchorInfo Anchor { get; private set; }

        public FolderButtonClickedEventArgs(FolderSnapshot folder, FolderAnchorInfo anchor)
        {
            Folder = folder;
            Anchor = anchor;
        }
    }
}
