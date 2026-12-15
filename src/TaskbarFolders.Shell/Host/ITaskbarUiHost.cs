using System;
using System.Collections.Generic;
using TaskbarFolders.Data.Models;
using TaskbarFolders.Shell.Models;
using TaskbarFolders.Shell.Theme;

namespace TaskbarFolders.Shell.Host
{
    /// <summary>
    /// Contract for the taskbar UI host that owns taskbar folder buttons and rebuilds on Explorer restarts.
    /// </summary>
    public interface ITaskbarUiHost : IDisposable
    {
        int RebuildCount { get; }
        bool IsBarVisible { get; }
        int ButtonCount { get; }
        bool IsOverlaySuppressed { get; }

        event EventHandler<bool> OverlaySuppressionChanged;
        event EventHandler<FolderButtonClickedEventArgs> FolderButtonClicked;
        event EventHandler<IList<string>> FoldersReorderedRequested;
        event EventHandler<FolderFilesDroppedEventArgs> ExternalFilesDropped;
        event EventHandler CreateFolderRequested;
        event EventHandler<FolderSnapshot> PinFolderToTaskbarRequested;
        event EventHandler<FolderSnapshot> RenameFolderRequested;
        event EventHandler<FolderSnapshot> ChangeIconRequested;
        event EventHandler<FolderSnapshot> ResetIconRequested;
        event EventHandler<FolderSnapshot> OpenFolderRequested;
        event EventHandler<FolderSnapshot> RemoveFolderRequested;
        event EventHandler<FolderSnapshot> DeleteFolderRequested;

        void Initialize();
        void SetBarMode(ButtonBarMode mode);
        void ApplyAppearance(ThemePalette palette, bool enableAcrylic);
        void UpdateFolders(IList<FolderSnapshot> folders);
        void SetActiveFolder(string activeFolderId);
        void RebuildAfterExplorerRestart();
        void OnDisplayOrTaskbarChanged();
        void OnActivated();
    }
}
