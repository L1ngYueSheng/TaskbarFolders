using System;

namespace TaskbarFolders.Shell.Models
{
    /// <summary>
    /// IPC request payload emitted when a pinned taskbar folder shortcut triggers opening its popup panel.
    /// </summary>
    public sealed class OpenFolderRequestEventArgs : EventArgs
    {
        public OpenFolderRequestEventArgs(string folderId, int cursorX, int cursorY, bool hasCursorPosition)
        {
            FolderId = folderId;
            CursorX = cursorX;
            CursorY = cursorY;
            HasCursorPosition = hasCursorPosition;
        }

        public string FolderId { get; private set; }
        public int CursorX { get; private set; }
        public int CursorY { get; private set; }
        public bool HasCursorPosition { get; private set; }
    }
}
