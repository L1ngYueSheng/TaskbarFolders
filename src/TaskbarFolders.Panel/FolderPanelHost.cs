using System;
using System.Collections.Generic;
using System.Windows;
using TaskbarFolders.Data.Diagnostics;
using TaskbarFolders.Data.Models;
using TaskbarFolders.Launcher;
using TaskbarFolders.Launcher.Models;
using TaskbarFolders.Panel.Models;
using TaskbarFolders.Panel.Rendering;
using TaskbarFolders.Panel.UI;
using TaskbarFolders.Shell.Interop;
using TaskbarFolders.Shell.Models;
using TaskbarFolders.Shell.Theme;

namespace TaskbarFolders.Panel
{
    /// <summary>
    /// Single-instance popup panel host managing FolderPopupWindow lifecycle,
    /// anti-bounce same-button toggle guard, and application launch/management actions.
    /// </summary>
    public sealed class FolderPanelHost : IFolderPanelHost
    {
        private const double DeactivateToggleGuardMs = 250.0;

        private readonly IShortcutLauncher _launcher;
        private readonly ShellItemIconLoader _iconLoader = new ShellItemIconLoader();
        private FolderPopupWindow _popupWindow;

        private string _activeFolderId;
        private FolderSnapshot _currentTopLevelFolder;
        private readonly List<string> _navigationStack = new List<string>();
        private bool _isPanelVisible;
        private bool _isRootOverviewVisible;
        private bool _isCursorFlowActive;
        private Point _lastCursorPx;
        private MonitorDisplayInfo _lastCursorMonitorInfo;
        private List<FolderSnapshot> _cachedAllFolders = new List<FolderSnapshot>();
        private string _lastDeactivatedFolderId;
        private DateTime _lastDeactivatedUtc = DateTime.MinValue;
        private ThemePalette _palette;
        private bool _enableAcrylic = true;
        private bool _enableAnimation = true;
        private double _maxPanelHeightDip = AppSettings.DefaultPanelMaxHeight;
        private bool _isSuppressed;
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

        public FolderPanelHost()
            : this(new ShellShortcutLauncher())
        {
        }

        public FolderPanelHost(IShortcutLauncher launcher)
        {
            _launcher = launcher ?? new ShellShortcutLauncher();
        }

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
            get { return _isPanelVisible && _isRootOverviewVisible; }
        }

        public bool IsSuppressed
        {
            get { return _isSuppressed; }
        }

        public FolderPopupWindow PopupWindowForTest
        {
            get { return _popupWindow; }
        }

        public IntPtr PanelWindowHandle
        {
            get { return _popupWindow != null ? _popupWindow.WindowHandle : IntPtr.Zero; }
        }

        public void ToggleFolder(FolderSnapshot folder, FolderAnchorInfo anchor)
        {
            if (_disposed || folder == null || _isSuppressed)
            {
                return;
            }

            if (_isPanelVisible && string.Equals(_activeFolderId, folder.Id, StringComparison.OrdinalIgnoreCase))
            {
                Hide();
                return;
            }

            if (!_isPanelVisible &&
                !string.IsNullOrEmpty(_lastDeactivatedFolderId) &&
                string.Equals(_lastDeactivatedFolderId, folder.Id, StringComparison.OrdinalIgnoreCase) &&
                (DateTime.UtcNow - _lastDeactivatedUtc).TotalMilliseconds <= DeactivateToggleGuardMs)
            {
                _lastDeactivatedFolderId = null;
                return;
            }

            EnsurePopupWindow();

            _navigationStack.Clear();
            _navigationStack.Add(folder.Id);
            _currentTopLevelFolder = folder;
            _activeFolderId = folder.Id;
            _isPanelVisible = true;
            _isRootOverviewVisible = false;
            _isCursorFlowActive = false;
            _lastDeactivatedFolderId = null;

            TaskbarGeometry geo = TaskbarGeometryHelper.QueryTaskbarGeometry();
            _popupWindow.ShowFolder(folder, anchor, geo);
            RaiseVisibilityChanged();
        }

        public void ToggleRootOverviewAtCursor(IList<FolderSnapshot> folders, Point cursorPx, MonitorDisplayInfo monitorInfo)
        {
            if (_disposed || _isSuppressed)
            {
                return;
            }

            if (_isPanelVisible && _isCursorFlowActive)
            {
                Hide();
                return;
            }

            CacheAllFolders(folders);
            _lastCursorPx = cursorPx;
            _lastCursorMonitorInfo = monitorInfo ?? TaskbarGeometryHelper.QueryMonitorInfoForPointPx(cursorPx);

            EnsurePopupWindow();
            _navigationStack.Clear();
            _currentTopLevelFolder = null;
            _activeFolderId = null;
            _isPanelVisible = true;
            _isRootOverviewVisible = true;
            _isCursorFlowActive = true;
            _lastDeactivatedFolderId = null;

            _popupWindow.ShowRootOverview(_cachedAllFolders, _lastCursorPx, _lastCursorMonitorInfo);
            RaiseVisibilityChanged();
        }

        public void UpdateAllFolders(IList<FolderSnapshot> folders)
        {
            if (_disposed)
            {
                return;
            }
            CacheAllFolders(folders);

            if (!_isPanelVisible || _popupWindow == null)
            {
                return;
            }

            if (_isRootOverviewVisible)
            {
                _popupWindow.UpdateRootOverviewContent(_cachedAllFolders);
                return;
            }

            FolderSnapshot match = null;
            while (_navigationStack.Count > 0)
            {
                string targetId = _navigationStack[_navigationStack.Count - 1];
                match = FolderSnapshot.FindByIdRecursive(_cachedAllFolders, targetId);
                if (match != null)
                {
                    break;
                }
                _navigationStack.RemoveAt(_navigationStack.Count - 1);
            }

            if (match == null && !string.IsNullOrEmpty(_activeFolderId))
            {
                match = FolderSnapshot.FindByIdRecursive(_cachedAllFolders, _activeFolderId);
            }

            if (match != null)
            {
                _activeFolderId = match.Id;
                _iconLoader.ClearCache();
                bool showBack = _isCursorFlowActive || _navigationStack.Count > 1;
                _popupWindow.UpdateFolderContent(match, showBack, BuildBreadcrumbTitle(match.FolderName));
                return;
            }

            if (_isCursorFlowActive)
            {
                _navigationStack.Clear();
                _activeFolderId = null;
                _isRootOverviewVisible = true;
                _popupWindow.ShowRootOverview(_cachedAllFolders, _lastCursorPx, _lastCursorMonitorInfo);
                RaiseVisibilityChanged();
            }
            else
            {
                Hide();
            }
        }

        public void UpdateFolder(FolderSnapshot folder)
        {
            if (_disposed || !_isPanelVisible || folder == null || _popupWindow == null)
            {
                return;
            }
            if (string.Equals(_activeFolderId, folder.Id, StringComparison.OrdinalIgnoreCase))
            {
                _iconLoader.ClearCache();
                bool showBack = _isCursorFlowActive || _navigationStack.Count > 1;
                _popupWindow.UpdateFolderContent(folder, showBack, BuildBreadcrumbTitle(folder.FolderName));
            }
        }

        public void Hide()
        {
            bool wasVisible = _isPanelVisible;
            _navigationStack.Clear();
            _currentTopLevelFolder = null;
            _isPanelVisible = false;
            _isRootOverviewVisible = false;
            _isCursorFlowActive = false;
            _activeFolderId = null;

            if (_popupWindow != null)
            {
                _popupWindow.HidePanel();
            }

            if (wasVisible)
            {
                RaiseVisibilityChanged();
            }
        }

        public void SetSuppressed(bool suppressed)
        {
            _isSuppressed = suppressed;
            if (_isSuppressed)
            {
                bool wasVisible = _isPanelVisible;
                _navigationStack.Clear();
                _currentTopLevelFolder = null;
                _isPanelVisible = false;
                _isRootOverviewVisible = false;
                _isCursorFlowActive = false;
                _activeFolderId = null;
                _lastDeactivatedFolderId = null;
                if (_popupWindow != null)
                {
                    _popupWindow.HideImmediate();
                }
                if (wasVisible)
                {
                    RaiseVisibilityChanged();
                }
            }
        }

        public void OnDisplayOrTaskbarChanged()
        {
            if (_disposed)
            {
                return;
            }
            if (_isPanelVisible)
            {
                Hide();
            }
        }

        public void BeginModalOperation()
        {
            if (_popupWindow != null)
            {
                _popupWindow.BeginModalOperation();
            }
        }

        public void EndModalOperation()
        {
            if (_popupWindow != null)
            {
                _popupWindow.EndModalOperation();
            }
        }

        public void ApplyAppearance(ThemePalette palette, bool enableAcrylic, bool enableAnimation, double maxPanelHeight)
        {
            _palette = palette;
            _enableAcrylic = enableAcrylic;
            _enableAnimation = enableAnimation;
            if (maxPanelHeight >= AppSettings.MinPanelMaxHeight && maxPanelHeight <= AppSettings.MaxPanelMaxHeight)
            {
                _maxPanelHeightDip = maxPanelHeight;
            }
            if (_popupWindow != null)
            {
                _popupWindow.ApplyAppearance(_palette, _enableAcrylic, _enableAnimation, _maxPanelHeightDip);
            }
        }

        private void EnsurePopupWindow()
        {
            if (_popupWindow == null)
            {
                _popupWindow = new FolderPopupWindow(_iconLoader, _launcher);
                if (_palette != null)
                {
                    _popupWindow.ApplyAppearance(_palette, _enableAcrylic, _enableAnimation, _maxPanelHeightDip);
                }
                _popupWindow.ItemLaunchRequested += OnPopupItemLaunchRequested;
                _popupWindow.OpenLocationRequested += OnPopupOpenLocationRequested;
                _popupWindow.RunAsAdminRequested += OnPopupRunAsAdminRequested;
                _popupWindow.RenameItemRequested += OnPopupRenameItemRequested;
                _popupWindow.RemoveItemRequested += OnPopupRemoveItemRequested;
                _popupWindow.AddAppsRequested += OnPopupAddAppsRequested;
                _popupWindow.ExternalFilesDropped += OnPopupExternalFilesDropped;
                _popupWindow.ItemsReorderedRequested += OnPopupItemsReorderedRequested;
                _popupWindow.CreateFolderRequested += OnPopupCreateFolderRequested;
                _popupWindow.OverviewFolderSelected += OnPopupOverviewFolderSelected;
                _popupWindow.SubFolderSelected += OnPopupSubFolderSelected;
                _popupWindow.BackToRootOverviewRequested += OnPopupBackToRootOverviewRequested;
                _popupWindow.OverviewRenameFolderRequested += OnPopupOverviewRenameFolderRequested;
                _popupWindow.OverviewChangeIconRequested += OnPopupOverviewChangeIconRequested;
                _popupWindow.OverviewResetIconRequested += OnPopupOverviewResetIconRequested;
                _popupWindow.OverviewPinFolderRequested += OnPopupOverviewPinFolderRequested;
                _popupWindow.OverviewOpenFolderRequested += OnPopupOverviewOpenFolderRequested;
                _popupWindow.OverviewDeleteFolderRequested += OnPopupOverviewDeleteFolderRequested;
                _popupWindow.ClosedByUserOrFocusLoss += OnPopupClosedByUserOrFocusLoss;
            }
        }

        private void OnPopupItemLaunchRequested(object sender, AppShortcutItem item)
        {
            LaunchCore(item, false);
        }

        private void OnPopupRunAsAdminRequested(object sender, AppShortcutItem item)
        {
            LaunchCore(item, true);
        }

        private void LaunchCore(AppShortcutItem item, bool runAsAdmin)
        {
            if (_disposed || item == null)
            {
                return;
            }

            _navigationStack.Clear();
            _currentTopLevelFolder = null;
            _isPanelVisible = false;
            _isRootOverviewVisible = false;
            _isCursorFlowActive = false;
            _activeFolderId = null;
            _lastDeactivatedFolderId = null;

            try
            {
                LaunchResult result = _launcher.LaunchDetailed(item.FullPath, runAsAdmin);
                if (!result.Success && !result.UserCancelled)
                {
                    ReportError("无法启动“" + item.DisplayName + "”：\n" + result.ErrorMessage);
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error("Error launching shortcut from popup panel: " + item.FullPath, ex);
                ReportError("无法启动“" + item.DisplayName + "”：\n" + ex.Message);
            }

            RaiseVisibilityChanged();
        }

        private void OnPopupOpenLocationRequested(object sender, AppShortcutItem item)
        {
            if (_disposed || item == null)
            {
                return;
            }

            _navigationStack.Clear();
            _currentTopLevelFolder = null;
            _isPanelVisible = false;
            _isRootOverviewVisible = false;
            _isCursorFlowActive = false;
            _activeFolderId = null;
            _lastDeactivatedFolderId = null;

            try
            {
                LaunchResult result = _launcher.OpenShortcutLocation(item.FullPath);
                if (!result.Success && !result.UserCancelled)
                {
                    ReportError("无法打开所在位置：\n" + result.ErrorMessage);
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error("Error opening shortcut location: " + item.FullPath, ex);
                ReportError("无法打开所在位置：\n" + ex.Message);
            }

            RaiseVisibilityChanged();
        }

        private void OnPopupRenameItemRequested(object sender, RenameItemRequestedEventArgs e)
        {
            if (_disposed || e == null)
            {
                return;
            }
            EventHandler<RenameItemRequestedEventArgs> handler = RenameItemRequested;
            if (handler != null)
            {
                handler(this, e);
            }
        }

        private void OnPopupRemoveItemRequested(object sender, AppShortcutItem item)
        {
            if (_disposed || item == null)
            {
                return;
            }

            EventHandler<AppShortcutItem> handler = RemoveItemRequested;
            if (handler != null)
            {
                handler(this, item);
            }
        }

        private void OnPopupAddAppsRequested(object sender, string folderId)
        {
            if (_disposed || string.IsNullOrEmpty(folderId))
            {
                return;
            }
            EventHandler<string> handler = AddAppsRequested;
            if (handler != null)
            {
                handler(this, folderId);
            }
        }

        private void OnPopupExternalFilesDropped(object sender, ExternalFilesDroppedEventArgs e)
        {
            if (_disposed || e == null)
            {
                return;
            }
            EventHandler<ExternalFilesDroppedEventArgs> handler = ExternalFilesDropped;
            if (handler != null)
            {
                handler(this, e);
            }
        }

        private void OnPopupItemsReorderedRequested(object sender, ItemsReorderedEventArgs e)
        {
            if (_disposed || e == null)
            {
                return;
            }
            EventHandler<ItemsReorderedEventArgs> handler = ItemsReorderedRequested;
            if (handler != null)
            {
                handler(this, e);
            }
        }

        private void OnPopupClosedByUserOrFocusLoss(object sender, EventArgs e)
        {
            if (_disposed)
            {
                return;
            }

            bool wasVisible = _isPanelVisible;
            if (!string.IsNullOrEmpty(_activeFolderId) && !_isCursorFlowActive)
            {
                _lastDeactivatedFolderId = _activeFolderId;
                _lastDeactivatedUtc = DateTime.UtcNow;
            }

            _navigationStack.Clear();
            _currentTopLevelFolder = null;
            _isPanelVisible = false;
            _isRootOverviewVisible = false;
            _isCursorFlowActive = false;
            _activeFolderId = null;

            if (wasVisible)
            {
                RaiseVisibilityChanged();
            }
        }

        private void OnPopupCreateFolderRequested(object sender, EventArgs e)
        {
            if (_disposed)
            {
                return;
            }
            EventHandler handler = CreateFolderRequested;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        private void OnPopupOverviewRenameFolderRequested(object sender, FolderSnapshot folder)
        {
            RaiseOverviewFolderAction(RenameFolderRequested, folder);
        }

        private void OnPopupOverviewChangeIconRequested(object sender, FolderSnapshot folder)
        {
            RaiseOverviewFolderAction(ChangeIconRequested, folder);
        }

        private void OnPopupOverviewResetIconRequested(object sender, FolderSnapshot folder)
        {
            RaiseOverviewFolderAction(ResetIconRequested, folder);
        }

        private void OnPopupOverviewPinFolderRequested(object sender, FolderSnapshot folder)
        {
            RaiseOverviewFolderAction(PinFolderToTaskbarRequested, folder);
        }

        private void OnPopupOverviewOpenFolderRequested(object sender, FolderSnapshot folder)
        {
            RaiseOverviewFolderAction(OpenFolderRequested, folder);
        }

        private void OnPopupOverviewDeleteFolderRequested(object sender, FolderSnapshot folder)
        {
            RaiseOverviewFolderAction(DeleteFolderRequested, folder);
        }

        private void RaiseOverviewFolderAction(EventHandler<FolderSnapshot> handler, FolderSnapshot folder)
        {
            if (_disposed || folder == null || handler == null)
            {
                return;
            }
            handler(this, folder);
        }

        private void OnPopupOverviewFolderSelected(object sender, FolderSnapshot folder)
        {
            if (_disposed || folder == null || _popupWindow == null)
            {
                return;
            }
            _navigationStack.Clear();
            _navigationStack.Add(folder.Id);
            _currentTopLevelFolder = folder;
            _activeFolderId = folder.Id;
            _isPanelVisible = true;
            _isRootOverviewVisible = false;
            _isCursorFlowActive = true;
            _popupWindow.ShowNestedFolder(folder, true, folder.FolderName);
            RaiseVisibilityChanged();
        }

        private void OnPopupSubFolderSelected(object sender, FolderSnapshot subFolder)
        {
            if (_disposed || subFolder == null || _popupWindow == null)
            {
                return;
            }
            if (_navigationStack.Count == 0 && !string.IsNullOrEmpty(_activeFolderId))
            {
                _navigationStack.Add(_activeFolderId);
            }
            _navigationStack.Add(subFolder.Id);
            _activeFolderId = subFolder.Id;
            _isPanelVisible = true;
            _isRootOverviewVisible = false;

            bool showBack = _isCursorFlowActive || _navigationStack.Count > 1;
            _popupWindow.ShowNestedFolder(subFolder, showBack, BuildBreadcrumbTitle(subFolder.FolderName));
            RaiseVisibilityChanged();
        }

        private void OnPopupBackToRootOverviewRequested(object sender, EventArgs e)
        {
            if (_disposed || _popupWindow == null)
            {
                return;
            }

            while (_navigationStack.Count > 1)
            {
                _navigationStack.RemoveAt(_navigationStack.Count - 1);
                string parentId = _navigationStack[_navigationStack.Count - 1];
                FolderSnapshot parentFolder = FindFolderInCacheOrCurrent(parentId);
                if (parentFolder != null)
                {
                    _activeFolderId = parentFolder.Id;
                    _isPanelVisible = true;
                    _isRootOverviewVisible = false;
                    bool showBack = _isCursorFlowActive || _navigationStack.Count > 1;
                    _popupWindow.ShowNestedFolder(parentFolder, showBack, BuildBreadcrumbTitle(parentFolder.FolderName));
                    RaiseVisibilityChanged();
                    return;
                }
            }

            _navigationStack.Clear();
            if (!_isCursorFlowActive)
            {
                Hide();
                return;
            }
            _currentTopLevelFolder = null;
            _activeFolderId = null;
            _isPanelVisible = true;
            _isRootOverviewVisible = true;
            _isCursorFlowActive = true;
            _popupWindow.ShowRootOverview(_cachedAllFolders, _lastCursorPx, _lastCursorMonitorInfo);
            RaiseVisibilityChanged();
        }

        private string BuildBreadcrumbTitle(string fallbackName)
        {
            if (_navigationStack.Count == 0)
            {
                return fallbackName ?? string.Empty;
            }

            List<string> parts = new List<string>(_navigationStack.Count);
            for (int i = 0; i < _navigationStack.Count; i++)
            {
                FolderSnapshot found = FindFolderInCacheOrCurrent(_navigationStack[i]);
                if (found != null && !string.IsNullOrEmpty(found.FolderName))
                {
                    parts.Add(found.FolderName);
                }
            }
            if (parts.Count == 0)
            {
                return fallbackName ?? string.Empty;
            }
            return string.Join(" / ", parts.ToArray());
        }

        private FolderSnapshot FindFolderInCacheOrCurrent(string folderId)
        {
            FolderSnapshot match = FolderSnapshot.FindByIdRecursive(_cachedAllFolders, folderId);
            if (match != null)
            {
                return match;
            }
            if (_currentTopLevelFolder != null)
            {
                if (string.Equals(_currentTopLevelFolder.Id, folderId, StringComparison.OrdinalIgnoreCase))
                {
                    return _currentTopLevelFolder;
                }
                if (_currentTopLevelFolder.SubFolders != null)
                {
                    return FolderSnapshot.FindByIdRecursive(_currentTopLevelFolder.SubFolders, folderId);
                }
            }
            return null;
        }

        private void CacheAllFolders(IList<FolderSnapshot> folders)
        {
            _cachedAllFolders.Clear();
            if (folders != null)
            {
                for (int i = 0; i < folders.Count; i++)
                {
                    if (folders[i] != null)
                    {
                        _cachedAllFolders.Add(folders[i]);
                    }
                }
            }
        }

        private void ReportError(string message)
        {
            AppLogger.Warn(message);
            EventHandler<string> handler = LaunchErrorOccurred;
            if (handler != null)
            {
                handler(this, message);
            }
            else
            {
                MessageBox.Show(message, "任务栏文件夹", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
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
            _navigationStack.Clear();
            _currentTopLevelFolder = null;
            _isPanelVisible = false;
            _isRootOverviewVisible = false;
            _isCursorFlowActive = false;
            _activeFolderId = null;

            if (_popupWindow != null)
            {
                _popupWindow.ItemLaunchRequested -= OnPopupItemLaunchRequested;
                _popupWindow.OpenLocationRequested -= OnPopupOpenLocationRequested;
                _popupWindow.RunAsAdminRequested -= OnPopupRunAsAdminRequested;
                _popupWindow.RenameItemRequested -= OnPopupRenameItemRequested;
                _popupWindow.RemoveItemRequested -= OnPopupRemoveItemRequested;
                _popupWindow.AddAppsRequested -= OnPopupAddAppsRequested;
                _popupWindow.ExternalFilesDropped -= OnPopupExternalFilesDropped;
                _popupWindow.ItemsReorderedRequested -= OnPopupItemsReorderedRequested;
                _popupWindow.CreateFolderRequested -= OnPopupCreateFolderRequested;
                _popupWindow.OverviewFolderSelected -= OnPopupOverviewFolderSelected;
                _popupWindow.SubFolderSelected -= OnPopupSubFolderSelected;
                _popupWindow.BackToRootOverviewRequested -= OnPopupBackToRootOverviewRequested;
                _popupWindow.OverviewRenameFolderRequested -= OnPopupOverviewRenameFolderRequested;
                _popupWindow.OverviewChangeIconRequested -= OnPopupOverviewChangeIconRequested;
                _popupWindow.OverviewResetIconRequested -= OnPopupOverviewResetIconRequested;
                _popupWindow.OverviewPinFolderRequested -= OnPopupOverviewPinFolderRequested;
                _popupWindow.OverviewOpenFolderRequested -= OnPopupOverviewOpenFolderRequested;
                _popupWindow.OverviewDeleteFolderRequested -= OnPopupOverviewDeleteFolderRequested;
                _popupWindow.ClosedByUserOrFocusLoss -= OnPopupClosedByUserOrFocusLoss;
                try
                {
                    _popupWindow.Close();
                }
                catch
                {
                    // Ignore window close errors during shutdown.
                }
                _popupWindow = null;
            }
        }
    }
}
