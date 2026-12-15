using System;
using System.Collections.Generic;
using System.Windows;
using TaskbarFolders.Data.Models;
using TaskbarFolders.Panel.Models;
using TaskbarFolders.Shell.Interop;
using TaskbarFolders.Shell.Models;
using TaskbarFolders.Shell.Theme;

namespace TaskbarFolders.Panel
{
    /// <summary>
    /// Contract for the folder popup panel host.
    /// </summary>
    public interface IFolderPanelHost : IDisposable
    {
        string ActiveFolderId { get; }
        bool IsPanelVisible { get; }
        bool IsRootOverviewVisible { get; }
        bool IsSuppressed { get; }

        event EventHandler PanelVisibilityChanged;
        event EventHandler CreateFolderRequested;
        event EventHandler<FolderSnapshot> RenameFolderRequested;
        event EventHandler<FolderSnapshot> ChangeIconRequested;
        event EventHandler<FolderSnapshot> ResetIconRequested;
        event EventHandler<FolderSnapshot> PinFolderToTaskbarRequested;
        event EventHandler<FolderSnapshot> OpenFolderRequested;
        event EventHandler<FolderSnapshot> DeleteFolderRequested;
        event EventHandler<string> AddAppsRequested;
        event EventHandler<ExternalFilesDroppedEventArgs> ExternalFilesDropped;
        event EventHandler<ItemsReorderedEventArgs> ItemsReorderedRequested;
        event EventHandler<RenameItemRequestedEventArgs> RenameItemRequested;
        event EventHandler<AppShortcutItem> RemoveItemRequested;
        event EventHandler<string> LaunchErrorOccurred;

        void ToggleFolder(FolderSnapshot folder, FolderAnchorInfo anchor);
        void ToggleRootOverviewAtCursor(IList<FolderSnapshot> folders, Point cursorPx, MonitorDisplayInfo monitorInfo);
        void UpdateFolder(FolderSnapshot folder);
        void UpdateAllFolders(IList<FolderSnapshot> folders);
        void Hide();
        void SetSuppressed(bool suppressed);
        void OnDisplayOrTaskbarChanged();
        void BeginModalOperation();
        void EndModalOperation();
        void ApplyAppearance(ThemePalette palette, bool enableAcrylic, bool enableAnimation, double maxPanelHeight);
    }
}
