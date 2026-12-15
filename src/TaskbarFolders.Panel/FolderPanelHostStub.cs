using System;
using System.Collections.Generic;
using System.Windows;
using TaskbarFolders.Data.Diagnostics;
using TaskbarFolders.Data.Models;
using TaskbarFolders.Panel.Models;
using TaskbarFolders.Shell.Interop;
using TaskbarFolders.Shell.Models;
using TaskbarFolders.Shell.Theme;

namespace TaskbarFolders.Panel
{
    /// <summary>
    /// TF-03 stub implementation of IFolderPanelHost retained for non-popup shell unit tests.
    /// </summary>
    public sealed class FolderPanelHostStub : IFolderPanelHost
    {
        private string _activeFolderId;
        private bool _isPanelVisible;
        private FolderSnapshot _lastFolder;
        private FolderAnchorInfo _lastAnchor;
        private bool _disposed;

        public event EventHandler PanelVisibilityChanged;
        public event EventHandler CreateFolderRequested;
        public event EventHandler<FolderSnapshot> RenameFolderRequested;
        public event EventHandler<FolderSnapshot> ChangeIconRequested;
        public event EventHandler<FolderSnapshot> ResetIconRequested;
        public event EventHandler<FolderSnapshot> PinFolderToTaskbarRequested;
        public event EventHandler<FolderSnapshot> OpenFolderRequested;
        public event EventHandler<FolderSnapshot> DeleteFolderRequested;
        public event EventHandler<string> AddAppsRequested;
        public event EventHandler<ExternalFilesDroppedEventArgs> ExternalFilesDropped;
        public event EventHandler<ItemsReorderedEventArgs> ItemsReorderedRequested;
        public event EventHandler<RenameItemRequestedEventArgs> RenameItemRequested;
        public event EventHandler<AppShortcutItem> RemoveItemRequested;
        public event EventHandler<string> LaunchErrorOccurred;

        public string ActiveFolderId
        {
            get { return _activeFolderId; }
        }

        public bool IsPanelVisible
        {
            get { return _isPanelVisible; }
        }

        public bool IsRootOverviewVisible
        {
            get { return false; }
        }

        public bool IsSuppressed
        {
            get { return false; }
        }

        public FolderSnapshot LastFolder
        {
            get { return _lastFolder; }
        }

        public FolderAnchorInfo LastAnchor
        {
            get { return _lastAnchor; }
        }

        public void ToggleFolder(FolderSnapshot folder, FolderAnchorInfo anchor)
        {
            if (_disposed || folder == null)
            {
                return;
            }

            if (_isPanelVisible && string.Equals(_activeFolderId, folder.Id, StringComparison.OrdinalIgnoreCase))
            {
                Hide();
                return;
            }

            _activeFolderId = folder.Id;
            _isPanelVisible = true;
            _lastFolder = folder;
            _lastAnchor = anchor;

            AppLogger.Info(string.Format(
                "Panel toggle open: Folder='{0}' (Id={1}), Items={2}, AnchorPx=({3},{4},{5},{6})",
                folder.FolderName,
                folder.Id,
                folder.Items != null ? folder.Items.Count : 0,
                anchor != null ? Math.Round(anchor.ButtonScreenBoundsPx.Left) : 0,
                anchor != null ? Math.Round(anchor.ButtonScreenBoundsPx.Top) : 0,
                anchor != null ? Math.Round(anchor.ButtonScreenBoundsPx.Width) : 0,
                anchor != null ? Math.Round(anchor.ButtonScreenBoundsPx.Height) : 0));

            RaiseVisibilityChanged();
        }

        public void ToggleRootOverviewAtCursor(IList<FolderSnapshot> folders, Point cursorPx, MonitorDisplayInfo monitorInfo)
        {
        }

        public void UpdateFolder(FolderSnapshot folder)
        {
            if (_disposed || !_isPanelVisible || folder == null)
            {
                return;
            }
            if (string.Equals(_activeFolderId, folder.Id, StringComparison.OrdinalIgnoreCase))
            {
                _lastFolder = folder;
            }
        }

        public void UpdateAllFolders(IList<FolderSnapshot> folders)
        {
        }

        public void Hide()
        {
            bool wasVisible = _isPanelVisible;
            if (_isPanelVisible)
            {
                AppLogger.Info("Panel collapsed for FolderId=" + (_activeFolderId ?? string.Empty));
            }
            _isPanelVisible = false;
            _activeFolderId = null;
            if (wasVisible)
            {
                RaiseVisibilityChanged();
            }
        }

        public void SetSuppressed(bool suppressed)
        {
            if (suppressed)
            {
                Hide();
            }
        }

        public void OnDisplayOrTaskbarChanged()
        {
            Hide();
        }

        public void BeginModalOperation()
        {
        }

        public void EndModalOperation()
        {
        }

        public void ApplyAppearance(ThemePalette palette, bool enableAcrylic, bool enableAnimation, double maxPanelHeight)
        {
        }

        private void RaiseVisibilityChanged()
        {
            EventHandler handler = PanelVisibilityChanged;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            if (CreateFolderRequested != null &&
                RenameFolderRequested != null && ChangeIconRequested != null &&
                ResetIconRequested != null && PinFolderToTaskbarRequested != null &&
                OpenFolderRequested != null && DeleteFolderRequested != null &&
                AddAppsRequested != null && ExternalFilesDropped != null &&
                ItemsReorderedRequested != null && RenameItemRequested != null &&
                RemoveItemRequested != null && LaunchErrorOccurred != null)
            {
                // Suppress unused event warning in stub.
            }
            Hide();
        }
    }
}
