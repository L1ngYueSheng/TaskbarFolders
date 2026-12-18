using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using TaskbarFolders.Data.Models;
using TaskbarFolders.Launcher;
using TaskbarFolders.Launcher.Models;
using TaskbarFolders.Panel.Layout;
using TaskbarFolders.Panel.Models;
using TaskbarFolders.Panel.Rendering;
using TaskbarFolders.Shell.Interop;
using TaskbarFolders.Shell.Models;
using TaskbarFolders.Shell.Rendering;
using TaskbarFolders.Shell.Theme;

namespace TaskbarFolders.Panel.UI
{
    /// <summary>
    /// Single-instance borderless rounded popup window displaying an application shortcut grid
    /// anchored to the clicked taskbar folder button, supporting drag-add, drag-reorder, and rename.
    /// </summary>
    public sealed class FolderPopupWindow : Window
    {
        private const string ItemReorderDragFormat = "TaskbarFolders_ItemFileName_v1";
        private const double IconSizeDip = 48.0;
        public const int OpenAnimationMs = 120;
        public const int CloseAnimationMs = 100;

        private readonly ShellItemIconLoader _iconLoader;
        private readonly FolderIconLoader _folderIconLoader = new FolderIconLoader();
        private readonly IShortcutLauncher _launcher;
        private readonly Border _panelBorder;
        private readonly ScaleTransform _scaleTransform;
        private readonly TranslateTransform _translateTransform;
        private readonly Border _headerBorder;
        private readonly Button _backButton;
        private readonly TextBlock _headerTitleText;
        private readonly ScrollViewer _scrollViewer;
        private readonly UniformGrid _itemsGrid;
        private readonly TextBlock _emptyTextBlock;
        private readonly Border _footerBorder;
        private readonly Button _addAppButton;
        private readonly List<AppShortcutItem> _items = new List<AppShortcutItem>();
        private readonly List<ResolvedShortcut> _resolvedItems = new List<ResolvedShortcut>();
        private readonly List<FolderSnapshot> _allFolders = new List<FolderSnapshot>();
        private readonly List<FolderSnapshot> _subFolders = new List<FolderSnapshot>();
        private readonly List<Border> _tileBorders = new List<Border>();

        private FolderSnapshot _currentFolder;
        private FolderAnchorInfo _currentAnchor;
        private TaskbarGeometry _currentGeometry;
        private bool _isCursorAnchored;
        private Point _cursorAnchorPx;
        private MonitorDisplayInfo _cursorMonitorInfo;
        private bool _isRootOverviewMode;
        private bool _canNavigateBackToRoot;
        private HwndSource _hwndSource;
        private double _currentDpiScaleX = 1.0;
        private double _currentDpiScaleY = 1.0;
        private Point _lastComputedPositionPx;
        private ThemePalette _palette;
        private bool _enableAcrylic = true;
        private bool _enableAnimation = true;
        private double _maxPanelHeightDip = PanelPositionCalculator.MaxPanelHeightDip;
        private bool _isAcrylicActive;
        private bool _forceAcrylicUnavailableForTest;
        private int _animationGeneration;
        private int _showGeneration;
        private int _currentColumns = 4;
        private int _selectedIndex = -1;
        private int _pressedIndex = -1;
        private int _hoveredIndex = -1;
        private bool _suppressDeactivate;
        private bool _isContextMenuOpen;
        private int _modalDialogDepth;
        private IntPtr _mouseHookHandle = IntPtr.Zero;
        private NativeMethods.LowLevelMouseProc _mouseHookCallback;
        private bool _isHiding;

        private Point _dragStartPoint;
        private string _dragSourceFileName;
        private bool _isDraggingTile;

        public event EventHandler<AppShortcutItem> ItemLaunchRequested;
        public event EventHandler<AppShortcutItem> OpenLocationRequested;
        public event EventHandler<AppShortcutItem> RunAsAdminRequested;
        public event EventHandler<RenameItemRequestedEventArgs> RenameItemRequested;
        public event EventHandler<AppShortcutItem> RemoveItemRequested;
        public event EventHandler<string> AddAppsRequested;
        public event EventHandler<ExternalFilesDroppedEventArgs> ExternalFilesDropped;
        public event EventHandler<ItemsReorderedEventArgs> ItemsReorderedRequested;
        public event EventHandler CreateFolderRequested;
        public event EventHandler<FolderSnapshot> OverviewFolderSelected;
        public event EventHandler<FolderSnapshot> SubFolderSelected;
        public event EventHandler BackToRootOverviewRequested;
        public event EventHandler<FolderSnapshot> OverviewRenameFolderRequested;
        public event EventHandler<FolderSnapshot> OverviewChangeIconRequested;
        public event EventHandler<FolderSnapshot> OverviewResetIconRequested;
        public event EventHandler<FolderSnapshot> OverviewPinFolderRequested;
        public event EventHandler<FolderSnapshot> OverviewOpenFolderRequested;
        public event EventHandler<FolderSnapshot> OverviewDeleteFolderRequested;
        public event EventHandler ClosedByUserOrFocusLoss;

        public FolderPopupWindow(ShellItemIconLoader iconLoader)
            : this(iconLoader, null)
        {
        }

        public FolderPopupWindow(ShellItemIconLoader iconLoader, IShortcutLauncher launcher)
        {
            _iconLoader = iconLoader ?? new ShellItemIconLoader();
            _launcher = launcher;

            Title = "TaskbarFolders_PopupPanel";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Topmost = true;
            Focusable = true;
            AllowDrop = true;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            ApplyDpiRenderingOptions(1.0);

            _backButton = new Button();
            _backButton.Content = "← 返回";
            _backButton.FontSize = 12;
            _backButton.Padding = new Thickness(8, 3, 8, 3);
            _backButton.Margin = new Thickness(0, 0, 8, 0);
            _backButton.Cursor = Cursors.Hand;
            _backButton.Focusable = false;
            _backButton.Visibility = Visibility.Collapsed;
            _backButton.Click += delegate
            {
                RaiseBackToRootOverviewRequested();
            };

            _headerTitleText = new TextBlock();
            _headerTitleText.FontSize = 13;
            _headerTitleText.FontWeight = FontWeights.SemiBold;
            _headerTitleText.VerticalAlignment = VerticalAlignment.Center;
            _headerTitleText.TextTrimming = TextTrimming.CharacterEllipsis;

            Grid headerGrid = new Grid();
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(_backButton, 0);
            Grid.SetColumn(_headerTitleText, 1);
            headerGrid.Children.Add(_backButton);
            headerGrid.Children.Add(_headerTitleText);

            _headerBorder = new Border();
            _headerBorder.BorderThickness = new Thickness(0, 0, 0, 1);
            _headerBorder.Margin = new Thickness(0, 0, 0, 6);
            _headerBorder.Padding = new Thickness(0, 0, 0, 6);
            _headerBorder.Visibility = Visibility.Collapsed;
            _headerBorder.Child = headerGrid;

            _itemsGrid = new UniformGrid();
            _itemsGrid.HorizontalAlignment = HorizontalAlignment.Left;
            _itemsGrid.VerticalAlignment = VerticalAlignment.Top;

            _emptyTextBlock = new TextBlock();
            _emptyTextBlock.Text = "空文件夹，将应用快捷方式拖入此文件夹";
            _emptyTextBlock.FontSize = 13;
            _emptyTextBlock.TextWrapping = TextWrapping.Wrap;
            _emptyTextBlock.TextAlignment = TextAlignment.Center;
            _emptyTextBlock.HorizontalAlignment = HorizontalAlignment.Center;
            _emptyTextBlock.VerticalAlignment = VerticalAlignment.Center;
            _emptyTextBlock.Margin = new Thickness(24, 34, 24, 34);
            _emptyTextBlock.MaxWidth = 260;
            _emptyTextBlock.Visibility = Visibility.Collapsed;

            Grid contentHost = new Grid();
            contentHost.Children.Add(_itemsGrid);
            contentHost.Children.Add(_emptyTextBlock);

            _scrollViewer = new ScrollViewer();
            _scrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _scrollViewer.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            _scrollViewer.CanContentScroll = false;
            _scrollViewer.Focusable = false;
            _scrollViewer.MaxHeight = PanelPositionCalculator.MaxPanelHeightDip;
            _scrollViewer.Content = contentHost;

            _addAppButton = new Button();
            _addAppButton.Content = "+ 添加应用";
            _addAppButton.FontSize = 12;
            _addAppButton.Padding = new Thickness(10, 4, 10, 4);
            _addAppButton.Cursor = Cursors.Hand;
            _addAppButton.Focusable = false;
            _addAppButton.HorizontalAlignment = HorizontalAlignment.Right;
            _addAppButton.Click += delegate
            {
                if (_isRootOverviewMode)
                {
                    EventHandler createHandler = CreateFolderRequested;
                    if (createHandler != null)
                    {
                        createHandler(this, EventArgs.Empty);
                    }
                    return;
                }
                if (_currentFolder != null)
                {
                    EventHandler<string> handler = AddAppsRequested;
                    if (handler != null)
                    {
                        handler(this, _currentFolder.Id);
                    }
                }
            };

            _footerBorder = new Border();
            _footerBorder.BorderThickness = new Thickness(0, 1, 0, 0);
            _footerBorder.Margin = new Thickness(0, 6, 0, 0);
            _footerBorder.Padding = new Thickness(0, 6, 0, 0);
            _footerBorder.Child = _addAppButton;

            StackPanel outerStack = new StackPanel();
            outerStack.Orientation = Orientation.Vertical;
            outerStack.Children.Add(_headerBorder);
            outerStack.Children.Add(_scrollViewer);
            outerStack.Children.Add(_footerBorder);

            _scaleTransform = new ScaleTransform(1.0, 1.0);
            _translateTransform = new TranslateTransform(0.0, 0.0);
            TransformGroup tg = new TransformGroup();
            tg.Children.Add(_scaleTransform);
            tg.Children.Add(_translateTransform);

            _panelBorder = new Border();
            _panelBorder.CornerRadius = new CornerRadius(12);
            _panelBorder.BorderThickness = new Thickness(1);
            _panelBorder.Padding = new Thickness(PanelPositionCalculator.PanelPaddingDip);
            _panelBorder.Margin = new Thickness(12);
            _panelBorder.AllowDrop = true;
            _panelBorder.RenderTransformOrigin = new Point(0.5, 1.0);
            _panelBorder.RenderTransform = tg;
            _panelBorder.Child = outerStack;
            _panelBorder.Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 12,
                ShadowDepth = 2,
                Opacity = 0.24
            };

            _panelBorder.DragOver += OnPanelExternalDragOver;
            _panelBorder.DragLeave += OnPanelExternalDragLeave;
            _panelBorder.Drop += OnPanelExternalDrop;

            _palette = TaskbarGeometryHelper.IsSystemAppsLightTheme()
                ? ThemePalette.CreateLight(false)
                : ThemePalette.CreateDark(false);

            ApplyThemeColors();
            Content = _panelBorder;

            Deactivated += OnWindowDeactivated;
            PreviewKeyDown += OnWindowPreviewKeyDown;
        }

        public int CurrentColumns
        {
            get { return _currentColumns; }
        }

        public int RenderedItemCount
        {
            get { return _tileBorders.Count; }
        }

        public int SelectedIndex
        {
            get { return _selectedIndex; }
        }

        public bool IsEmptyMessageVisible
        {
            get { return _emptyTextBlock.Visibility == Visibility.Visible; }
        }

        public string EmptyMessageText
        {
            get { return _emptyTextBlock.Text; }
        }

        public double ScrollableHeight
        {
            get { return _scrollViewer.ScrollableHeight; }
        }

        public double MaxContentHeight
        {
            get { return _scrollViewer.MaxHeight; }
        }

        public IntPtr WindowHandle
        {
            get { return new WindowInteropHelper(this).Handle; }
        }

        public bool HasAddAppButtonForTest
        {
            get { return _addAppButton != null && _addAppButton.Visibility == Visibility.Visible; }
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

        public bool IsAnimationEnabledForTest
        {
            get { return _enableAnimation; }
        }

        public int OpenAnimationDurationMs
        {
            get { return OpenAnimationMs; }
        }

        public int CloseAnimationDurationMs
        {
            get { return CloseAnimationMs; }
        }

        public Color CurrentPanelBackgroundColorForTest
        {
            get
            {
                SolidColorBrush b = _panelBorder.Background as SolidColorBrush;
                return b != null ? b.Color : Colors.Transparent;
            }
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

        public bool IsRootOverviewMode
        {
            get { return _isRootOverviewMode; }
        }

        public bool IsCursorAnchoredMode
        {
            get { return _isCursorAnchored; }
        }

        public bool IsBackButtonVisibleForTest
        {
            get { return _headerBorder.Visibility == Visibility.Visible && _backButton.Visibility == Visibility.Visible; }
        }

        public string HeaderTitleForTest
        {
            get { return _headerTitleText != null ? (_headerTitleText.Text ?? string.Empty) : string.Empty; }
        }

        public bool SimulateOverviewFolderClickForTest(int index)
        {
            if (!_isRootOverviewMode || index < 0 || index >= _allFolders.Count)
            {
                return false;
            }
            RaiseOverviewFolderSelected(_allFolders[index]);
            return true;
        }

        public bool SimulateSubFolderClickForTest(int subFolderIndex)
        {
            if (_isRootOverviewMode || subFolderIndex < 0 || subFolderIndex >= _subFolders.Count)
            {
                return false;
            }
            RaiseSubFolderSelected(_subFolders[subFolderIndex]);
            return true;
        }

        public bool SimulateBackButtonClickForTest()
        {
            if (!_canNavigateBackToRoot)
            {
                return false;
            }
            RaiseBackToRootOverviewRequested();
            return true;
        }

        public IList<string> GetOverviewFolderContextMenuHeadersForTest(int index)
        {
            List<string> headers = new List<string>();
            if (!_isRootOverviewMode || index < 0 || index >= _tileBorders.Count)
            {
                return headers;
            }
            ContextMenu menu = _tileBorders[index].ContextMenu;
            if (menu == null)
            {
                return headers;
            }
            for (int i = 0; i < menu.Items.Count; i++)
            {
                MenuItem mi = menu.Items[i] as MenuItem;
                if (mi != null && mi.Header != null)
                {
                    headers.Add(mi.Header.ToString());
                }
            }
            return headers;
        }

        public bool SimulateOverviewFolderContextActionForTest(int index, string actionHeader)
        {
            if (!_isRootOverviewMode || index < 0 || index >= _allFolders.Count)
            {
                return false;
            }
            FolderSnapshot folder = _allFolders[index];
            if (actionHeader == "打开")
            {
                RaiseOverviewFolderSelected(folder);
                return true;
            }
            if (actionHeader == "更换图标...")
            {
                RaiseOverviewFolderAction(OverviewChangeIconRequested, folder);
                return true;
            }
            if (actionHeader == "恢复默认图标")
            {
                RaiseOverviewFolderAction(OverviewResetIconRequested, folder);
                return true;
            }
            if (actionHeader == "重命名")
            {
                RaiseOverviewFolderAction(OverviewRenameFolderRequested, folder);
                return true;
            }
            if (actionHeader == "固定到任务栏...")
            {
                RaiseOverviewFolderAction(OverviewPinFolderRequested, folder);
                return true;
            }
            if (actionHeader == "打开所在文件夹")
            {
                RaiseOverviewFolderAction(OverviewOpenFolderRequested, folder);
                return true;
            }
            if (actionHeader == "删除文件夹...")
            {
                RaiseOverviewFolderAction(OverviewDeleteFolderRequested, folder);
                return true;
            }
            return false;
        }

        public void SimulateDpiChangedForTest(double dpiScaleX, double dpiScaleY)
        {
            _currentDpiScaleX = dpiScaleX > 0.1 ? dpiScaleX : 1.0;
            _currentDpiScaleY = dpiScaleY > 0.1 ? dpiScaleY : 1.0;
            if (_currentAnchor != null)
            {
                _currentAnchor.DpiScaleX = _currentDpiScaleX;
                _currentAnchor.DpiScaleY = _currentDpiScaleY;
            }
            ApplyDpiRenderingOptions(_currentDpiScaleX);
            if (IsVisible && _currentFolder != null)
            {
                UpdateMaxHeight();
                UpdateLayout();
                ApplyPosition();
                ApplyBackdrop();
            }
        }

        public void ApplyAppearance(
            ThemePalette palette,
            bool enableAcrylic,
            bool enableAnimation,
            double maxPanelHeight)
        {
            _palette = palette ?? (TaskbarGeometryHelper.IsSystemAppsLightTheme()
                ? ThemePalette.CreateLight(false)
                : ThemePalette.CreateDark(false));
            _enableAcrylic = enableAcrylic;
            _enableAnimation = enableAnimation;
            if (maxPanelHeight >= AppSettings.MinPanelMaxHeight && maxPanelHeight <= AppSettings.MaxPanelMaxHeight)
            {
                _maxPanelHeightDip = maxPanelHeight;
            }

            ApplyThemeColors();
            RefreshAllTileVisuals();
            UpdateTileTextColors();

            if (IsVisible)
            {
                if (_currentFolder != null)
                {
                    UpdateMaxHeight();
                    UpdateLayout();
                    ApplyPosition();
                }
                ApplyBackdrop();
            }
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
            StopOutsideClickHook();
            if (_hwndSource != null)
            {
                _hwndSource.RemoveHook(WndProc);
                _hwndSource = null;
            }
            base.OnClosed(e);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_DPICHANGED)
            {
                long wp = wParam.ToInt64();
                _currentDpiScaleX = Math.Max(0.5, Math.Min(4.0, (wp & 0xFFFF) / 96.0));
                _currentDpiScaleY = Math.Max(0.5, Math.Min(4.0, ((wp >> 16) & 0xFFFF) / 96.0));
                if (_currentAnchor != null)
                {
                    _currentAnchor.DpiScaleX = _currentDpiScaleX;
                    _currentAnchor.DpiScaleY = _currentDpiScaleY;
                }
                ApplyDpiRenderingOptions(_currentDpiScaleX);

                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (IsVisible && _currentFolder != null)
                    {
                        UpdateMaxHeight();
                        UpdateLayout();
                        ApplyPosition();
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

        public void BeginModalOperation()
        {
            _modalDialogDepth++;
        }

        public void EndModalOperation()
        {
            if (_modalDialogDepth > 0)
            {
                _modalDialogDepth--;
            }
            if (IsVisible)
            {
                BringToForegroundSafe();
                StartOutsideClickHook();
            }
        }

        public void ShowFolder(FolderSnapshot folder, FolderAnchorInfo anchor, TaskbarGeometry geo)
        {
            if (folder == null)
            {
                return;
            }

            if (_isHiding || (IsVisible && _isCursorAnchored))
            {
                HideImmediate();
            }

            _suppressDeactivate = true;
            try
            {
                _showGeneration++;
                _animationGeneration++;
                CancelActiveAnimations();

                bool wasVisible = IsVisible;
                _isCursorAnchored = false;
                _cursorMonitorInfo = null;
                _isRootOverviewMode = false;
                _canNavigateBackToRoot = false;
                _currentFolder = folder;
                _currentAnchor = anchor;
                _currentGeometry = geo ?? TaskbarGeometryHelper.QueryTaskbarGeometry();
                _currentDpiScaleX = ResolveTargetDpiX();
                _currentDpiScaleY = ResolveTargetDpiY();
                ApplyDpiRenderingOptions(_currentDpiScaleX);

                ConfigureHeaderAndFooter(false, false, folder.FolderName);
                ApplyThemeColors();
                PopulateItems(folder);

                TaskbarEdge edge = _currentAnchor != null
                    ? _currentAnchor.TaskbarEdge
                    : (_currentGeometry != null ? _currentGeometry.Edge : TaskbarEdge.Bottom);
                ConfigureAnimationOriginForEdge(edge);

                if (_enableAnimation && !wasVisible)
                {
                    _panelBorder.Opacity = 0.0;
                    _scaleTransform.ScaleX = (edge == TaskbarEdge.Left || edge == TaskbarEdge.Right) ? 0.96 : 1.0;
                    _scaleTransform.ScaleY = (edge == TaskbarEdge.Left || edge == TaskbarEdge.Right) ? 1.0 : 0.96;
                    _translateTransform.X = edge == TaskbarEdge.Left ? -6.0 : (edge == TaskbarEdge.Right ? 6.0 : 0.0);
                    _translateTransform.Y = edge == TaskbarEdge.Top ? -6.0 : (edge == TaskbarEdge.Bottom ? 6.0 : 0.0);
                }
                else
                {
                    _panelBorder.Opacity = 1.0;
                    _scaleTransform.ScaleX = 1.0;
                    _scaleTransform.ScaleY = 1.0;
                    _translateTransform.X = 0.0;
                    _translateTransform.Y = 0.0;
                }

                if (!wasVisible)
                {
                    ApplyPosition(true);
                    Show();
                }

                UpdateLayout();
                ApplyPosition(false);
                ApplyBackdrop();
                _scrollViewer.ScrollToTop();

                BringToForegroundSafe();
                StartOutsideClickHook();

                if (_enableAnimation && !wasVisible)
                {
                    RunOpenAnimation(edge);
                }
            }
            finally
            {
                _suppressDeactivate = false;
            }
        }

        public void UpdateFolderContent(FolderSnapshot folder)
        {
            string existingTitle = (_headerTitleText != null && !string.IsNullOrEmpty(_headerTitleText.Text))
                ? _headerTitleText.Text
                : (folder != null ? folder.FolderName : string.Empty);
            UpdateFolderContent(folder, _canNavigateBackToRoot, existingTitle);
        }

        public void UpdateFolderContent(FolderSnapshot folder, bool showBackButton, string headerTitle)
        {
            if (!IsVisible || folder == null)
            {
                return;
            }

            _isRootOverviewMode = false;
            _canNavigateBackToRoot = showBackButton;
            _currentFolder = folder;
            if (!_isCursorAnchored)
            {
                _currentGeometry = TaskbarGeometryHelper.QueryTaskbarGeometry();
            }
            ConfigureHeaderAndFooter(false, showBackButton, headerTitle ?? folder.FolderName);
            ApplyThemeColors();
            PopulateItems(folder);
            UpdateLayout();
            ApplyPosition();
            ApplyBackdrop();
        }

        public void ShowRootOverview(IList<FolderSnapshot> folders, Point cursorPx, MonitorDisplayInfo monitorInfo)
        {
            if (_isHiding || (IsVisible && !_isCursorAnchored))
            {
                HideImmediate();
            }

            _suppressDeactivate = true;
            try
            {
                _showGeneration++;
                _animationGeneration++;
                CancelActiveAnimations();

                bool wasVisible = IsVisible;
                _isCursorAnchored = true;
                _cursorAnchorPx = cursorPx;
                _cursorMonitorInfo = monitorInfo ?? TaskbarGeometryHelper.QueryMonitorInfoForPointPx(cursorPx);
                _isRootOverviewMode = true;
                _canNavigateBackToRoot = false;
                _currentFolder = null;
                _currentAnchor = null;
                _currentDpiScaleX = ResolveTargetDpiX();
                _currentDpiScaleY = ResolveTargetDpiY();
                ApplyDpiRenderingOptions(_currentDpiScaleX);

                ConfigureHeaderAndFooter(true, false, "全部文件夹");
                ApplyThemeColors();
                PopulateFolders(folders);

                _panelBorder.RenderTransformOrigin = new Point(0.0, 0.0);
                _panelBorder.Opacity = (_enableAnimation && !wasVisible) ? 0.0 : 1.0;
                _scaleTransform.ScaleX = 1.0;
                _scaleTransform.ScaleY = 1.0;
                _translateTransform.X = 0.0;
                _translateTransform.Y = 0.0;

                if (!wasVisible)
                {
                    ApplyPosition(true);
                    Show();
                }

                UpdateLayout();
                ApplyPosition(false);
                ApplyBackdrop();
                _scrollViewer.ScrollToTop();

                BringToForegroundSafe();
                StartOutsideClickHook();

                if (_enableAnimation && !wasVisible)
                {
                    RunCursorOpenAnimation();
                }
            }
            finally
            {
                _suppressDeactivate = false;
            }
        }

        public void ShowDrilledDownFolder(FolderSnapshot folder)
        {
            ShowNestedFolder(folder, true, folder != null ? folder.FolderName : string.Empty);
        }

        public void ShowNestedFolder(FolderSnapshot folder, bool showBackButton, string headerTitle)
        {
            if (folder == null)
            {
                return;
            }

            if (_isHiding)
            {
                HideImmediate();
            }

            _suppressDeactivate = true;
            try
            {
                _showGeneration++;
                _animationGeneration++;
                CancelActiveAnimations();

                bool wasVisible = IsVisible;
                if (_isCursorAnchored)
                {
                    if (_cursorMonitorInfo == null)
                    {
                        _cursorMonitorInfo = TaskbarGeometryHelper.QueryMonitorInfoForPointPx(_cursorAnchorPx);
                    }
                    _currentAnchor = null;
                }
                else if (_currentGeometry == null)
                {
                    _currentGeometry = TaskbarGeometryHelper.QueryTaskbarGeometry();
                }

                _isRootOverviewMode = false;
                _canNavigateBackToRoot = showBackButton;
                _currentFolder = folder;
                _currentDpiScaleX = ResolveTargetDpiX();
                _currentDpiScaleY = ResolveTargetDpiY();
                ApplyDpiRenderingOptions(_currentDpiScaleX);

                ConfigureHeaderAndFooter(false, showBackButton, headerTitle ?? folder.FolderName);
                ApplyThemeColors();
                PopulateItems(folder);

                _panelBorder.Opacity = 1.0;
                _scaleTransform.ScaleX = 1.0;
                _scaleTransform.ScaleY = 1.0;
                _translateTransform.X = 0.0;
                _translateTransform.Y = 0.0;

                if (!wasVisible)
                {
                    ApplyPosition(true);
                    Show();
                }

                UpdateLayout();
                ApplyPosition(false);
                ApplyBackdrop();
                _scrollViewer.ScrollToTop();

                BringToForegroundSafe();
                StartOutsideClickHook();
            }
            finally
            {
                _suppressDeactivate = false;
            }
        }

        public void UpdateRootOverviewContent(IList<FolderSnapshot> folders)
        {
            if (!IsVisible || !_isRootOverviewMode)
            {
                return;
            }

            ApplyThemeColors();
            PopulateFolders(folders);
            UpdateLayout();
            ApplyPosition();
            ApplyBackdrop();
        }

        public void HideImmediate()
        {
            StopOutsideClickHook();
            _isContextMenuOpen = false;
            _isHiding = false;
            _animationGeneration++;
            CancelActiveAnimations();
            _panelBorder.Opacity = 1.0;
            _scaleTransform.ScaleX = 1.0;
            _scaleTransform.ScaleY = 1.0;
            _translateTransform.X = 0.0;
            _translateTransform.Y = 0.0;
            if (!IsVisible)
            {
                return;
            }
            _suppressDeactivate = true;
            try
            {
                Hide();
            }
            finally
            {
                _suppressDeactivate = false;
            }
        }

        public void HidePanel()
        {
            StopOutsideClickHook();
            _isContextMenuOpen = false;
            if (!IsVisible)
            {
                _isHiding = false;
                _animationGeneration++;
                return;
            }

            if (!_enableAnimation)
            {
                _isHiding = false;
                _animationGeneration++;
                CancelActiveAnimations();
                _panelBorder.Opacity = 1.0;
                _suppressDeactivate = true;
                try
                {
                    Hide();
                }
                finally
                {
                    _suppressDeactivate = false;
                }
                return;
            }

            _isHiding = true;
            int gen = ++_animationGeneration;
            CancelActiveAnimations();

            DoubleAnimation fadeOut = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(CloseAnimationMs));
            fadeOut.EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn };
            fadeOut.Completed += delegate
            {
                if (_animationGeneration != gen)
                {
                    return;
                }
                _isHiding = false;
                _suppressDeactivate = true;
                try
                {
                    if (IsVisible)
                    {
                        Hide();
                    }
                    _panelBorder.BeginAnimation(UIElement.OpacityProperty, null);
                    _panelBorder.Opacity = 1.0;
                }
                finally
                {
                    _suppressDeactivate = false;
                }
            };
            _panelBorder.BeginAnimation(UIElement.OpacityProperty, fadeOut);
        }

        public bool TryGetTileMetrics(
            int index,
            out double iconW,
            out double iconH,
            out TextTrimming trimming,
            out TextWrapping wrapping)
        {
            iconW = 0;
            iconH = 0;
            trimming = TextTrimming.None;
            wrapping = TextWrapping.Wrap;

            if (index < 0 || index >= _tileBorders.Count)
            {
                return false;
            }

            StackPanel sp = _tileBorders[index].Child as StackPanel;
            if (sp == null || sp.Children.Count < 2)
            {
                return false;
            }

            Grid iconHost = sp.Children[0] as Grid;
            Image img = (iconHost != null && iconHost.Children.Count > 0) ? iconHost.Children[0] as Image : null;
            TextBlock tb = sp.Children[1] as TextBlock;
            if (img == null || tb == null)
            {
                return false;
            }

            iconW = img.Width;
            iconH = img.Height;
            trimming = tb.TextTrimming;
            wrapping = tb.TextWrapping;
            return true;
        }

        public bool IsTileMarkedBrokenForTest(int index)
        {
            if (index < 0 || index >= _resolvedItems.Count)
            {
                return false;
            }
            return _resolvedItems[index].IsBroken;
        }

        public bool HasTileIconForTest(int index)
        {
            if (index < 0 || index >= _tileBorders.Count)
            {
                return false;
            }
            StackPanel sp = _tileBorders[index].Child as StackPanel;
            Grid iconHost = (sp != null && sp.Children.Count > 0) ? sp.Children[0] as Grid : null;
            Image img = (iconHost != null && iconHost.Children.Count > 0) ? iconHost.Children[0] as Image : null;
            return img != null && img.Source != null;
        }

        public IList<string> GetRenderedDisplayNamesForTest()
        {
            List<string> names = new List<string>(_items.Count);
            for (int i = 0; i < _items.Count; i++)
            {
                names.Add(_items[i].DisplayName);
            }
            return names;
        }

        public IList<string> GetTileContextMenuHeadersForTest(int index)
        {
            List<string> headers = new List<string>();
            if (index < 0 || index >= _tileBorders.Count)
            {
                return headers;
            }
            ContextMenu menu = _tileBorders[index].ContextMenu;
            if (menu == null)
            {
                return headers;
            }
            for (int i = 0; i < menu.Items.Count; i++)
            {
                MenuItem mi = menu.Items[i] as MenuItem;
                if (mi != null && mi.Header != null)
                {
                    headers.Add(mi.Header.ToString());
                }
            }
            return headers;
        }

        public bool SimulateContextMenuActionForTest(int index, string actionHeader)
        {
            if (index < 0 || index >= _items.Count)
            {
                return false;
            }
            AppShortcutItem item = _items[index];
            if (actionHeader == "打开所在位置")
            {
                TriggerContextActionAndHide(OpenLocationRequested, item, true);
                return true;
            }
            if (actionHeader == "以管理员身份运行")
            {
                TriggerContextActionAndHide(RunAsAdminRequested, item, true);
                return true;
            }
            if (actionHeader == "重命名")
            {
                if (_currentFolder != null && RenameItemRequested != null)
                {
                    RenameItemRequested(this, new RenameItemRequestedEventArgs(_currentFolder.Id, item));
                }
                return true;
            }
            if (actionHeader == "从文件夹移除")
            {
                TriggerContextActionAndHide(RemoveItemRequested, item, false);
                return true;
            }
            return false;
        }

        public bool SimulateExternalFileDropForTest(string[] filePaths)
        {
            if (_currentFolder == null || filePaths == null || filePaths.Length == 0)
            {
                return false;
            }
            EventHandler<ExternalFilesDroppedEventArgs> handler = ExternalFilesDropped;
            if (handler != null)
            {
                handler(this, new ExternalFilesDroppedEventArgs(_currentFolder.Id, filePaths));
            }
            return true;
        }

        public bool SimulateItemReorderForTest(string sourceFileName, int targetIndex)
        {
            if (targetIndex < 0 || targetIndex >= _items.Count)
            {
                return false;
            }
            return PerformItemReorder(sourceFileName, targetIndex);
        }

        public bool SimulateKeyDownForTest(Key key)
        {
            return HandleKeyDown(key);
        }

        public bool SimulateItemClickForTest(int index)
        {
            if (index < 0 || index >= _items.Count)
            {
                return false;
            }
            LaunchItemAndHide(_items[index]);
            return true;
        }

        public void SimulateDeactivatedForTest()
        {
            OnWindowDeactivated(this, EventArgs.Empty);
        }

        public bool SimulateOutsideClickForTest(int screenPxX, int screenPxY)
        {
            if (!ShouldDismissForScreenClickPx(screenPxX, screenPxY))
            {
                return false;
            }
            DismissFromOutsideClick(_showGeneration);
            return true;
        }

        private void PopulateFolders(IList<FolderSnapshot> folders)
        {
            _items.Clear();
            _resolvedItems.Clear();
            _allFolders.Clear();
            _subFolders.Clear();
            _tileBorders.Clear();
            _itemsGrid.Children.Clear();
            _pressedIndex = -1;
            _hoveredIndex = -1;
            _isDraggingTile = false;
            _dragSourceFileName = null;

            if (folders != null)
            {
                for (int i = 0; i < folders.Count; i++)
                {
                    if (folders[i] != null)
                    {
                        _allFolders.Add(folders[i]);
                    }
                }
            }

            UpdateMaxHeight();

            if (_allFolders.Count == 0)
            {
                _currentColumns = 4;
                _selectedIndex = -1;
                _itemsGrid.Visibility = Visibility.Collapsed;
                _itemsGrid.Width = double.NaN;
                _emptyTextBlock.Text = "暂无文件夹，点击右下角“+ 新建文件夹”创建";
                _emptyTextBlock.Visibility = Visibility.Visible;
                return;
            }

            _emptyTextBlock.Visibility = Visibility.Collapsed;
            _itemsGrid.Visibility = Visibility.Visible;

            double dpiX = ResolveTargetDpiX();
            Rect workRectPx = ResolveTargetWorkAreaRectPx();
            double workW = (workRectPx.Width > 0)
                ? (workRectPx.Width / dpiX)
                : SystemParameters.WorkArea.Width;

            _currentColumns = PanelPositionCalculator.CalculateAdaptiveColumns(_allFolders.Count, workW);
            _itemsGrid.Columns = _currentColumns;
            _itemsGrid.Rows = (int)Math.Ceiling(_allFolders.Count / (double)_currentColumns);
            double tileOuterW = PanelPositionCalculator.TileWidthDip + (PanelPositionCalculator.TileMarginDip * 2.0);
            _itemsGrid.Width = _currentColumns * tileOuterW;

            _folderIconLoader.ClearCache();
            for (int i = 0; i < _allFolders.Count; i++)
            {
                Border tile = BuildOverviewFolderTile(_allFolders[i], i);
                _tileBorders.Add(tile);
                _itemsGrid.Children.Add(tile);
            }

            _selectedIndex = 0;
            RefreshAllTileVisuals();
        }

        private Border BuildOverviewFolderTile(FolderSnapshot folder, int index)
        {
            Border tile = new Border();
            tile.Width = PanelPositionCalculator.TileWidthDip;
            tile.Height = PanelPositionCalculator.TileHeightDip;
            tile.Margin = new Thickness(PanelPositionCalculator.TileMarginDip);
            tile.CornerRadius = new CornerRadius(8);
            tile.BorderThickness = new Thickness(1);
            tile.Padding = new Thickness(4, 6, 4, 4);
            tile.Background = Brushes.Transparent;
            tile.BorderBrush = Brushes.Transparent;
            tile.Cursor = Cursors.Hand;
            tile.ToolTip = FormatFolderTooltip(folder);

            StackPanel sp = new StackPanel();
            sp.Orientation = Orientation.Vertical;
            sp.HorizontalAlignment = HorizontalAlignment.Center;
            sp.VerticalAlignment = VerticalAlignment.Center;

            Image iconImg = new Image();
            iconImg.Width = IconSizeDip;
            iconImg.Height = IconSizeDip;
            iconImg.Stretch = Stretch.Uniform;
            iconImg.HorizontalAlignment = HorizontalAlignment.Center;
            RenderOptions.SetBitmapScalingMode(iconImg, BitmapScalingMode.HighQuality);
            iconImg.Source = _folderIconLoader.LoadFolderIcon(folder.IconPath);

            TextBlock label = new TextBlock();
            label.Text = folder.FolderName;
            label.FontSize = 12;
            label.TextWrapping = TextWrapping.NoWrap;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.TextAlignment = TextAlignment.Center;
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.MaxWidth = PanelPositionCalculator.TileWidthDip - 10.0;
            label.Margin = new Thickness(0, 6, 0, 0);
            label.Foreground = _palette != null
                ? _palette.TextPrimary
                : new SolidColorBrush(Color.FromRgb(236, 240, 246));

            sp.Children.Add(iconImg);
            sp.Children.Add(label);
            tile.Child = sp;

            tile.ContextMenu = BuildOverviewFolderContextMenu(folder);

            tile.MouseEnter += delegate
            {
                _hoveredIndex = index;
                UpdateTileVisual(index);
            };
            tile.MouseLeave += delegate
            {
                if (_hoveredIndex == index)
                {
                    _hoveredIndex = -1;
                }
                if (_pressedIndex == index)
                {
                    _pressedIndex = -1;
                }
                UpdateTileVisual(index);
            };
            tile.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                _pressedIndex = index;
                SetSelectedIndex(index);
                e.Handled = true;
            };
            tile.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
            {
                bool shouldOpen = (_pressedIndex == index);
                _pressedIndex = -1;
                UpdateTileVisual(index);
                if (shouldOpen)
                {
                    RaiseOverviewFolderSelected(folder);
                }
                e.Handled = true;
            };

            return tile;
        }

        private void PopulateItems(FolderSnapshot folder)
        {
            _items.Clear();
            _resolvedItems.Clear();
            _subFolders.Clear();
            _tileBorders.Clear();
            _itemsGrid.Children.Clear();
            _pressedIndex = -1;
            _hoveredIndex = -1;
            _isDraggingTile = false;
            _dragSourceFileName = null;
            _emptyTextBlock.Text = "空文件夹，将应用快捷方式拖入此文件夹";

            if (folder.SubFolders != null)
            {
                for (int i = 0; i < folder.SubFolders.Count; i++)
                {
                    if (folder.SubFolders[i] != null)
                    {
                        _subFolders.Add(folder.SubFolders[i]);
                    }
                }
            }

            if (folder.Items != null)
            {
                for (int i = 0; i < folder.Items.Count; i++)
                {
                    if (folder.Items[i] != null)
                    {
                        _items.Add(folder.Items[i]);
                    }
                }
            }

            UpdateMaxHeight();

            int totalCount = _subFolders.Count + _items.Count;
            if (totalCount == 0)
            {
                _currentColumns = 4;
                _selectedIndex = -1;
                _itemsGrid.Visibility = Visibility.Collapsed;
                _itemsGrid.Width = double.NaN;
                _emptyTextBlock.Visibility = Visibility.Visible;
                return;
            }

            _emptyTextBlock.Visibility = Visibility.Collapsed;
            _itemsGrid.Visibility = Visibility.Visible;

            double dpiX = ResolveTargetDpiX();
            Rect workRectPx = ResolveTargetWorkAreaRectPx();
            double workW = (workRectPx.Width > 0)
                ? (workRectPx.Width / dpiX)
                : SystemParameters.WorkArea.Width;

            _currentColumns = PanelPositionCalculator.CalculateAdaptiveColumns(totalCount, workW);
            _itemsGrid.Columns = _currentColumns;
            _itemsGrid.Rows = (int)Math.Ceiling(totalCount / (double)_currentColumns);
            double tileOuterW = PanelPositionCalculator.TileWidthDip + (PanelPositionCalculator.TileMarginDip * 2.0);
            _itemsGrid.Width = _currentColumns * tileOuterW;

            _folderIconLoader.ClearCache();
            int tileIndex = 0;
            for (int i = 0; i < _subFolders.Count; i++)
            {
                Border tile = BuildSubFolderTile(_subFolders[i], tileIndex);
                _tileBorders.Add(tile);
                _itemsGrid.Children.Add(tile);
                tileIndex++;
            }

            for (int i = 0; i < _items.Count; i++)
            {
                ResolvedShortcut resolved = ResolveShortcut(_items[i].FullPath);
                _resolvedItems.Add(resolved);
                Border tile = BuildItemTile(_items[i], resolved, tileIndex, i);
                _tileBorders.Add(tile);
                _itemsGrid.Children.Add(tile);
                tileIndex++;
            }

            _selectedIndex = 0;
            RefreshAllTileVisuals();
        }

        private static string FormatFolderTooltip(FolderSnapshot folder)
        {
            if (folder == null)
            {
                return string.Empty;
            }
            int subCount = folder.SubFolders != null ? folder.SubFolders.Count : 0;
            int itemCount = folder.Items != null ? folder.Items.Count : 0;
            if (subCount > 0 && itemCount > 0)
            {
                return string.Format("{0}（{1} 个子文件夹，{2} 个应用）", folder.FolderName, subCount, itemCount);
            }
            if (subCount > 0)
            {
                return string.Format("{0}（{1} 个子文件夹）", folder.FolderName, subCount);
            }
            return string.Format("{0}（{1} 个应用）", folder.FolderName, itemCount);
        }

        private Border BuildSubFolderTile(FolderSnapshot subFolder, int tileIndex)
        {
            Border tile = new Border();
            tile.Width = PanelPositionCalculator.TileWidthDip;
            tile.Height = PanelPositionCalculator.TileHeightDip;
            tile.Margin = new Thickness(PanelPositionCalculator.TileMarginDip);
            tile.CornerRadius = new CornerRadius(8);
            tile.BorderThickness = new Thickness(1);
            tile.Padding = new Thickness(4, 6, 4, 4);
            tile.Background = Brushes.Transparent;
            tile.BorderBrush = Brushes.Transparent;
            tile.Cursor = Cursors.Hand;
            tile.ToolTip = FormatFolderTooltip(subFolder);

            StackPanel sp = new StackPanel();
            sp.Orientation = Orientation.Vertical;
            sp.HorizontalAlignment = HorizontalAlignment.Center;
            sp.VerticalAlignment = VerticalAlignment.Center;

            Image iconImg = new Image();
            iconImg.Width = IconSizeDip;
            iconImg.Height = IconSizeDip;
            iconImg.Stretch = Stretch.Uniform;
            iconImg.HorizontalAlignment = HorizontalAlignment.Center;
            RenderOptions.SetBitmapScalingMode(iconImg, BitmapScalingMode.HighQuality);
            iconImg.Source = _folderIconLoader.LoadFolderIcon(subFolder.IconPath);

            TextBlock label = new TextBlock();
            label.Text = subFolder.FolderName;
            label.FontSize = 12;
            label.TextWrapping = TextWrapping.NoWrap;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.TextAlignment = TextAlignment.Center;
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.MaxWidth = PanelPositionCalculator.TileWidthDip - 10.0;
            label.Margin = new Thickness(0, 6, 0, 0);
            label.Foreground = _palette != null
                ? _palette.TextPrimary
                : new SolidColorBrush(Color.FromRgb(236, 240, 246));

            sp.Children.Add(iconImg);
            sp.Children.Add(label);
            tile.Child = sp;

            ContextMenu menu = new ContextMenu();
            menu.Opened += delegate { _isContextMenuOpen = true; };
            menu.Closed += delegate { _isContextMenuOpen = false; };
            MenuItem openSubItem = new MenuItem { Header = "打开" };
            openSubItem.Click += delegate
            {
                _isContextMenuOpen = false;
                RaiseSubFolderSelected(subFolder);
            };
            MenuItem openDirItem = new MenuItem { Header = "打开所在文件夹" };
            openDirItem.Click += delegate
            {
                RaiseOverviewFolderAction(OverviewOpenFolderRequested, subFolder);
            };
            menu.Items.Add(openSubItem);
            menu.Items.Add(openDirItem);
            tile.ContextMenu = menu;

            tile.MouseEnter += delegate
            {
                _hoveredIndex = tileIndex;
                UpdateTileVisual(tileIndex);
            };
            tile.MouseLeave += delegate
            {
                if (_hoveredIndex == tileIndex)
                {
                    _hoveredIndex = -1;
                }
                if (_pressedIndex == tileIndex)
                {
                    _pressedIndex = -1;
                }
                UpdateTileVisual(tileIndex);
            };
            tile.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                _pressedIndex = tileIndex;
                SetSelectedIndex(tileIndex);
                e.Handled = true;
            };
            tile.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
            {
                bool shouldOpen = (_pressedIndex == tileIndex);
                _pressedIndex = -1;
                UpdateTileVisual(tileIndex);
                if (shouldOpen)
                {
                    RaiseSubFolderSelected(subFolder);
                }
                e.Handled = true;
            };
            tile.MouseRightButtonUp += delegate
            {
                SetSelectedIndex(tileIndex);
            };

            return tile;
        }

        private ResolvedShortcut ResolveShortcut(string fullPath)
        {
            if (_launcher != null)
            {
                return _launcher.Resolve(fullPath);
            }
            return ShortcutResolver.Resolve(fullPath);
        }

        private Border BuildItemTile(AppShortcutItem item, ResolvedShortcut resolved, int tileIndex, int appIndex)
        {
            bool isBroken = resolved != null && resolved.IsBroken;

            Border tile = new Border();
            tile.Width = PanelPositionCalculator.TileWidthDip;
            tile.Height = PanelPositionCalculator.TileHeightDip;
            tile.Margin = new Thickness(PanelPositionCalculator.TileMarginDip);
            tile.CornerRadius = new CornerRadius(8);
            tile.BorderThickness = new Thickness(1);
            tile.Padding = new Thickness(4, 6, 4, 4);
            tile.Background = Brushes.Transparent;
            tile.BorderBrush = Brushes.Transparent;
            tile.Cursor = Cursors.Hand;
            tile.AllowDrop = true;
            tile.ToolTip = isBroken
                ? (item.DisplayName + "\n快捷方式已失效：" + (resolved.BrokenReason ?? "目标不存在"))
                : item.DisplayName;

            StackPanel sp = new StackPanel();
            sp.Orientation = Orientation.Vertical;
            sp.HorizontalAlignment = HorizontalAlignment.Center;
            sp.VerticalAlignment = VerticalAlignment.Center;

            Grid iconHost = new Grid();
            iconHost.Width = IconSizeDip;
            iconHost.Height = IconSizeDip;
            iconHost.HorizontalAlignment = HorizontalAlignment.Center;

            Image iconImg = new Image();
            iconImg.Width = IconSizeDip;
            iconImg.Height = IconSizeDip;
            iconImg.Stretch = Stretch.Uniform;
            iconImg.HorizontalAlignment = HorizontalAlignment.Center;
            iconImg.Opacity = isBroken ? 0.62 : 1.0;
            RenderOptions.SetBitmapScalingMode(iconImg, BitmapScalingMode.HighQuality);
            iconImg.Source = _iconLoader.LoadItemIcon(resolved, item.LastWriteTimeUtc.Ticks);
            iconHost.Children.Add(iconImg);

            if (isBroken)
            {
                Border badge = new Border();
                badge.Width = 16;
                badge.Height = 16;
                badge.CornerRadius = new CornerRadius(8);
                badge.Background = new SolidColorBrush(Color.FromRgb(217, 56, 56));
                badge.BorderBrush = Brushes.White;
                badge.BorderThickness = new Thickness(1);
                badge.HorizontalAlignment = HorizontalAlignment.Right;
                badge.VerticalAlignment = VerticalAlignment.Bottom;
                TextBlock excl = new TextBlock();
                excl.Text = "!";
                excl.Foreground = Brushes.White;
                excl.FontSize = 10;
                excl.FontWeight = FontWeights.Bold;
                excl.HorizontalAlignment = HorizontalAlignment.Center;
                excl.VerticalAlignment = VerticalAlignment.Center;
                badge.Child = excl;
                iconHost.Children.Add(badge);
            }

            TextBlock label = new TextBlock();
            label.Text = item.DisplayName;
            label.FontSize = 12;
            label.TextWrapping = TextWrapping.NoWrap;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.TextAlignment = TextAlignment.Center;
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.MaxWidth = PanelPositionCalculator.TileWidthDip - 10.0;
            label.Margin = new Thickness(0, 6, 0, 0);
            label.Foreground = _palette != null
                ? _palette.TextPrimary
                : new SolidColorBrush(Color.FromRgb(236, 240, 246));

            sp.Children.Add(iconHost);
            sp.Children.Add(label);
            tile.Child = sp;

            tile.ContextMenu = BuildTileContextMenu(item, resolved);

            tile.MouseEnter += delegate
            {
                _hoveredIndex = tileIndex;
                UpdateTileVisual(tileIndex);
            };
            tile.MouseLeave += delegate
            {
                if (_hoveredIndex == tileIndex)
                {
                    _hoveredIndex = -1;
                }
                if (_pressedIndex == tileIndex)
                {
                    _pressedIndex = -1;
                }
                UpdateTileVisual(tileIndex);
            };
            tile.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                _dragStartPoint = e.GetPosition(this);
                _dragSourceFileName = item.FileName;
                _isDraggingTile = false;
                _pressedIndex = tileIndex;
                SetSelectedIndex(tileIndex);
                e.Handled = true;
            };
            tile.MouseMove += delegate(object sender, MouseEventArgs e)
            {
                if (e.LeftButton != MouseButtonState.Pressed || _isDraggingTile || string.IsNullOrEmpty(_dragSourceFileName))
                {
                    return;
                }
                if (!string.Equals(_dragSourceFileName, item.FileName, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                Point current = e.GetPosition(this);
                Vector diff = current - _dragStartPoint;
                if (Math.Abs(diff.X) >= SystemParameters.MinimumHorizontalDragDistance ||
                    Math.Abs(diff.Y) >= SystemParameters.MinimumVerticalDragDistance)
                {
                    _pressedIndex = -1;
                    _isDraggingTile = true;
                    UpdateTileVisual(tileIndex);
                    try
                    {
                        DataObject data = new DataObject(ItemReorderDragFormat, item.FileName);
                        DragDrop.DoDragDrop(tile, data, DragDropEffects.Move);
                    }
                    finally
                    {
                        _isDraggingTile = false;
                        _dragSourceFileName = null;
                    }
                }
            };
            tile.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
            {
                bool shouldLaunch = (!_isDraggingTile && _pressedIndex == tileIndex);
                _pressedIndex = -1;
                _dragSourceFileName = null;
                UpdateTileVisual(tileIndex);
                e.Handled = true;
                if (shouldLaunch && appIndex >= 0 && appIndex < _items.Count)
                {
                    LaunchItemAndHide(_items[appIndex]);
                }
            };
            tile.MouseRightButtonUp += delegate
            {
                SetSelectedIndex(tileIndex);
            };

            tile.DragOver += delegate(object sender, DragEventArgs e)
            {
                if (e.Data != null && e.Data.GetDataPresent(ItemReorderDragFormat))
                {
                    e.Effects = DragDropEffects.Move;
                    tile.BorderBrush = new SolidColorBrush(Color.FromRgb(76, 165, 255));
                }
                else if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    e.Effects = DragDropEffects.Copy;
                    _panelBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(76, 165, 255));
                }
                else
                {
                    e.Effects = DragDropEffects.None;
                }
                e.Handled = true;
            };
            tile.DragLeave += delegate
            {
                UpdateTileVisual(tileIndex);
                ApplyBorderColorOnly();
            };
            tile.Drop += delegate(object sender, DragEventArgs e)
            {
                UpdateTileVisual(tileIndex);
                ApplyBorderColorOnly();

                if (e.Data != null && e.Data.GetDataPresent(ItemReorderDragFormat))
                {
                    string srcFile = e.Data.GetData(ItemReorderDragFormat) as string;
                    PerformItemReorder(srcFile, appIndex);
                    e.Handled = true;
                }
                else if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    HandleExternalDropData(e.Data);
                    e.Handled = true;
                }
            };

            return tile;
        }

        private ContextMenu BuildOverviewFolderContextMenu(FolderSnapshot folder)
        {
            ContextMenu menu = new ContextMenu();
            menu.Opened += delegate { _isContextMenuOpen = true; };
            menu.Closed += delegate { _isContextMenuOpen = false; };

            MenuItem openPanelItem = new MenuItem { Header = "打开" };
            openPanelItem.Click += delegate
            {
                _isContextMenuOpen = false;
                RaiseOverviewFolderSelected(folder);
            };

            MenuItem changeIconItem = new MenuItem { Header = "更换图标..." };
            changeIconItem.Click += delegate { RaiseOverviewFolderAction(OverviewChangeIconRequested, folder); };

            MenuItem resetIconItem = new MenuItem { Header = "恢复默认图标" };
            resetIconItem.IsEnabled = !string.IsNullOrEmpty(folder.IconPath);
            resetIconItem.Click += delegate { RaiseOverviewFolderAction(OverviewResetIconRequested, folder); };

            MenuItem renameItem = new MenuItem { Header = "重命名" };
            renameItem.Click += delegate { RaiseOverviewFolderAction(OverviewRenameFolderRequested, folder); };

            MenuItem pinItem = new MenuItem { Header = "固定到任务栏..." };
            pinItem.Click += delegate { RaiseOverviewFolderAction(OverviewPinFolderRequested, folder); };

            MenuItem openDirItem = new MenuItem { Header = "打开所在文件夹" };
            openDirItem.Click += delegate { RaiseOverviewFolderAction(OverviewOpenFolderRequested, folder); };

            MenuItem deleteItem = new MenuItem { Header = "删除文件夹..." };
            deleteItem.Click += delegate { RaiseOverviewFolderAction(OverviewDeleteFolderRequested, folder); };

            menu.Items.Add(openPanelItem);
            menu.Items.Add(new Separator());
            menu.Items.Add(changeIconItem);
            menu.Items.Add(resetIconItem);
            menu.Items.Add(renameItem);
            menu.Items.Add(pinItem);
            menu.Items.Add(openDirItem);
            menu.Items.Add(new Separator());
            menu.Items.Add(deleteItem);
            return menu;
        }

        private void RaiseOverviewFolderAction(EventHandler<FolderSnapshot> handler, FolderSnapshot folder)
        {
            _isContextMenuOpen = false;
            if (handler != null && folder != null)
            {
                handler(this, folder);
            }
        }

        private ContextMenu BuildTileContextMenu(AppShortcutItem item, ResolvedShortcut resolved)
        {
            ContextMenu menu = new ContextMenu();
            menu.Opened += delegate { _isContextMenuOpen = true; };
            menu.Closed += delegate { _isContextMenuOpen = false; };

            MenuItem openLocItem = new MenuItem { Header = "打开所在位置" };
            openLocItem.Click += delegate { TriggerContextActionAndHide(OpenLocationRequested, item, true); };

            MenuItem adminItem = new MenuItem { Header = "以管理员身份运行" };
            adminItem.IsEnabled = resolved == null || resolved.Kind != ShortcutKind.Url;
            adminItem.Click += delegate { TriggerContextActionAndHide(RunAsAdminRequested, item, true); };

            MenuItem renameItem = new MenuItem { Header = "重命名" };
            renameItem.Click += delegate
            {
                _isContextMenuOpen = false;
                if (_currentFolder != null && RenameItemRequested != null)
                {
                    RenameItemRequested(this, new RenameItemRequestedEventArgs(_currentFolder.Id, item));
                }
            };

            MenuItem removeItem = new MenuItem { Header = "从文件夹移除" };
            removeItem.Click += delegate { TriggerContextActionAndHide(RemoveItemRequested, item, false); };

            menu.Items.Add(openLocItem);
            menu.Items.Add(adminItem);
            menu.Items.Add(renameItem);
            menu.Items.Add(new Separator());
            menu.Items.Add(removeItem);
            return menu;
        }

        private bool PerformItemReorder(string sourceFileName, int targetIndex)
        {
            if (_currentFolder == null || string.IsNullOrEmpty(sourceFileName) ||
                targetIndex < 0 || targetIndex >= _items.Count)
            {
                return false;
            }

            int srcIndex = -1;
            for (int i = 0; i < _items.Count; i++)
            {
                if (string.Equals(_items[i].FileName, sourceFileName, StringComparison.OrdinalIgnoreCase))
                {
                    srcIndex = i;
                    break;
                }
            }

            if (srcIndex < 0 || srcIndex == targetIndex)
            {
                return false;
            }

            List<string> orderedFileNames = new List<string>(_items.Count);
            for (int i = 0; i < _items.Count; i++)
            {
                orderedFileNames.Add(_items[i].FileName);
            }

            string moved = orderedFileNames[srcIndex];
            orderedFileNames.RemoveAt(srcIndex);
            orderedFileNames.Insert(targetIndex, moved);

            EventHandler<ItemsReorderedEventArgs> handler = ItemsReorderedRequested;
            if (handler != null)
            {
                handler(this, new ItemsReorderedEventArgs(_currentFolder.Id, orderedFileNames));
            }
            return true;
        }

        private void OnPanelExternalDragOver(object sender, DragEventArgs e)
        {
            if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
                _panelBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(76, 165, 255));
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void OnPanelExternalDragLeave(object sender, DragEventArgs e)
        {
            ApplyBorderColorOnly();
        }

        private void OnPanelExternalDrop(object sender, DragEventArgs e)
        {
            ApplyBorderColorOnly();
            if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                HandleExternalDropData(e.Data);
                e.Handled = true;
            }
        }

        private void HandleExternalDropData(IDataObject data)
        {
            if (_currentFolder == null || data == null)
            {
                return;
            }

            string[] files = data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length == 0)
            {
                return;
            }

            EventHandler<ExternalFilesDroppedEventArgs> handler = ExternalFilesDropped;
            if (handler != null)
            {
                handler(this, new ExternalFilesDroppedEventArgs(_currentFolder.Id, files));
            }
        }

        private void TriggerContextActionAndHide(
            EventHandler<AppShortcutItem> handler,
            AppShortcutItem item,
            bool hidePanel)
        {
            _isContextMenuOpen = false;
            if (hidePanel)
            {
                HidePanel();
            }
            if (handler != null && item != null)
            {
                handler(this, item);
            }
            if (hidePanel)
            {
                RaiseClosed();
            }
        }

        private void ApplyPosition()
        {
            ApplyPosition(false);
        }

        private void ApplyPosition(bool measureFreshContent)
        {
            double dpiX = ResolveTargetDpiX();
            double dpiY = ResolveTargetDpiY();
            _currentDpiScaleX = dpiX;
            _currentDpiScaleY = dpiY;

            double panelW = ActualWidth;
            double panelH = ActualHeight;

            if (measureFreshContent || !IsVisible || panelW <= 1.0 || panelH <= 1.0)
            {
                _panelBorder.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double desiredW = Math.Ceiling(_panelBorder.DesiredSize.Width);
                double desiredH = Math.Ceiling(_panelBorder.DesiredSize.Height);
                if (desiredW > 1.0)
                {
                    panelW = desiredW;
                }
                if (desiredH > 1.0)
                {
                    panelH = desiredH;
                }
            }

            if (panelW <= 1.0)
            {
                double tileOuterW = PanelPositionCalculator.TileWidthDip + (PanelPositionCalculator.TileMarginDip * 2.0);
                panelW = (_subFolders.Count + _items.Count) > 0
                    ? (_currentColumns * tileOuterW + (PanelPositionCalculator.PanelPaddingDip * 2.0) + 14.0)
                    : 280.0;
            }
            if (panelH <= 1.0)
            {
                panelH = 140.0;
            }

            Point posPx = _isCursorAnchored
                ? PanelPositionCalculator.CalculateCursorPositionPx(_cursorAnchorPx, panelW, panelH, _cursorMonitorInfo)
                : PanelPositionCalculator.CalculatePositionPx(
                    _currentAnchor,
                    panelW,
                    panelH,
                    _currentGeometry);
            _lastComputedPositionPx = posPx;

            if (!IsVisible)
            {
                Left = posPx.X / dpiX;
                Top = posPx.Y / dpiY;
            }

            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                NativeMethods.SetWindowPos(
                    hwnd,
                    NativeMethods.HWND_TOPMOST,
                    (int)Math.Round(posPx.X),
                    (int)Math.Round(posPx.Y),
                    0,
                    0,
                    NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOSIZE);
            }
            else if (IsVisible)
            {
                Left = posPx.X / dpiX;
                Top = posPx.Y / dpiY;
            }
        }

        private void BringToForegroundSafe()
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                NativeMethods.BringWindowToTop(hwnd);
                NativeMethods.SetForegroundWindow(hwnd);
            }
            Activate();
            Focus();
        }

        private void StartOutsideClickHook()
        {
            if (_mouseHookHandle != IntPtr.Zero)
            {
                return;
            }
            _mouseHookCallback = OnLowLevelMouseEvent;
            IntPtr hMod = NativeMethods.GetModuleHandle(null);
            _mouseHookHandle = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _mouseHookCallback, hMod, 0);
        }

        private void StopOutsideClickHook()
        {
            if (_mouseHookHandle != IntPtr.Zero)
            {
                NativeMethods.UnhookWindowsHookEx(_mouseHookHandle);
                _mouseHookHandle = IntPtr.Zero;
            }
        }

        private IntPtr OnLowLevelMouseEvent(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0)
                {
                    int msg = wParam.ToInt32();
                    if (msg == NativeMethods.WM_LBUTTONDOWN ||
                        msg == NativeMethods.WM_RBUTTONDOWN ||
                        msg == NativeMethods.WM_MBUTTONDOWN ||
                        msg == NativeMethods.WM_XBUTTONDOWN)
                    {
                        NativeMethods.MSLLHOOKSTRUCT info =
                            (NativeMethods.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(NativeMethods.MSLLHOOKSTRUCT));
                        if (ShouldDismissForScreenClickPx(info.pt.X, info.pt.Y))
                        {
                            int expectedGen = _showGeneration;
                            Dispatcher.BeginInvoke(new Action(delegate { DismissFromOutsideClick(expectedGen); }));
                        }
                    }
                }
            }
            catch
            {
                // Never throw from a Win32 low-level mouse hook callback.
            }
            return NativeMethods.CallNextHookEx(_mouseHookHandle, nCode, wParam, lParam);
        }

        private bool ShouldDismissForScreenClickPx(int screenPxX, int screenPxY)
        {
            if (_suppressDeactivate || _isDraggingTile || _isContextMenuOpen || _modalDialogDepth > 0 || !IsVisible || _isHiding)
            {
                return false;
            }

            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.RECT rc;
            if (hwnd == IntPtr.Zero || !NativeMethods.GetWindowRect(hwnd, out rc))
            {
                return false;
            }

            Thickness margin = _panelBorder.Margin;
            int padLeftPx = (int)Math.Round(margin.Left * _currentDpiScaleX);
            int padTopPx = (int)Math.Round(margin.Top * _currentDpiScaleY);
            int padRightPx = (int)Math.Round(margin.Right * _currentDpiScaleX);
            int padBottomPx = (int)Math.Round(margin.Bottom * _currentDpiScaleY);

            int visLeft = rc.Left + padLeftPx;
            int visTop = rc.Top + padTopPx;
            int visRight = rc.Right - padRightPx;
            int visBottom = rc.Bottom - padBottomPx;

            if (visRight <= visLeft || visBottom <= visTop)
            {
                visLeft = rc.Left;
                visTop = rc.Top;
                visRight = rc.Right;
                visBottom = rc.Bottom;
            }

            return screenPxX < visLeft || screenPxX >= visRight || screenPxY < visTop || screenPxY >= visBottom;
        }

        private void DismissFromOutsideClick(int expectedGeneration)
        {
            if (expectedGeneration != _showGeneration || _suppressDeactivate || _isDraggingTile || _isContextMenuOpen || _modalDialogDepth > 0 || !IsVisible || _isHiding)
            {
                return;
            }
            HidePanel();
            RaiseClosed();
        }

        private void OnWindowDeactivated(object sender, EventArgs e)
        {
            if (_suppressDeactivate || _isDraggingTile || _isContextMenuOpen || _modalDialogDepth > 0 || !IsVisible || _isHiding)
            {
                return;
            }

            HidePanel();
            RaiseClosed();
        }

        private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (HandleKeyDown(e.Key))
            {
                e.Handled = true;
            }
        }

        private bool HandleKeyDown(Key key)
        {
            if (key == Key.Escape)
            {
                HidePanel();
                RaiseClosed();
                return true;
            }

            if (key == Key.Back && !_isRootOverviewMode && _canNavigateBackToRoot)
            {
                RaiseBackToRootOverviewRequested();
                return true;
            }

            int itemCount = _isRootOverviewMode ? _allFolders.Count : (_subFolders.Count + _items.Count);
            if (itemCount == 0)
            {
                return false;
            }

            if (key == Key.Enter)
            {
                int idx = (_selectedIndex >= 0 && _selectedIndex < itemCount) ? _selectedIndex : 0;
                if (_isRootOverviewMode)
                {
                    RaiseOverviewFolderSelected(_allFolders[idx]);
                }
                else if (idx < _subFolders.Count)
                {
                    RaiseSubFolderSelected(_subFolders[idx]);
                }
                else
                {
                    LaunchItemAndHide(_items[idx - _subFolders.Count]);
                }
                return true;
            }

            int nextIndex = _selectedIndex;
            if (nextIndex < 0)
            {
                nextIndex = 0;
            }

            int cols = Math.Max(1, _currentColumns);
            int count = itemCount;

            switch (key)
            {
                case Key.Left:
                    if (nextIndex > 0)
                    {
                        nextIndex--;
                    }
                    break;

                case Key.Right:
                    if (nextIndex < count - 1)
                    {
                        nextIndex++;
                    }
                    break;

                case Key.Up:
                    if (nextIndex - cols >= 0)
                    {
                        nextIndex -= cols;
                    }
                    break;

                case Key.Down:
                    if (nextIndex + cols < count)
                    {
                        nextIndex += cols;
                    }
                    else
                    {
                        int curRow = nextIndex / cols;
                        int lastRow = (count - 1) / cols;
                        if (curRow < lastRow)
                        {
                            nextIndex = count - 1;
                        }
                    }
                    break;

                case Key.Home:
                    nextIndex = 0;
                    break;

                case Key.End:
                    nextIndex = count - 1;
                    break;

                default:
                    return false;
            }

            SetSelectedIndex(nextIndex);
            return true;
        }

        private void SetSelectedIndex(int index)
        {
            if (index < 0 || index >= _tileBorders.Count)
            {
                return;
            }

            int old = _selectedIndex;
            _selectedIndex = index;
            if (old >= 0 && old < _tileBorders.Count && old != index)
            {
                UpdateTileVisual(old);
            }
            UpdateTileVisual(index);
            _tileBorders[index].BringIntoView();
        }

        private void RefreshAllTileVisuals()
        {
            for (int i = 0; i < _tileBorders.Count; i++)
            {
                UpdateTileVisual(i);
            }
        }

        private void UpdateTileVisual(int index)
        {
            if (index < 0 || index >= _tileBorders.Count)
            {
                return;
            }

            Border tile = _tileBorders[index];
            bool isSelected = (index == _selectedIndex);
            bool isHovered = (index == _hoveredIndex);
            bool isPressed = (index == _pressedIndex);

            ThemePalette p = _palette ?? ThemePalette.CreateDark(false);
            if (isPressed)
            {
                tile.Background = p.PressedBackground;
                tile.BorderBrush = p.PressedBorder;
            }
            else if (isSelected)
            {
                tile.Background = p.SelectedBackground;
                tile.BorderBrush = p.SelectedBorder;
            }
            else if (isHovered)
            {
                tile.Background = p.HoverBackground;
                tile.BorderBrush = p.HoverBorder;
            }
            else
            {
                tile.Background = Brushes.Transparent;
                tile.BorderBrush = Brushes.Transparent;
            }
        }

        private void UpdateTileTextColors()
        {
            if (_palette == null)
            {
                return;
            }
            for (int i = 0; i < _tileBorders.Count; i++)
            {
                StackPanel sp = _tileBorders[i].Child as StackPanel;
                if (sp != null && sp.Children.Count >= 2)
                {
                    TextBlock label = sp.Children[1] as TextBlock;
                    if (label != null)
                    {
                        label.Foreground = _palette.TextPrimary;
                    }
                }
            }
        }

        private void UpdateMaxHeight()
        {
            double dpiY = ResolveTargetDpiY();
            Rect workRectPx = ResolveTargetWorkAreaRectPx();
            double workH = (workRectPx.Height > 0)
                ? (workRectPx.Height / dpiY)
                : SystemParameters.WorkArea.Height;

            double maxH = Math.Min(_maxPanelHeightDip, Math.Max(160.0, workH * 0.70));
            _scrollViewer.MaxHeight = maxH;
        }

        private double ResolveTargetDpiX()
        {
            if (_isCursorAnchored && _cursorMonitorInfo != null && _cursorMonitorInfo.DpiScaleX > 0.1)
            {
                return _cursorMonitorInfo.DpiScaleX;
            }
            if (_currentAnchor != null && _currentAnchor.DpiScaleX > 0.1)
            {
                return _currentAnchor.DpiScaleX;
            }
            if (_currentDpiScaleX > 0.1)
            {
                return _currentDpiScaleX;
            }
            if (_currentGeometry != null && _currentGeometry.MonitorDpiScaleX > 0.1)
            {
                return _currentGeometry.MonitorDpiScaleX;
            }
            return 1.0;
        }

        private double ResolveTargetDpiY()
        {
            if (_isCursorAnchored && _cursorMonitorInfo != null && _cursorMonitorInfo.DpiScaleY > 0.1)
            {
                return _cursorMonitorInfo.DpiScaleY;
            }
            if (_currentAnchor != null && _currentAnchor.DpiScaleY > 0.1)
            {
                return _currentAnchor.DpiScaleY;
            }
            if (_currentDpiScaleY > 0.1)
            {
                return _currentDpiScaleY;
            }
            if (_currentGeometry != null && _currentGeometry.MonitorDpiScaleY > 0.1)
            {
                return _currentGeometry.MonitorDpiScaleY;
            }
            return 1.0;
        }

        private Rect ResolveTargetWorkAreaRectPx()
        {
            if (_isCursorAnchored && _cursorMonitorInfo != null &&
                _cursorMonitorInfo.WorkAreaRectPx.Width > 0 && _cursorMonitorInfo.WorkAreaRectPx.Height > 0)
            {
                return _cursorMonitorInfo.WorkAreaRectPx;
            }
            if (_currentAnchor != null && _currentAnchor.MonitorWorkAreaPx.Width > 0 && _currentAnchor.MonitorWorkAreaPx.Height > 0)
            {
                return _currentAnchor.MonitorWorkAreaPx;
            }
            if (_currentGeometry != null && _currentGeometry.WorkAreaRectPx.Width > 0 && _currentGeometry.WorkAreaRectPx.Height > 0)
            {
                return _currentGeometry.WorkAreaRectPx;
            }
            return Rect.Empty;
        }

        private void ConfigureHeaderAndFooter(bool isOverview, bool showBackButton, string headerTitle)
        {
            if (isOverview || showBackButton)
            {
                _headerBorder.Visibility = Visibility.Visible;
                _backButton.Visibility = showBackButton ? Visibility.Visible : Visibility.Collapsed;
                _headerTitleText.Text = headerTitle ?? string.Empty;
            }
            else
            {
                _headerBorder.Visibility = Visibility.Collapsed;
                _backButton.Visibility = Visibility.Collapsed;
            }

            _addAppButton.Content = isOverview ? "+ 新建文件夹" : "+ 添加应用";
        }

        private void ApplyThemeColors()
        {
            if (_palette == null)
            {
                _palette = TaskbarGeometryHelper.IsSystemAppsLightTheme()
                    ? ThemePalette.CreateLight(false)
                    : ThemePalette.CreateDark(false);
            }

            _panelBorder.Background = _palette.PanelBackground;
            _emptyTextBlock.Foreground = _palette.TextSecondary;
            _headerBorder.BorderBrush = _palette.FooterSeparator;
            _headerTitleText.Foreground = _palette.TextPrimary;
            _backButton.Foreground = _palette.TextPrimary;
            _backButton.Background = _palette.FooterButtonBackground;
            _backButton.BorderBrush = _palette.FooterButtonBorder;
            _backButton.Template = CreateFooterButtonTemplate(_palette);

            _footerBorder.BorderBrush = _palette.FooterSeparator;
            _addAppButton.Foreground = _palette.TextPrimary;
            _addAppButton.Background = _palette.FooterButtonBackground;
            _addAppButton.BorderBrush = _palette.FooterButtonBorder;
            _addAppButton.Template = CreateFooterButtonTemplate(_palette);

            DropShadowEffect shadow = _panelBorder.Effect as DropShadowEffect;
            if (shadow != null)
            {
                shadow.Opacity = _palette.ShadowOpacity;
            }

            ApplyBorderColorOnly();
        }

        private void ApplyBorderColorOnly()
        {
            if (_palette != null)
            {
                _panelBorder.BorderBrush = _palette.PanelBorder;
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

            double dpiX = ResolveTargetDpiX();
            double dpiY = ResolveTargetDpiY();
            MonitorDisplayInfo monInfo = TaskbarGeometryHelper.QueryMonitorInfoForWindow(hwnd);
            if (_currentAnchor == null && monInfo != null && monInfo.DpiScaleX > 0.1)
            {
                dpiX = monInfo.DpiScaleX;
                dpiY = monInfo.DpiScaleY;
            }

            int wPx = (int)Math.Round((ActualWidth > 0 ? ActualWidth : 300) * dpiX);
            int hPx = (int)Math.Round((ActualHeight > 0 ? ActualHeight : 160) * dpiY);
            int radiusPx = (int)Math.Round(12.0 * dpiX);

            bool isLight = _palette != null && _palette.IsLight;
            bool nextAcrylic = WindowBackdropHelper.TryApplyBackdrop(
                hwnd,
                _enableAcrylic,
                isLight,
                wPx,
                hPx,
                radiusPx,
                _forceAcrylicUnavailableForTest);

            _isAcrylicActive = nextAcrylic;
            Thickness targetMargin = nextAcrylic ? new Thickness(0) : new Thickness(12);
            if (_panelBorder.Margin != targetMargin)
            {
                _panelBorder.Margin = targetMargin;
            }
            DropShadowEffect shadow = _panelBorder.Effect as DropShadowEffect;
            if (shadow != null)
            {
                shadow.Opacity = nextAcrylic ? 0.0 : (_palette != null ? _palette.ShadowOpacity : 0.24);
            }
        }

        private void ConfigureAnimationOriginForEdge(TaskbarEdge edge)
        {
            switch (edge)
            {
                case TaskbarEdge.Top:
                    _panelBorder.RenderTransformOrigin = new Point(0.5, 0.0);
                    break;
                case TaskbarEdge.Left:
                    _panelBorder.RenderTransformOrigin = new Point(0.0, 0.5);
                    break;
                case TaskbarEdge.Right:
                    _panelBorder.RenderTransformOrigin = new Point(1.0, 0.5);
                    break;
                case TaskbarEdge.Bottom:
                default:
                    _panelBorder.RenderTransformOrigin = new Point(0.5, 1.0);
                    break;
            }
        }

        private void RunCursorOpenAnimation()
        {
            int gen = _animationGeneration;
            Duration dur = new Duration(TimeSpan.FromMilliseconds(OpenAnimationMs));
            QuadraticEase ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };

            DoubleAnimation opacityAnim = new DoubleAnimation(0.0, 1.0, dur) { EasingFunction = ease };
            opacityAnim.Completed += delegate
            {
                if (_animationGeneration == gen)
                {
                    _panelBorder.BeginAnimation(UIElement.OpacityProperty, null);
                    _panelBorder.Opacity = 1.0;
                }
            };

            _panelBorder.BeginAnimation(UIElement.OpacityProperty, opacityAnim);
        }

        private void RunOpenAnimation(TaskbarEdge edge)
        {
            int gen = _animationGeneration;
            Duration dur = new Duration(TimeSpan.FromMilliseconds(OpenAnimationMs));
            QuadraticEase ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };

            DoubleAnimation opacityAnim = new DoubleAnimation(0.0, 1.0, dur) { EasingFunction = ease };
            bool horizontal = (edge == TaskbarEdge.Left || edge == TaskbarEdge.Right);
            double startX = edge == TaskbarEdge.Left ? -6.0 : (edge == TaskbarEdge.Right ? 6.0 : 0.0);
            double startY = edge == TaskbarEdge.Top ? -6.0 : (edge == TaskbarEdge.Bottom ? 6.0 : 0.0);

            DoubleAnimation scaleAnim = new DoubleAnimation(0.96, 1.0, dur) { EasingFunction = ease };
            DoubleAnimation slideAnim = new DoubleAnimation(horizontal ? startX : startY, 0.0, dur) { EasingFunction = ease };

            opacityAnim.Completed += delegate
            {
                if (_animationGeneration == gen)
                {
                    _panelBorder.BeginAnimation(UIElement.OpacityProperty, null);
                    _panelBorder.Opacity = 1.0;
                }
            };

            _panelBorder.BeginAnimation(UIElement.OpacityProperty, opacityAnim);
            _scaleTransform.BeginAnimation(horizontal ? ScaleTransform.ScaleXProperty : ScaleTransform.ScaleYProperty, scaleAnim);
            _translateTransform.BeginAnimation(horizontal ? TranslateTransform.XProperty : TranslateTransform.YProperty, slideAnim);
        }

        private void CancelActiveAnimations()
        {
            _panelBorder.BeginAnimation(UIElement.OpacityProperty, null);
            _scaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _scaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            _translateTransform.BeginAnimation(TranslateTransform.XProperty, null);
            _translateTransform.BeginAnimation(TranslateTransform.YProperty, null);
        }

        private static ControlTemplate CreateFooterButtonTemplate(ThemePalette palette)
        {
            ThemePalette p = palette ?? ThemePalette.CreateDark(false);
            ControlTemplate template = new ControlTemplate(typeof(Button));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
            border.Name = "FooterBtnBorder";
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            border.SetValue(Border.PaddingProperty, new Thickness(10, 4, 10, 4));
            border.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderBrushProperty, new Binding("BorderBrush") { RelativeSource = RelativeSource.TemplatedParent });

            FrameworkElementFactory presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(presenter);

            template.VisualTree = border;

            Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, p.FooterButtonHoverBackground, "FooterBtnBorder"));
            template.Triggers.Add(hover);
            return template;
        }

        private void LaunchItemAndHide(AppShortcutItem item)
        {
            HidePanel();
            EventHandler<AppShortcutItem> launchHandler = ItemLaunchRequested;
            if (launchHandler != null && item != null)
            {
                launchHandler(this, item);
            }
            RaiseClosed();
        }

        private void RaiseOverviewFolderSelected(FolderSnapshot folder)
        {
            EventHandler<FolderSnapshot> handler = OverviewFolderSelected;
            if (handler != null && folder != null)
            {
                handler(this, folder);
            }
        }

        private void RaiseSubFolderSelected(FolderSnapshot folder)
        {
            EventHandler<FolderSnapshot> handler = SubFolderSelected;
            if (handler != null && folder != null)
            {
                handler(this, folder);
            }
        }

        private void RaiseBackToRootOverviewRequested()
        {
            EventHandler handler = BackToRootOverviewRequested;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        private void RaiseClosed()
        {
            EventHandler handler = ClosedByUserOrFocusLoss;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }
    }
}
