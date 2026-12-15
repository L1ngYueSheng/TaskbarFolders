using System;
using System.Collections.Generic;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using TaskbarFolders.Data.Diagnostics;
using TaskbarFolders.Data.Models;
using TaskbarFolders.Shell.Interop;
using TaskbarFolders.Shell.Models;
using TaskbarFolders.Shell.Rendering;
using TaskbarFolders.Shell.Theme;
using TaskbarFolders.Shell.UI;

namespace TaskbarFolders.Shell.Host
{
    /// <summary>
    /// Real TF-03 taskbar UI host managing the docked TaskbarButtonBarWindow,
    /// geometry tracking across display/taskbar changes, and Explorer restart recovery.
    /// </summary>
    public sealed class TaskbarButtonBarHost : ITaskbarUiHost
    {
        private readonly FolderIconLoader _iconLoader = new FolderIconLoader();
        private readonly Dispatcher _dispatcher;
        private DesktopSuppressionDetector _suppressionDetector = new DesktopSuppressionDetector();

        private TaskbarButtonBarWindow _barWindow;
        private DispatcherTimer _geometryTimer;
        private DispatcherTimer _settleTimer;
        private TaskbarGeometry _lastGeometry;
        private IList<FolderSnapshot> _currentFolders = new List<FolderSnapshot>();
        private string _activeFolderId;
        private ThemePalette _palette;
        private ButtonBarMode _barMode = ButtonBarMode.FloatingAboveTaskbar;
        private bool _enableAcrylic = true;
        private bool _isOverlaySuppressed;
        private int _rebuildCount;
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

        public TaskbarButtonBarHost()
            : this(Dispatcher.CurrentDispatcher)
        {
        }

        public TaskbarButtonBarHost(Dispatcher dispatcher)
        {
            _dispatcher = dispatcher ?? Dispatcher.CurrentDispatcher;
        }

        public int RebuildCount
        {
            get { return _rebuildCount; }
        }

        public bool IsBarVisible
        {
            get { return _barWindow != null && _barWindow.IsBarVisible; }
        }

        public int ButtonCount
        {
            get { return _barWindow != null ? _barWindow.GetButtonCount() : 0; }
        }

        public bool IsOverlaySuppressed
        {
            get { return _isOverlaySuppressed; }
        }

        public DesktopSuppressionDetector SuppressionDetectorForTest
        {
            get { return _suppressionDetector; }
            set { _suppressionDetector = value ?? new DesktopSuppressionDetector(); }
        }

        public IntPtr BarWindowHandle
        {
            get
            {
                if (_barWindow == null)
                {
                    return IntPtr.Zero;
                }
                return new WindowInteropHelper(_barWindow).Handle;
            }
        }

        public TaskbarButtonBarWindow BarWindowForTest
        {
            get { return _barWindow; }
        }

        public void Initialize()
        {
            if (_disposed)
            {
                return;
            }

            CreateBarWindow();
            _lastGeometry = TaskbarGeometryHelper.QueryTaskbarGeometry();

            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

            _geometryTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher);
            _geometryTimer.Interval = TimeSpan.FromMilliseconds(500);
            _geometryTimer.Tick += OnGeometryTimerTick;
            _geometryTimer.Start();

            EvaluateDisplayAndSuppression(false);
            AppLogger.Info("TaskbarButtonBarHost initialized (docked topmost button bar mode).");
        }

        public void SetBarMode(ButtonBarMode mode)
        {
            _barMode = mode;
            if (_barWindow != null)
            {
                _barWindow.SetBarMode(mode);
            }
        }

        public void ApplyAppearance(ThemePalette palette, bool enableAcrylic)
        {
            _palette = palette;
            _enableAcrylic = enableAcrylic;
            if (_barWindow != null)
            {
                _barWindow.ApplyAppearance(palette, enableAcrylic);
            }
        }

        public void UpdateFolders(IList<FolderSnapshot> folders)
        {
            if (_disposed)
            {
                return;
            }

            _currentFolders = folders != null ? new List<FolderSnapshot>(folders) : new List<FolderSnapshot>();
            if (_barWindow == null)
            {
                CreateBarWindow();
            }

            _iconLoader.ClearCache();
            _barWindow.SetSuppressed(_isOverlaySuppressed);
            _barWindow.UpdateFolders(_currentFolders, _activeFolderId);
            EvaluateDisplayAndSuppression(false);
        }

        public void SetActiveFolder(string activeFolderId)
        {
            _activeFolderId = activeFolderId;
            if (_barWindow != null)
            {
                _barWindow.SetActiveFolder(activeFolderId);
            }
        }

        public void RebuildAfterExplorerRestart()
        {
            if (_disposed)
            {
                return;
            }

            _rebuildCount++;
            DestroyBarWindow();
            CreateBarWindow();
            _lastGeometry = TaskbarGeometryHelper.QueryTaskbarGeometry();
            _barWindow.SetSuppressed(_isOverlaySuppressed);
            _barWindow.UpdateFolders(_currentFolders, _activeFolderId);

            // Explorer may still be laying out Shell_TrayWnd right after TaskbarCreated; schedule one follow-up pass.
            ScheduleSettleReposition();

            AppLogger.Info(string.Format("Taskbar UI host rebuilt (count={0}).", _rebuildCount));
        }

        public void OnDisplayOrTaskbarChanged()
        {
            if (_disposed || _barWindow == null)
            {
                return;
            }

            EvaluateDisplayAndSuppression(true);
        }

        public void RefreshSuppressionStateForTest()
        {
            if (_disposed || _barWindow == null)
            {
                return;
            }
            EvaluateDisplayAndSuppression(false);
        }

        public void OnActivated()
        {
            AppLogger.Info("TaskbarButtonBarHost received activation request.");
            if (_disposed || _barWindow == null)
            {
                return;
            }
            EvaluateDisplayAndSuppression(true);
            if (_currentFolders.Count > 0 && !_isOverlaySuppressed && _barMode != ButtonBarMode.Hidden)
            {
                if (!_barWindow.IsVisible)
                {
                    _barWindow.Show();
                }
                _barWindow.EnsureTopmost();
            }
        }

        public IList<string> GetDisplayedFolderIds()
        {
            return _barWindow != null ? _barWindow.GetDisplayedFolderIds() : new List<string>();
        }

        public bool TryGetButtonMetrics(string folderId, out double widthDip, out string tooltip, out bool hasIcon)
        {
            widthDip = 0;
            tooltip = null;
            hasIcon = false;
            return _barWindow != null && _barWindow.TryGetButtonMetrics(folderId, out widthDip, out tooltip, out hasIcon);
        }

        public bool TriggerButtonClickForTest(string folderId)
        {
            return _barWindow != null && _barWindow.TriggerButtonClickForTest(folderId);
        }

        public bool TriggerReorderForTest(string sourceFolderId, int targetIndex)
        {
            return _barWindow != null && _barWindow.TriggerReorderForTest(sourceFolderId, targetIndex);
        }

        public bool TriggerRemoveForTest(string folderId)
        {
            return _barWindow != null && _barWindow.TriggerRemoveForTest(folderId);
        }

        public IList<string> GetButtonContextMenuHeadersForTest(string folderId)
        {
            return _barWindow != null ? _barWindow.GetButtonContextMenuHeadersForTest(folderId) : new List<string>();
        }

        public bool TriggerExternalFileDropForTest(string folderId, string[] filePaths)
        {
            return _barWindow != null && _barWindow.TriggerExternalFileDropForTest(folderId, filePaths);
        }

        private void CreateBarWindow()
        {
            _barWindow = new TaskbarButtonBarWindow(_iconLoader);
            if (_palette != null)
            {
                _barWindow.ApplyAppearance(_palette, _enableAcrylic);
            }
            _barWindow.SetBarMode(_barMode);
            _barWindow.SetSuppressed(_isOverlaySuppressed);
            _barWindow.FolderButtonClicked += OnWindowFolderButtonClicked;
            _barWindow.FoldersReorderedRequested += OnWindowFoldersReorderedRequested;
            _barWindow.ExternalFilesDropped += OnWindowExternalFilesDropped;
            _barWindow.CreateFolderRequested += OnWindowCreateFolderRequested;
            _barWindow.PinFolderToTaskbarRequested += OnWindowPinFolderToTaskbarRequested;
            _barWindow.RenameFolderRequested += OnWindowRenameFolderRequested;
            _barWindow.ChangeIconRequested += OnWindowChangeIconRequested;
            _barWindow.ResetIconRequested += OnWindowResetIconRequested;
            _barWindow.OpenFolderRequested += OnWindowOpenFolderRequested;
            _barWindow.RemoveFolderRequested += OnWindowRemoveFolderRequested;
            _barWindow.DeleteFolderRequested += OnWindowDeleteFolderRequested;
        }

        private void DestroyBarWindow()
        {
            if (_barWindow != null)
            {
                _barWindow.FolderButtonClicked -= OnWindowFolderButtonClicked;
                _barWindow.FoldersReorderedRequested -= OnWindowFoldersReorderedRequested;
                _barWindow.ExternalFilesDropped -= OnWindowExternalFilesDropped;
                _barWindow.CreateFolderRequested -= OnWindowCreateFolderRequested;
                _barWindow.PinFolderToTaskbarRequested -= OnWindowPinFolderToTaskbarRequested;
                _barWindow.RenameFolderRequested -= OnWindowRenameFolderRequested;
                _barWindow.ChangeIconRequested -= OnWindowChangeIconRequested;
                _barWindow.ResetIconRequested -= OnWindowResetIconRequested;
                _barWindow.OpenFolderRequested -= OnWindowOpenFolderRequested;
                _barWindow.RemoveFolderRequested -= OnWindowRemoveFolderRequested;
                _barWindow.DeleteFolderRequested -= OnWindowDeleteFolderRequested;
                try
                {
                    _barWindow.Close();
                }
                catch
                {
                    // Ignore window close errors during teardown or Explorer restart.
                }
                _barWindow = null;
            }
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            if (_disposed)
            {
                return;
            }
            _dispatcher.BeginInvoke(new Action(OnDisplayOrTaskbarChanged));
        }

        private void OnGeometryTimerTick(object sender, EventArgs e)
        {
            if (_disposed || _barWindow == null)
            {
                return;
            }

            EvaluateDisplayAndSuppression(false);
        }

        private void EvaluateDisplayAndSuppression(bool forceReposition)
        {
            if (_disposed || _barWindow == null)
            {
                return;
            }

            TaskbarGeometry current = TaskbarGeometryHelper.QueryTaskbarGeometry();
            DesktopSuppressionState state = _suppressionDetector.Evaluate(current);
            bool nextSuppressed = state != null && state.ShouldSuppressOverlay;

            if (nextSuppressed != _isOverlaySuppressed)
            {
                _isOverlaySuppressed = nextSuppressed;
                AppLogger.Info(string.Format(
                    "Overlay suppression changed: Suppressed={0}, Reason={1}",
                    _isOverlaySuppressed,
                    state != null ? state.Reason : "None"));
                _barWindow.SetSuppressed(_isOverlaySuppressed);
                EventHandler<bool> handler = OverlaySuppressionChanged;
                if (handler != null)
                {
                    handler(this, _isOverlaySuppressed);
                }
            }

            bool geometryChanged = _lastGeometry == null || !_lastGeometry.Equals(current);
            if (geometryChanged || forceReposition)
            {
                _lastGeometry = current;
                if (!_isOverlaySuppressed && _barMode != ButtonBarMode.Hidden && _currentFolders.Count > 0)
                {
                    _barWindow.RepositionToTaskbar(current);
                }
            }
        }

        private void ScheduleSettleReposition()
        {
            if (_settleTimer != null)
            {
                _settleTimer.Stop();
                _settleTimer = null;
            }

            _settleTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher);
            _settleTimer.Interval = TimeSpan.FromMilliseconds(400);
            _settleTimer.Tick += delegate
            {
                if (_settleTimer != null)
                {
                    _settleTimer.Stop();
                    _settleTimer = null;
                }
                OnDisplayOrTaskbarChanged();
            };
            _settleTimer.Start();
        }

        private void OnWindowFolderButtonClicked(object sender, FolderButtonClickedEventArgs e)
        {
            EventHandler<FolderButtonClickedEventArgs> handler = FolderButtonClicked;
            if (handler != null)
            {
                handler(this, e);
            }
        }

        private void OnWindowFoldersReorderedRequested(object sender, IList<string> orderedIds)
        {
            EventHandler<IList<string>> handler = FoldersReorderedRequested;
            if (handler != null)
            {
                handler(this, orderedIds);
            }
        }

        private void OnWindowExternalFilesDropped(object sender, FolderFilesDroppedEventArgs e)
        {
            EventHandler<FolderFilesDroppedEventArgs> handler = ExternalFilesDropped;
            if (handler != null)
            {
                handler(this, e);
            }
        }

        private void OnWindowCreateFolderRequested(object sender, EventArgs e)
        {
            EventHandler handler = CreateFolderRequested;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        private void OnWindowPinFolderToTaskbarRequested(object sender, FolderSnapshot folder)
        {
            EventHandler<FolderSnapshot> handler = PinFolderToTaskbarRequested;
            if (handler != null)
            {
                handler(this, folder);
            }
        }

        private void OnWindowRenameFolderRequested(object sender, FolderSnapshot folder)
        {
            EventHandler<FolderSnapshot> handler = RenameFolderRequested;
            if (handler != null)
            {
                handler(this, folder);
            }
        }

        private void OnWindowChangeIconRequested(object sender, FolderSnapshot folder)
        {
            EventHandler<FolderSnapshot> handler = ChangeIconRequested;
            if (handler != null)
            {
                handler(this, folder);
            }
        }

        private void OnWindowResetIconRequested(object sender, FolderSnapshot folder)
        {
            EventHandler<FolderSnapshot> handler = ResetIconRequested;
            if (handler != null)
            {
                handler(this, folder);
            }
        }

        private void OnWindowOpenFolderRequested(object sender, FolderSnapshot folder)
        {
            EventHandler<FolderSnapshot> handler = OpenFolderRequested;
            if (handler != null)
            {
                handler(this, folder);
            }
        }

        private void OnWindowRemoveFolderRequested(object sender, FolderSnapshot folder)
        {
            EventHandler<FolderSnapshot> handler = RemoveFolderRequested;
            if (handler != null)
            {
                handler(this, folder);
            }
        }

        private void OnWindowDeleteFolderRequested(object sender, FolderSnapshot folder)
        {
            EventHandler<FolderSnapshot> handler = DeleteFolderRequested;
            if (handler != null)
            {
                handler(this, folder);
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;

            try
            {
                SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            }
            catch
            {
                // Ignore if already detached.
            }

            if (_geometryTimer != null)
            {
                _geometryTimer.Stop();
                _geometryTimer = null;
            }

            if (_settleTimer != null)
            {
                _settleTimer.Stop();
                _settleTimer = null;
            }

            DestroyBarWindow();
            AppLogger.Info("TaskbarButtonBarHost disposed.");
        }
    }
}
