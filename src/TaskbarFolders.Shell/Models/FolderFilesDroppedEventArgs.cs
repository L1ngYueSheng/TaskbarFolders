using System;

namespace TaskbarFolders.Shell.Models
{
    /// <summary>
    /// Event payload emitted when external shortcut or application files are dropped onto a folder button.
    /// </summary>
    public sealed class FolderFilesDroppedEventArgs : EventArgs
    {
        public string FolderId { get; private set; }
        public string[] FilePaths { get; private set; }

        public FolderFilesDroppedEventArgs(string folderId, string[] filePaths)
        {
            FolderId = folderId;
            FilePaths = filePaths ?? new string[0];
        }
    }
}
