using System;
using System.Collections.Generic;
using TaskbarFolders.Data.Diagnostics;
using TaskbarFolders.Data.Models;
using TaskbarFolders.Shell.Models;
using TaskbarFolders.Shell.Theme;

namespace TaskbarFolders.Shell.Host
{
    /// <summary>
    /// Lightweight no-UI skeleton implementation of ITaskbarUiHost retained for non-UI lifecycle tests.
    /// </summary>
    public sealed class TaskbarHostSkeleton : ITaskbarUiHost
    {
        private int _rebuildCount;
        private int _buttonCount;
        private bool _disposed;

        public event EventHandler<bool> OverlaySuppressionChanged;
        public event EventHandler<FolderButtonClickedEventArgs> FolderButtonClicked;
        public event EventHandler<IList<string>> FoldersReorderedRequested;
        public event EventHandler<FolderFilesDroppedEventArgs> ExternalFilesDropped;
        public event EventHandler CreateFolderRequested;
        public event EventHandler<FolderSnapshot> PinFolderToTaskbarRequested;
        public event EventHandler<FolderSnapshot> RenameFolderRequested;
        public event EventHandler<FolderSnapshot> ChangeIconRequested;
        public event EventHandler<FolderSnapshot> ResetIconRequested;
        public event EventHandler<FolderSnapshot> OpenFolderRequested;
        public event EventHandler<FolderSnapshot> RemoveFolderRequested;
        public event EventHandler<FolderSnapshot> DeleteFolderRequested;

        public int RebuildCount
        {
            get { return _rebuildCount; }
        }

        public bool IsBarVisible
        {
            get { return false; }
        }

        public int ButtonCount
        {
            get { return _buttonCount; }
        }

        public bool IsOverlaySuppressed
        {
            get { return false; }
        }

        public void Initialize()
        {
            AppLogger.Info("TaskbarHostSkeleton initialized.");
        }

        public void SetBarMode(ButtonBarMode mode)
        {
        }

        public void ApplyAppearance(ThemePalette palette, bool enableAcrylic)
        {
        }

        public void UpdateFolders(IList<FolderSnapshot> folders)
        {
            _buttonCount = folders != null ? folders.Count : 0;
        }

        public void SetActiveFolder(string activeFolderId)
        {
        }

        public void RebuildAfterExplorerRestart()
        {
            _rebuildCount++;
            AppLogger.Info(string.Format("Taskbar UI host rebuilt (count={0}).", _rebuildCount));
        }

        public void OnDisplayOrTaskbarChanged()
        {
        }

        public void OnActivated()
        {
            AppLogger.Info("TaskbarHostSkeleton received activation request.");
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            // Suppress unused event compiler warnings in skeleton class.
            if (OverlaySuppressionChanged != null &&
                FolderButtonClicked != null && FoldersReorderedRequested != null &&
                ExternalFilesDropped != null &&
                CreateFolderRequested != null &&
                PinFolderToTaskbarRequested != null &&
                RenameFolderRequested != null && ChangeIconRequested != null &&
                ResetIconRequested != null &&
                OpenFolderRequested != null && RemoveFolderRequested != null &&
                DeleteFolderRequested != null)
            {
                // no-op
            }
            AppLogger.Info("TaskbarHostSkeleton disposed.");
        }
    }
}
