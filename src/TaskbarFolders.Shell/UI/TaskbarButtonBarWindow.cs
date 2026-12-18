using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using TaskbarFolders.Data.Models;
using TaskbarFolders.Shell.Interop;
using TaskbarFolders.Shell.Models;
using TaskbarFolders.Shell.Rendering;
using TaskbarFolders.Shell.Theme;

namespace TaskbarFolders.Shell.UI
{
    /// <summary>
    /// Compact borderless topmost tool window docked against the Windows taskbar,
    /// rendering folder shortcut buttons, tooltips, context menus, and drag-reorder support.
    /// </summary>
    public sealed class TaskbarButtonBarWindow : Window
    {
        private const string FolderDragDataFormat = "TaskbarFolders_FolderId_v1";
        private const double ButtonSizeDip = 36.0;
        private const double IconSizeDip = 24.0;

        private readonly FolderIconLoader _iconLoader;
        private readonly Border _containerBorder;
        private readonly StackPanel _buttonsPanel;
        private readonly List<FolderSnapshot> _folders = new List<FolderSnapshot>();
        private readonly Dictionary<string, Button> _buttonsById = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);

        private string _activeFolderId;
        private TaskbarGeometry _lastGeometry;
        private HwndSource _hwndSource;
        private double _currentDpiScaleX = 1.0;
        private double _currentDpiScaleY = 1.0;
        private ButtonBarMode _barMode = ButtonBarMode.FloatingAboveTaskbar;
        private bool _isSuppressed;
        private Point _lastComputedPositionPx;
        private Point _dragStartPoint;
        private string _dragSourceFolderId;
        private bool _isDragging;
        private ThemePalette _palette;
        private bool _enableAcrylic = true;
        private bool _isAcrylicActive;
        private bool _forceAcrylicUnavailableForTest;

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

        public TaskbarButtonBarWindow(FolderIconLoader iconLoader)
        {
            _iconLoader = iconLoader ?? new FolderIconLoader();

            Title = "TaskbarFolders_ButtonBar";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            ShowActivated = false;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            ApplyDpiRenderingOptions(1.0);

            _buttonsPanel = new StackPanel();
            _buttonsPanel.Orientation = Orientation.Horizontal;

            _containerBorder = new Border();
            _containerBorder.CornerRadius = new CornerRadius(8);
            _containerBorder.BorderThickness = new Thickness(1);
            _containerBorder.Padding = new Thickness(3);
            _containerBorder.Margin = new Thickness(8);
            _containerBorder.Child = _buttonsPanel;
            _containerBorder.ContextMenu = BuildBarContextMenu();
            _containerBorder.Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 8,
                ShadowDepth = 1,
                Opacity = 0.22
            };

            _palette = TaskbarGeometryHelper.IsSystemAppsLightTheme()
                ? ThemePalette.CreateLight(false)
                : ThemePalette.CreateDark(false);

            ApplyThemeColors();
            Content = _containerBorder;

            SizeChanged += delegate
            {
                if (IsVisible && _lastGeometry != null)
                {
                    ApplyWindowPosition(_lastGeometry);
                    ApplyBackdrop();
                }
            };
        }

        public bool IsBarVisible
        {
            get { return IsVisible; }
        }

        public bool IsSuppressedForTest
        {
            get { return _isSuppressed; }
        }

        public Orientation CurrentOrientationForTest
        {
            get { return _buttonsPanel.Orientation; }
        }

        public Point LastComputedPositionPxForTest
        {
            get { return _lastComputedPositionPx; }
        }

        public double CurrentDpiScaleXForTest
        {
            get { return _currentDpiScaleX; }
        }

        public TextFormattingMode CurrentTextFormattingModeForTest
        {
            get { return TextOptions.GetTextFormattingMode(this); }
        }

        public ButtonBarMode CurrentBarMode
        {
            get { return _barMode; }
        }

        public void SetBarMode(ButtonBarMode mode)
        {
            if (_barMode == mode)
            {
                return;
            }
            _barMode = mode;
            ApplyThemeColors();

            if (_barMode == ButtonBarMode.Hidden || _isSuppressed || _folders.Count == 0)
            {
                if (IsVisible)
                {
                    Hide();
                }
                return;
            }

            EnsureButtonsBuilt();

            TaskbarGeometry geo = TaskbarGeometryHelper.QueryTaskbarGeometry();
            RepositionToTaskbar(geo);
            if (!IsVisible)
            {
                Show();
            }
            UpdateLayout();
            ApplyWindowPosition(geo);
            ApplyBackdrop();
            EnsureTopmost();
        }

        private void EnsureButtonsBuilt()
        {
            if (_buttonsPanel.Children.Count == _folders.Count)
            {
                return;
            }
            _buttonsById.Clear();
            _buttonsPanel.Children.Clear();
            for (int i = 0; i < _folders.Count; i++)
            {
                Button btn = BuildFolderButton(_folders[i]);
                _buttonsById[_folders[i].Id] = btn;
                _buttonsPanel.Children.Add(btn);
            }
        }

        public bool IsAcrylicActiveForTest
        {
            get { return _isAcrylicActive; }
        }

        public bool ForceAcrylicUnavailableForTest
        {
            get { return _forceAcrylicUnavailableForTest; }
            set
            {
                _forceAcrylicUnavailableForTest = value;
                if (IsVisible)
                {
                    ApplyBackdrop();
                }
            }
        }

        public Color CurrentBackgroundColorForTest
        {
            get
            {
                SolidColorBrush b = _containerBorder.Background as SolidColorBrush;
                return b != null ? b.Color : Colors.Transparent;
            }
        }

        public void ApplyAppearance(ThemePalette palette, bool enableAcrylic)
        {
            _palette = palette ?? (TaskbarGeometryHelper.IsSystemAppsLightTheme()
                ? ThemePalette.CreateLight(false)
                : ThemePalette.CreateDark(false));
            _enableAcrylic = enableAcrylic;

            ApplyThemeColors();

            foreach (KeyValuePair<string, Button> kvp in _buttonsById)
            {
                Button btn = kvp.Value;
                bool isActive = !string.IsNullOrEmpty(_activeFolderId) &&
                    string.Equals(kvp.Key, _activeFolderId, StringComparison.OrdinalIgnoreCase);
                btn.Template = CreateCompactButtonTemplate(_palette);
                UpdateButtonActiveAppearance(btn, isActive);
            }

            if (IsVisible)
            {
                ApplyBackdrop();
            }
        }

        public int GetButtonCount()
        {
            return _buttonsPanel.Children.Count;
        }

        public IList<string> GetDisplayedFolderIds()
        {
            List<string> ids = new List<string>(_folders.Count);
            for (int i = 0; i < _folders.Count; i++)
            {
                ids.Add(_folders[i].Id);
            }
            return ids;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                int exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
                exStyle |= NativeMethods.WS_EX_TOOLWINDOW;
                NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE, exStyle);

                _hwndSource = HwndSource.FromHwnd(hwnd);
                if (_hwndSource != null)
                {
                    _hwndSource.AddHook(WndProc);
                }

                MonitorDisplayInfo monInfo = TaskbarGeometryHelper.QueryMonitorInfoForWindow(hwnd);
                _currentDpiScaleX = monInfo.DpiScaleX;
                _currentDpiScaleY = monInfo.DpiScaleY;
                ApplyDpiRenderingOptions(_currentDpiScaleX);
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            if (_hwndSource != null)
            {
                _hwndSource.RemoveHook(WndProc);
                _hwndSource = null;
            }
            base.OnClosed(e);
        }

        public void SetSuppressed(bool suppressed)
        {
            if (_isSuppressed == suppressed)
            {
                return;
            }

            _isSuppressed = suppressed;
            IntPtr hwnd = new WindowInteropHelper(this).Handle;

            if (_isSuppressed)
            {
                if (hwnd != IntPtr.Zero)
                {
                    NativeMethods.SetWindowPos(
                        hwnd,
                        NativeMethods.HWND_NOTOPMOST,
                        0,
                        0,
                        0,
                        0,
                        NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE);
                }
                if (IsVisible)
                {
                    Hide();
                }
                return;
            }

            if (_folders.Count > 0 && _barMode != ButtonBarMode.Hidden)
            {
                EnsureButtonsBuilt();

                TaskbarGeometry geo = TaskbarGeometryHelper.QueryTaskbarGeometry();
                RepositionToTaskbar(geo);
                if (!IsVisible)
                {
                    Show();
                }
                UpdateLayout();
                ApplyWindowPosition(geo);
                ApplyBackdrop();
                EnsureTopmost();
            }
        }

        public void SimulateDpiChangedForTest(double dpiScaleX, double dpiScaleY)
        {
            _currentDpiScaleX = dpiScaleX > 0.1 ? dpiScaleX : 1.0;
            _currentDpiScaleY = dpiScaleY > 0.1 ? dpiScaleY : 1.0;
            ApplyDpiRenderingOptions(_currentDpiScaleX);
            if (_lastGeometry != null)
            {
                ApplyWindowPosition(_lastGeometry);
            }
            if (IsVisible)
            {
                ApplyBackdrop();
            }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_DPICHANGED)
            {
                long wp = wParam.ToInt64();
                double newScaleX = Math.Max(0.5, Math.Min(4.0, (wp & 0xFFFF) / 96.0));
                double newScaleY = Math.Max(0.5, Math.Min(4.0, ((wp >> 16) & 0xFFFF) / 96.0));
                _currentDpiScaleX = newScaleX;
                _currentDpiScaleY = newScaleY;
                ApplyDpiRenderingOptions(_currentDpiScaleX);

                Dispatcher.BeginInvoke(new Action(delegate
                {
                    TaskbarGeometry current = TaskbarGeometryHelper.QueryTaskbarGeometry();
                    RepositionToTaskbar(current);
                    if (IsVisible && !_isSuppressed)
                    {
                        ApplyBackdrop();
                    }
                }));
            }
            return IntPtr.Zero;
        }

        private void ApplyDpiRenderingOptions(double dpiScale)
        {
            TextFormattingMode mode = dpiScale > 1.05 ? TextFormattingMode.Ideal : TextFormattingMode.Display;
            TextOptions.SetTextFormattingMode(this, mode);
        }

        /// <summary>
        /// Rebuilds folder buttons and shows or hides the bar according to folder count.
        /// </summary>
        public void UpdateFolders(IList<FolderSnapshot> folders, string activeFolderId)
        {
            _activeFolderId = activeFolderId;
            _folders.Clear();
            _buttonsById.Clear();
            _buttonsPanel.Children.Clear();

            ApplyThemeColors();

            if (folders != null)
            {
                for (int i = 0; i < folders.Count; i++)
                {
                    if (folders[i] != null)
                    {
                        _folders.Add(folders[i]);
                    }
                }
            }

            if (_folders.Count == 0 || _barMode == ButtonBarMode.Hidden)
            {
                if (IsVisible)
                {
                    Hide();
                }
                return;
            }

            for (int i = 0; i < _folders.Count; i++)
            {
                Button btn = BuildFolderButton(_folders[i]);
                _buttonsById[_folders[i].Id] = btn;
                _buttonsPanel.Children.Add(btn);
            }

            TaskbarGeometry geo = TaskbarGeometryHelper.QueryTaskbarGeometry();
            RepositionToTaskbar(geo);

            if (_isSuppressed || _barMode == ButtonBarMode.Hidden)
            {
                if (IsVisible)
                {
                    Hide();
                }
                return;
            }

            if (!IsVisible)
            {
                Show();
            }

            UpdateLayout();
            ApplyWindowPosition(geo);
            ApplyBackdrop();
            EnsureTopmost();
        }

        /// <summary>
        /// Updates active button highlight without rebuilding button controls.
        /// </summary>
        public void SetActiveFolder(string activeFolderId)
        {
            _activeFolderId = activeFolderId;
            for (int i = 0; i < _folders.Count; i++)
            {
                Button btn;
                if (_buttonsById.TryGetValue(_folders[i].Id, out btn))
                {
                    bool isActive = !string.IsNullOrEmpty(_activeFolderId) &&
                        string.Equals(_folders[i].Id, _activeFolderId, StringComparison.OrdinalIgnoreCase);
                    btn.Tag = isActive ? "Active" : null;
                    UpdateButtonActiveAppearance(btn, isActive);
                }
            }
        }

        /// <summary>
        /// Updates orientation and docks the bar against the current taskbar edge.
        /// </summary>
        public void RepositionToTaskbar(TaskbarGeometry geo)
        {
            if (geo == null)
            {
                return;
            }

            _lastGeometry = geo;
            ApplyThemeColors();

            Orientation desiredOrientation =
                (geo.Edge == TaskbarEdge.Left || geo.Edge == TaskbarEdge.Right)
                ? Orientation.Vertical
                : Orientation.Horizontal;

            if (_buttonsPanel.Orientation != desiredOrientation)
            {
                _buttonsPanel.Orientation = desiredOrientation;
            }

            if (_folders.Count > 0 && _barMode != ButtonBarMode.Hidden)
            {
                UpdateLayout();
                ApplyWindowPosition(geo);
                if (IsVisible && !_isSuppressed)
                {
                    ApplyBackdrop();
                    EnsureTopmost();
                }
            }
        }

        /// <summary>
        /// Test helper that executes the exact click path for a folder button.
        /// </summary>
        public bool TriggerButtonClickForTest(string folderId)
        {
            for (int i = 0; i < _folders.Count; i++)
            {
                if (string.Equals(_folders[i].Id, folderId, StringComparison.OrdinalIgnoreCase))
                {
                    Button btn;
                    _buttonsById.TryGetValue(folderId, out btn);
                    EmitFolderClicked(_folders[i], btn);
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Test helper that executes the exact drag-reorder event path.
        /// </summary>
        public bool TriggerReorderForTest(string sourceFolderId, int targetIndex)
        {
            if (targetIndex < 0 || targetIndex >= _folders.Count)
            {
                return false;
            }
            string targetId = _folders[targetIndex].Id;
            return PerformReorder(sourceFolderId, targetId);
        }

        /// <summary>
        /// Test helper that triggers the context menu "从任务栏移除" action.
        /// </summary>
        public bool TriggerRemoveForTest(string folderId)
        {
            for (int i = 0; i < _folders.Count; i++)
            {
                if (string.Equals(_folders[i].Id, folderId, StringComparison.OrdinalIgnoreCase))
                {
                    RaiseFolderAction(RemoveFolderRequested, _folders[i]);
                    return true;
                }
            }
            return false;
        }

        public bool TriggerExternalFileDropForTest(string folderId, string[] filePaths)
        {
            if (string.IsNullOrEmpty(folderId) || filePaths == null || filePaths.Length == 0)
            {
                return false;
            }
            for (int i = 0; i < _folders.Count; i++)
            {
                if (string.Equals(_folders[i].Id, folderId, StringComparison.OrdinalIgnoreCase))
                {
                    EventHandler<FolderFilesDroppedEventArgs> handler = ExternalFilesDropped;
                    if (handler != null)
                    {
                        handler(this, new FolderFilesDroppedEventArgs(folderId, filePaths));
                    }
                    return true;
                }
            }
            return false;
        }

        public IList<string> GetButtonContextMenuHeadersForTest(string folderId)
        {
            List<string> headers = new List<string>();
            Button btn;
            if (!_buttonsById.TryGetValue(folderId, out btn) || btn.ContextMenu == null)
            {
                return headers;
            }
            for (int i = 0; i < btn.ContextMenu.Items.Count; i++)
            {
                MenuItem mi = btn.ContextMenu.Items[i] as MenuItem;
                if (mi != null && mi.Header != null)
                {
                    headers.Add(mi.Header.ToString());
                }
            }
            return headers;
        }

        public bool TryGetButtonMetrics(string folderId, out double widthDip, out string tooltip, out bool hasIcon)
        {
            widthDip = 0;
            tooltip = null;
            hasIcon = false;

            Button btn;
            if (!_buttonsById.TryGetValue(folderId, out btn))
            {
                return false;
            }

            widthDip = btn.ActualWidth > 0 ? btn.ActualWidth : btn.Width;
            tooltip = btn.ToolTip as string;
            Image img = btn.Content as Image;
            hasIcon = img != null && img.Source != null;
            return true;
        }

        private void ApplyThemeColors()
        {
            if (_palette == null)
            {
                _palette = TaskbarGeometryHelper.IsSystemAppsLightTheme()
                    ? ThemePalette.CreateLight(false)
                    : ThemePalette.CreateDark(false);
            }

            DropShadowEffect shadow = _containerBorder.Effect as DropShadowEffect;
            _containerBorder.Background = _palette.BarBackground;
            _containerBorder.BorderBrush = _palette.BarBorder;
            _containerBorder.BorderThickness = new Thickness(1);
            _containerBorder.CornerRadius = new CornerRadius(8);
            _containerBorder.Padding = new Thickness(3);
            if (shadow != null)
            {
                shadow.Opacity = _palette.ShadowOpacity;
            }
        }

        private void ApplyBackdrop()
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero || !IsVisible)
            {
                _isAcrylicActive = false;
                return;
            }

            double dpiX = _currentDpiScaleX > 0.1 ? _currentDpiScaleX : 1.0;
            double dpiY = _currentDpiScaleY > 0.1 ? _currentDpiScaleY : 1.0;
            MonitorDisplayInfo monInfo = TaskbarGeometryHelper.QueryMonitorInfoForWindow(hwnd);
            if (monInfo != null && monInfo.DpiScaleX > 0.1)
            {
                dpiX = monInfo.DpiScaleX;
                dpiY = monInfo.DpiScaleY;
                _currentDpiScaleX = dpiX;
                _currentDpiScaleY = dpiY;
            }
            else
            {
                PresentationSource source = PresentationSource.FromVisual(this);
                if (source != null && source.CompositionTarget != null)
                {
                    Matrix m = source.CompositionTarget.TransformToDevice;
                    dpiX = m.M11 > 0.1 ? m.M11 : dpiX;
                    dpiY = m.M22 > 0.1 ? m.M22 : dpiY;
                }
            }

            int wPx = (int)Math.Round((ActualWidth > 0 ? ActualWidth : 40) * dpiX);
            int hPx = (int)Math.Round((ActualHeight > 0 ? ActualHeight : 40) * dpiY);
            int radiusPx = (int)Math.Round(8.0 * dpiX);

            bool isLight = _palette != null ? _palette.IsLight : false;
            bool nextAcrylic = WindowBackdropHelper.TryApplyBackdrop(
                hwnd,
                _enableAcrylic,
                isLight,
                wPx,
                hPx,
                radiusPx,
                _forceAcrylicUnavailableForTest);

            _isAcrylicActive = nextAcrylic;
            Thickness targetMargin = nextAcrylic ? new Thickness(0) : new Thickness(8);
            if (_containerBorder.Margin != targetMargin)
            {
                _containerBorder.Margin = targetMargin;
            }
            DropShadowEffect shadow = _containerBorder.Effect as DropShadowEffect;
            if (shadow != null)
            {
                shadow.Opacity = nextAcrylic ? 0.0 : (_palette != null ? _palette.ShadowOpacity : 0.22);
            }
        }

        private Button BuildFolderButton(FolderSnapshot folder)
        {
            bool isActive = !string.IsNullOrEmpty(_activeFolderId) &&
                string.Equals(folder.Id, _activeFolderId, StringComparison.OrdinalIgnoreCase);

            Button btn = new Button();
            btn.Width = ButtonSizeDip;
            btn.Height = ButtonSizeDip;
            btn.Margin = new Thickness(2);
            btn.Padding = new Thickness(0);
            btn.ToolTip = folder.FolderName;
            btn.Focusable = false;
            btn.AllowDrop = true;
            btn.Tag = isActive ? "Active" : null;
            btn.Template = CreateCompactButtonTemplate(_palette);
            UpdateButtonActiveAppearance(btn, isActive);

            Image iconImg = new Image();
            iconImg.Width = IconSizeDip;
            iconImg.Height = IconSizeDip;
            iconImg.Stretch = Stretch.Uniform;
            RenderOptions.SetBitmapScalingMode(iconImg, BitmapScalingMode.HighQuality);
            iconImg.Source = _iconLoader.LoadFolderIcon(folder.IconPath);
            btn.Content = iconImg;

            btn.ContextMenu = BuildButtonContextMenu(folder);

            btn.Click += delegate
            {
                if (_isDragging)
                {
                    return;
                }
                EmitFolderClicked(folder, btn);
            };

            btn.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                _dragStartPoint = e.GetPosition(this);
                _dragSourceFolderId = folder.Id;
                _isDragging = false;
            };

            btn.PreviewMouseMove += delegate(object sender, MouseEventArgs e)
            {
                if (e.LeftButton != MouseButtonState.Pressed || string.IsNullOrEmpty(_dragSourceFolderId))
                {
                    return;
                }
                if (!string.Equals(_dragSourceFolderId, folder.Id, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                Point current = e.GetPosition(this);
                Vector diff = current - _dragStartPoint;
                if (Math.Abs(diff.X) >= SystemParameters.MinimumHorizontalDragDistance ||
                    Math.Abs(diff.Y) >= SystemParameters.MinimumVerticalDragDistance)
                {
                    _isDragging = true;
                    try
                    {
                        DataObject data = new DataObject(FolderDragDataFormat, folder.Id);
                        DragDrop.DoDragDrop(btn, data, DragDropEffects.Move);
                    }
                    finally
                    {
                        _isDragging = false;
                        _dragSourceFolderId = null;
                    }
                }
            };

            btn.DragOver += delegate(object sender, DragEventArgs e)
            {
                if (e.Data != null && e.Data.GetDataPresent(FolderDragDataFormat))
                {
                    e.Effects = DragDropEffects.Move;
                    btn.BorderBrush = new SolidColorBrush(Color.FromRgb(76, 165, 255));
                }
                else if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    e.Effects = DragDropEffects.Copy;
                    btn.BorderBrush = new SolidColorBrush(Color.FromRgb(76, 165, 255));
                }
                else
                {
                    e.Effects = DragDropEffects.None;
                }
                e.Handled = true;
            };

            btn.DragLeave += delegate
            {
                bool activeNow = string.Equals(_activeFolderId, folder.Id, StringComparison.OrdinalIgnoreCase);
                UpdateButtonActiveAppearance(btn, activeNow);
            };

            btn.Drop += delegate(object sender, DragEventArgs e)
            {
                bool activeNow = string.Equals(_activeFolderId, folder.Id, StringComparison.OrdinalIgnoreCase);
                UpdateButtonActiveAppearance(btn, activeNow);

                if (e.Data != null && e.Data.GetDataPresent(FolderDragDataFormat))
                {
                    string sourceId = e.Data.GetData(FolderDragDataFormat) as string;
                    PerformReorder(sourceId, folder.Id);
                    e.Handled = true;
                }
                else if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    string[] dropped = e.Data.GetData(DataFormats.FileDrop) as string[];
                    if (dropped != null && dropped.Length > 0)
                    {
                        EventHandler<FolderFilesDroppedEventArgs> handler = ExternalFilesDropped;
                        if (handler != null)
                        {
                            handler(this, new FolderFilesDroppedEventArgs(folder.Id, dropped));
                        }
                    }
                    e.Handled = true;
                }
            };

            return btn;
        }

        private ContextMenu BuildBarContextMenu()
        {
            ContextMenu menu = new ContextMenu();
            MenuItem createItem = new MenuItem { Header = "新建文件夹" };
            createItem.Click += delegate
            {
                EventHandler handler = CreateFolderRequested;
                if (handler != null)
                {
                    handler(this, EventArgs.Empty);
                }
            };
            menu.Items.Add(createItem);
            return menu;
        }

        private ContextMenu BuildButtonContextMenu(FolderSnapshot folder)
        {
            ContextMenu menu = new ContextMenu();

            MenuItem createItem = new MenuItem { Header = "新建文件夹" };
            createItem.Click += delegate
            {
                EventHandler handler = CreateFolderRequested;
                if (handler != null)
                {
                    handler(this, EventArgs.Empty);
                }
            };

            MenuItem renameItem = new MenuItem { Header = "重命名" };
            renameItem.Click += delegate { RaiseFolderAction(RenameFolderRequested, folder); };

            MenuItem iconItem = new MenuItem { Header = "更换图标" };
            iconItem.Click += delegate { RaiseFolderAction(ChangeIconRequested, folder); };

            MenuItem resetIconItem = new MenuItem { Header = "恢复默认图标" };
            resetIconItem.IsEnabled = !string.IsNullOrEmpty(folder.IconPath);
            resetIconItem.Click += delegate { RaiseFolderAction(ResetIconRequested, folder); };

            MenuItem openItem = new MenuItem { Header = "打开文件夹" };
            openItem.Click += delegate { RaiseFolderAction(OpenFolderRequested, folder); };

            MenuItem pinItem = new MenuItem { Header = "固定到任务栏..." };
            pinItem.Click += delegate { RaiseFolderAction(PinFolderToTaskbarRequested, folder); };

            MenuItem removeItem = new MenuItem { Header = "从任务栏移除" };
            removeItem.Click += delegate { RaiseFolderAction(RemoveFolderRequested, folder); };

            MenuItem deleteItem = new MenuItem { Header = "删除文件夹..." };
            deleteItem.Click += delegate { RaiseFolderAction(DeleteFolderRequested, folder); };

            menu.Items.Add(createItem);
            menu.Items.Add(new Separator());
            menu.Items.Add(renameItem);
            menu.Items.Add(iconItem);
            menu.Items.Add(resetIconItem);
            menu.Items.Add(openItem);
            menu.Items.Add(pinItem);
            menu.Items.Add(new Separator());
            menu.Items.Add(removeItem);
            menu.Items.Add(deleteItem);
            return menu;
        }

        private bool PerformReorder(string sourceId, string targetId)
        {
            if (string.IsNullOrEmpty(sourceId) || string.IsNullOrEmpty(targetId) ||
                string.Equals(sourceId, targetId, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            int srcIndex = -1;
            int dstIndex = -1;
            for (int i = 0; i < _folders.Count; i++)
            {
                if (string.Equals(_folders[i].Id, sourceId, StringComparison.OrdinalIgnoreCase))
                {
                    srcIndex = i;
                }
                if (string.Equals(_folders[i].Id, targetId, StringComparison.OrdinalIgnoreCase))
                {
                    dstIndex = i;
                }
            }

            if (srcIndex < 0 || dstIndex < 0 || srcIndex == dstIndex)
            {
                return false;
            }

            List<string> orderedIds = new List<string>(_folders.Count);
            for (int i = 0; i < _folders.Count; i++)
            {
                orderedIds.Add(_folders[i].Id);
            }

            string moved = orderedIds[srcIndex];
            orderedIds.RemoveAt(srcIndex);
            orderedIds.Insert(dstIndex, moved);

            EventHandler<IList<string>> handler = FoldersReorderedRequested;
            if (handler != null)
            {
                handler(this, orderedIds);
            }
            return true;
        }

        private void EmitFolderClicked(FolderSnapshot folder, Button btn)
        {
            FolderAnchorInfo anchor = BuildAnchorInfo(folder, btn);
            EventHandler<FolderButtonClickedEventArgs> handler = FolderButtonClicked;
            if (handler != null)
            {
                handler(this, new FolderButtonClickedEventArgs(folder, anchor));
            }
        }

        private FolderAnchorInfo BuildAnchorInfo(FolderSnapshot folder, Button btn)
        {
            TaskbarGeometry geo = _lastGeometry ?? TaskbarGeometryHelper.QueryTaskbarGeometry();
            double dpiX = _currentDpiScaleX > 0.1 ? _currentDpiScaleX : 1.0;
            double dpiY = _currentDpiScaleY > 0.1 ? _currentDpiScaleY : 1.0;

            PresentationSource source = PresentationSource.FromVisual(this);
            if (source != null && source.CompositionTarget != null)
            {
                Matrix m = source.CompositionTarget.TransformToDevice;
                dpiX = m.M11 > 0.1 ? m.M11 : dpiX;
                dpiY = m.M22 > 0.1 ? m.M22 : dpiY;
            }

            Rect screenPx;
            if (btn != null && PresentationSource.FromVisual(btn) != null)
            {
                double w = btn.ActualWidth > 0 ? btn.ActualWidth : ButtonSizeDip;
                double h = btn.ActualHeight > 0 ? btn.ActualHeight : ButtonSizeDip;
                Point topLeftPx = btn.PointToScreen(new Point(0, 0));
                Point bottomRightPx = btn.PointToScreen(new Point(w, h));
                screenPx = new Rect(
                    topLeftPx.X,
                    topLeftPx.Y,
                    Math.Max(1.0, bottomRightPx.X - topLeftPx.X),
                    Math.Max(1.0, bottomRightPx.Y - topLeftPx.Y));
            }
            else
            {
                screenPx = new Rect(Left * dpiX, Top * dpiY, ButtonSizeDip * dpiX, ButtonSizeDip * dpiY);
            }

            Point btnCenterPx = new Point(
                screenPx.Left + (screenPx.Width / 2.0),
                screenPx.Top + (screenPx.Height / 2.0));
            MonitorDisplayInfo monInfo = TaskbarGeometryHelper.QueryMonitorInfoForPointPx(btnCenterPx);
            if (monInfo != null && monInfo.DpiScaleX > 0.1 && monInfo.DpiScaleY > 0.1)
            {
                dpiX = monInfo.DpiScaleX;
                dpiY = monInfo.DpiScaleY;
            }

            Rect boundsDip = new Rect(
                screenPx.Left / dpiX,
                screenPx.Top / dpiY,
                screenPx.Width / dpiX,
                screenPx.Height / dpiY);

            FolderAnchorInfo anchor = new FolderAnchorInfo();
            anchor.FolderId = folder.Id;
            anchor.FolderName = folder.FolderName;
            anchor.ButtonScreenBoundsPx = screenPx;
            anchor.ButtonBoundsDip = boundsDip;
            anchor.TaskbarBoundsPx = geo.TaskbarRectPx;
            anchor.MonitorBoundsPx = (monInfo != null && monInfo.MonitorRectPx.Width > 0) ? monInfo.MonitorRectPx : geo.MonitorRectPx;
            anchor.MonitorWorkAreaPx = (monInfo != null && monInfo.WorkAreaRectPx.Width > 0) ? monInfo.WorkAreaRectPx : geo.WorkAreaRectPx;
            anchor.TaskbarEdge = geo.Edge;
            anchor.DpiScaleX = dpiX;
            anchor.DpiScaleY = dpiY;
            return anchor;
        }

        private void ApplyWindowPosition(TaskbarGeometry geo)
        {
            double dpiX = _currentDpiScaleX > 0.1 ? _currentDpiScaleX : 1.0;
            double dpiY = _currentDpiScaleY > 0.1 ? _currentDpiScaleY : 1.0;
            if (geo != null && geo.MonitorDpiScaleX > 0.1 && geo.MonitorDpiScaleY > 0.1)
            {
                dpiX = geo.MonitorDpiScaleX;
                dpiY = geo.MonitorDpiScaleY;
            }
            else
            {
                PresentationSource source = PresentationSource.FromVisual(this);
                if (source != null && source.CompositionTarget != null)
                {
                    Matrix m = source.CompositionTarget.TransformToDevice;
                    dpiX = m.M11 > 0.1 ? m.M11 : dpiX;
                    dpiY = m.M22 > 0.1 ? m.M22 : dpiY;
                }
            }
            _currentDpiScaleX = dpiX;
            _currentDpiScaleY = dpiY;

            double wDip = ActualWidth > 0 ? ActualWidth : DesiredSize.Width;
            double hDip = ActualHeight > 0 ? ActualHeight : DesiredSize.Height;
            if (wDip <= 1)
            {
                wDip = (_buttonsPanel.Orientation == Orientation.Horizontal)
                    ? (_folders.Count * (ButtonSizeDip + 4) + 8)
                    : (ButtonSizeDip + 12);
            }
            if (hDip <= 1)
            {
                hDip = (_buttonsPanel.Orientation == Orientation.Vertical)
                    ? (_folders.Count * (ButtonSizeDip + 4) + 8)
                    : (ButtonSizeDip + 12);
            }

            Point posPx = TaskbarGeometryHelper.ComputeDockedWindowPositionPx(
                geo,
                wDip,
                hDip,
                dpiX,
                dpiY);
            _lastComputedPositionPx = posPx;

            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                NativeMethods.SetWindowPos(
                    hwnd,
                    (_isSuppressed || _barMode == ButtonBarMode.Hidden) ? NativeMethods.HWND_NOTOPMOST : NativeMethods.HWND_TOPMOST,
                    (int)Math.Round(posPx.X),
                    (int)Math.Round(posPx.Y),
                    0,
                    0,
                    NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOSIZE);
            }
            else
            {
                double dipLeft = posPx.X / dpiX;
                double dipTop = posPx.Y / dpiY;
                if (double.IsNaN(Left) || Math.Abs(Left - dipLeft) > 0.5)
                {
                    Left = dipLeft;
                }
                if (double.IsNaN(Top) || Math.Abs(Top - dipTop) > 0.5)
                {
                    Top = dipTop;
                }
            }
        }

        public void EnsureTopmost()
        {
            if (_isSuppressed || _barMode == ButtonBarMode.Hidden)
            {
                return;
            }
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                NativeMethods.SetWindowPos(
                    hwnd,
                    NativeMethods.HWND_TOPMOST,
                    0,
                    0,
                    0,
                    0,
                    NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE);
            }
        }

        private void UpdateButtonActiveAppearance(Button btn, bool isActive)
        {
            if (isActive && _palette != null)
            {
                btn.BorderBrush = _palette.SelectedBorder;
                btn.Background = _palette.SelectedBackground;
            }
            else
            {
                btn.BorderBrush = Brushes.Transparent;
                btn.Background = Brushes.Transparent;
            }
        }

        private static ControlTemplate CreateCompactButtonTemplate(ThemePalette palette)
        {
            ThemePalette p = palette ?? ThemePalette.CreateDark(false);
            ControlTemplate template = new ControlTemplate(typeof(Button));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
            border.Name = "BtnBorder";
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            border.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderBrushProperty, new Binding("BorderBrush") { RelativeSource = RelativeSource.TemplatedParent });

            FrameworkElementFactory presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(presenter);

            template.VisualTree = border;

            Trigger hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, p.HoverBackground, "BtnBorder"));
            hoverTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, p.HoverBorder, "BtnBorder"));

            Trigger pressTrigger = new Trigger { Property = Button.IsPressedProperty, Value = true };
            pressTrigger.Setters.Add(new Setter(Border.BackgroundProperty, p.PressedBackground, "BtnBorder"));
            pressTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, p.PressedBorder, "BtnBorder"));

            template.Triggers.Add(hoverTrigger);
            template.Triggers.Add(pressTrigger);
            return template;
        }

        private void RaiseFolderAction(EventHandler<FolderSnapshot> handler, FolderSnapshot folder)
        {
            if (handler != null)
            {
                handler(this, folder);
            }
        }
    }
}
