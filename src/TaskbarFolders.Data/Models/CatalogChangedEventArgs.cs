using System;
using System.Collections.Generic;

namespace TaskbarFolders.Data.Models
{
    /// <summary>
    /// Event payload raised when the in-memory folder catalog is updated.
    /// </summary>
    public sealed class CatalogChangedEventArgs : EventArgs
    {
        public IList<FolderSnapshot> Folders { get; private set; }
        public string Reason { get; private set; }
        public DateTime TimestampUtc { get; private set; }

        public CatalogChangedEventArgs(IList<FolderSnapshot> folders, string reason, DateTime timestampUtc)
        {
            Folders = folders ?? new List<FolderSnapshot>();
            Reason = reason ?? string.Empty;
            TimestampUtc = timestampUtc;
        }
    }
}
