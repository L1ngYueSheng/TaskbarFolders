using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Threading;
using TaskbarFolders.Data.Diagnostics;
using TaskbarFolders.Data.Models;
using TaskbarFolders.Data.Paths;
using TaskbarFolders.Data.Services;
using TaskbarFolders.Launcher;
using TaskbarFolders.Panel;
using TaskbarFolders.Panel.Models;
using TaskbarFolders.Shell.Host;
using TaskbarFolders.Shell.Interop;
using TaskbarFolders.Shell.Models;
using TaskbarFolders.Shell.Theme;
using TaskbarFolders.Shell.UI;

namespace TaskbarFolders.App
{
    /// <summary>
    /// Coordinates the WPF application lifetime, global exception handling, shell message window,
    /// tray service, and taskbar UI host skeleton.
    /// </summary>
    internal sealed class AppHost
    {
        private readonly string _startupOpenFolderId;
        private readonly int _startupCursorX;
        private readonly int _startupCursorY;
        private readonly bool _hasStartupCursor;

        private System.Windows.Application _wpfApp;
        private ShellMessageWindow _shellWindow;
        private TrayService _trayService;
        private ITaskbarUiHost _taskbarHost;
        private IShortcutLauncher _shortcutLauncher;
        private IFolderPanelHost _panelHost;
        private FolderCatalogService _catalogService;
        private FolderManagementService _folderManager;
        private AppItemManagementService _itemManager;
        private StartupRegistrationService _startupService;
        private SettingsWindow _settingsWindow;
        private ThemeManager _themeManager;
        private bool _exiting;

        public AppHost()
            : this(null, 0, 0, false)
        {
        }

        public AppHost(string startupOpenFolderId, int cursorX, int cursorY, bool hasCursor)
        {
            _startupOpenFolderId = startupOpenFolderId;
            _startupCursorX = cursorX;
            _startupCursorY = cursorY;
            _hasStartupCursor = hasCursor;
        }

        /// <summary>
        /// Starts the background resident message loop and blocks until clean exit.
        /// </summary>
        public int Run()
        {
            // Must be called before any WinForms control or NativeWindow is instantiated.
            System.Windows.Forms.Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

            _wpfApp = new System.Windows.Application();
            _wpfApp.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            HookGlobalExceptionHandlers();

            _wpfApp.Startup += OnStartup;
            _wpfApp.Exit += OnWpfExit;

            AppLogger.Info("Entering WPF resident message loop.");
            int exitCode = _wpfApp.Run();
            AppLogger.Info(string.Format("WPF message loop exited with code {0}.", exitCode));
            return exitCode;
        }

        private void HookGlobalExceptionHandlers()
        {
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
            {
                Exception ex = e.ExceptionObject as Exception;
                AppLogger.Error(
                    string.Format("AppDomain unhandled exception (IsTerminating={0}).", e.IsTerminating),
                    ex);
            };

            _wpfApp.DispatcherUnhandledException += delegate(object sender, DispatcherUnhandledExceptionEventArgs e)
            {
                AppLogger.Error("WPF DispatcherUnhandledException caught.", e.Exception);
                e.Handled = true;
            };

            TaskScheduler.UnobservedTaskException += delegate(object sender, UnobservedTaskExceptionEventArgs e)
            {
                AppLogger.Error("TaskScheduler.UnobservedTaskException caught.", e.Exception);
                e.SetObserved();
            };

            System.Windows.Forms.Application.ThreadException += delegate(object sender, System.Threading.ThreadExceptionEventArgs e)
            {
                AppLogger.Error("WinForms ThreadException caught.", e.Exception);
            };
        }

        private void OnStartup(object sender, StartupEventArgs e)
        {
            try
            {
                _catalogService = new FolderCatalogService();
                _catalogService.CatalogChanged += OnCatalogChanged;
                _catalogService.SettingsChanged += OnSettingsChanged;
                _catalogService.Initialize();
                _folderManager = new FolderManagementService(_catalogService);
                _itemManager = new AppItemManagementService(_catalogService, ShortcutResolver.CreateShortcutFile);
            }
            catch (Exception ex)
            {
                AppLogger.Error("Failed to initialize FolderCatalogService on startup.", ex);
            }

            _startupService = new StartupRegistrationService();

            AppSettings initialSettings = _catalogService != null ? _catalogService.GetSettings() : new AppSettings();
            _themeManager = new ThemeManager();
            _themeManager.ApplySettings(initialSettings);
            _themeManager.ThemeChanged += OnThemeChanged;

            _shellWindow = new ShellMessageWindow();
            _shellWindow.TaskbarCreated += OnTaskbarCreated;
            _shellWindow.SecondInstanceActivated += OnSecondInstanceActivated;
            _shellWindow.GlobalHotkeyPressed += OnGlobalHotkeyPressed;
            _shellWindow.OpenFolderRequested += OnShellOpenFolderRequested;
            _shellWindow.DisplayOrWorkAreaChanged += OnDisplayOrWorkAreaChanged;
            _shellWindow.SystemThemeChanged += OnSystemThemeChanged;
            _shellWindow.CloseRequested += delegate { RequestExit("WM_CLOSE"); };
            _shellWindow.SessionEnding += delegate { RequestExit("WM_ENDSESSION"); };
            ApplyGlobalHotkeyRegistration(initialSettings, false);

            _trayService = new TrayService();
            _trayService.SetSelectedThemeMode(initialSettings.ThemeMode);
            _trayService.CreateFolderRequested += OnCreateFolderRequested;
            _trayService.RenameFolderRequested += OnRenameFolderRequested;
            _trayService.ChangeIconRequested += OnChangeIconRequested;
            _trayService.ResetIconRequested += OnResetIconRequested;
            _trayService.OpenFolderRequested += OnOpenFolderRequested;
            _trayService.DeleteFolderRequested += OnDeleteFolderRequested;
            _trayService.PinFolderRequested += OnPinFolderToTaskbarRequested;
            _trayService.ThemeModeSelected += OnTrayThemeModeSelected;
            _trayService.OpenRootFolderRequested += OnOpenRootFolderRequested;
            _trayService.OpenSettingsRequested += OnOpenSettingsRequested;
            _trayService.ExitRequested += delegate { RequestExit("TrayMenuExit"); };

            _shortcutLauncher = new ShellShortcutLauncher();
            _panelHost = new FolderPanelHost(_shortcutLauncher);
            _panelHost.ApplyAppearance(
                _themeManager.CurrentPalette,
                _themeManager.EnableAcrylic,
                _themeManager.EnableAnimation,
                _themeManager.PanelMaxHeight);
            _panelHost.PanelVisibilityChanged += OnPanelVisibilityChanged;
            _panelHost.CreateFolderRequested += OnCreateFolderRequested;
            _panelHost.RenameFolderRequested += OnRenameFolderRequested;
            _panelHost.ChangeIconRequested += OnChangeIconRequested;
            _panelHost.ResetIconRequested += OnResetIconRequested;
            _panelHost.PinFolderToTaskbarRequested += OnPinFolderToTaskbarRequested;
            _panelHost.OpenFolderRequested += OnOpenFolderRequested;
            _panelHost.DeleteFolderRequested += OnDeleteFolderRequested;
            _panelHost.AddAppsRequested += OnAddAppsRequested;
            _panelHost.ExternalFilesDropped += OnPanelExternalFilesDropped;
            _panelHost.ItemsReorderedRequested += OnPanelItemsReorderedRequested;
            _panelHost.RenameItemRequested += OnPanelRenameItemRequested;
            _panelHost.RemoveItemRequested += OnRemoveItemRequested;
            _panelHost.LaunchErrorOccurred += OnLaunchErrorOccurred;

            _taskbarHost = new TaskbarButtonBarHost(_wpfApp.Dispatcher);
            _taskbarHost.SetBarMode(initialSettings.ButtonBarMode);
            _taskbarHost.ApplyAppearance(_themeManager.CurrentPalette, _themeManager.EnableAcrylic);
            _taskbarHost.OverlaySuppressionChanged += OnOverlaySuppressionChanged;
            _taskbarHost.FolderButtonClicked += OnFolderButtonClicked;
            _taskbarHost.FoldersReorderedRequested += OnFoldersReorderedRequested;
            _taskbarHost.ExternalFilesDropped += OnBarExternalFilesDropped;
            _taskbarHost.CreateFolderRequested += OnCreateFolderRequested;
            _taskbarHost.PinFolderToTaskbarRequested += OnPinFolderToTaskbarRequested;
            _taskbarHost.RenameFolderRequested += OnRenameFolderRequested;
            _taskbarHost.ChangeIconRequested += OnChangeIconRequested;
            _taskbarHost.ResetIconRequested += OnResetIconRequested;
            _taskbarHost.OpenFolderRequested += OnOpenFolderRequested;
            _taskbarHost.RemoveFolderRequested += OnRemoveFolderRequested;
            _taskbarHost.DeleteFolderRequested += OnDeleteFolderRequested;
            _taskbarHost.Initialize();

            if (_catalogService != null)
            {
                IList<FolderSnapshot> initialFolders = _catalogService.GetFolders();
                _taskbarHost.UpdateFolders(initialFolders);
                _trayService.UpdateFoldersMenu(initialFolders);
                SyncPinnedShortcutsSafe(initialFolders);

                if (!string.IsNullOrEmpty(_startupOpenFolderId))
                {
                    DispatchUi(delegate
                    {
                        HandleOpenPinnedFolderRequest(new OpenFolderRequestEventArgs(
                            _startupOpenFolderId,
                            _startupCursorX,
                            _startupCursorY,
                            _hasStartupCursor));
                    });
                }
            }

            AppLogger.Info("TaskbarFolders resident startup complete.");
        }

        private void OnTaskbarCreated(object sender, EventArgs e)
        {
            DispatchUi(delegate
            {
                if (_exiting)
                {
                    return;
                }
                AppLogger.Info("Handling TaskbarCreated: rebuilding tray icon and taskbar UI host.");
                if (_panelHost != null)
                {
                    _panelHost.Hide();
                }
                if (_trayService != null)
                {
                    _trayService.RebuildTrayIcon();
                }
                if (_taskbarHost != null)
                {
                    _taskbarHost.RebuildAfterExplorerRestart();
                }
            });
        }

        private void OnSecondInstanceActivated(object sender, EventArgs e)
        {
            DispatchUi(delegate
            {
                if (_exiting)
                {
                    return;
                }
                AppLogger.Info("Handling second-instance activation on UI thread.");
                if (_taskbarHost != null)
                {
                    _taskbarHost.OnActivated();
                }
                if (_trayService != null)
                {
                    _trayService.ShowBalloon("任务栏文件夹", "程序已在系统托盘中运行。");
                }
            });
        }

        private void OnDisplayOrWorkAreaChanged(object sender, EventArgs e)
        {
            DispatchUi(delegate
            {
                if (_exiting)
                {
                    return;
                }
                if (_panelHost != null)
                {
                    _panelHost.OnDisplayOrTaskbarChanged();
                }
                if (_taskbarHost != null)
                {
                    _taskbarHost.OnDisplayOrTaskbarChanged();
                }
            });
        }

        private void OnOverlaySuppressionChanged(object sender, bool suppressed)
        {
            if (_exiting || _panelHost == null)
            {
                return;
            }
            _panelHost.SetSuppressed(suppressed);
        }

        private void OnSystemThemeChanged(object sender, EventArgs e)
        {
            DispatchUi(delegate
            {
                if (_exiting || _themeManager == null)
                {
                    return;
                }
                _themeManager.NotifySystemThemeChanged();
            });
        }

        private void OnThemeChanged(object sender, ThemePalette palette)
        {
            DispatchUi(delegate
            {
                if (_exiting || _themeManager == null)
                {
                    return;
                }
                ApplyThemeToUi(palette);
            });
        }

        private void OnSettingsChanged(object sender, AppSettings settings)
        {
            DispatchUi(delegate
            {
                if (_exiting || settings == null)
                {
                    return;
                }
                if (_trayService != null)
                {
                    _trayService.SetSelectedThemeMode(settings.ThemeMode);
                }
                if (_taskbarHost != null)
                {
                    _taskbarHost.SetBarMode(settings.ButtonBarMode);
                }
                if (_themeManager != null)
                {
                    _themeManager.ApplySettings(settings);
                }
                ApplyGlobalHotkeyRegistration(settings, true);
                if (_settingsWindow != null)
                {
                    _settingsWindow.ReloadFromServices();
                }
            });
        }

        private void OnTrayThemeModeSelected(object sender, ThemeMode mode)
        {
            if (_exiting || _catalogService == null)
            {
                return;
            }
            AppSettings next = _catalogService.GetSettings();
            next.ThemeMode = mode;
            _catalogService.UpdateSettings(next);
        }

        private void ApplyThemeToUi(ThemePalette palette)
        {
            if (_themeManager == null || palette == null)
            {
                return;
            }
            if (_taskbarHost != null)
            {
                _taskbarHost.ApplyAppearance(palette, _themeManager.EnableAcrylic);
            }
            if (_panelHost != null)
            {
                _panelHost.ApplyAppearance(
                    palette,
                    _themeManager.EnableAcrylic,
                    _themeManager.EnableAnimation,
                    _themeManager.PanelMaxHeight);
            }
            if (_settingsWindow != null)
            {
                _settingsWindow.ApplyTheme(palette);
            }
        }

        private void OnPanelVisibilityChanged(object sender, EventArgs e)
        {
            if (_exiting || _taskbarHost == null || _panelHost == null)
            {
                return;
            }
            _taskbarHost.SetActiveFolder(_panelHost.ActiveFolderId);
        }

        private void OnAddAppsRequested(object sender, string folderId)
        {
            if (_exiting || _itemManager == null || _panelHost == null || string.IsNullOrEmpty(folderId))
            {
                return;
            }

            _panelHost.BeginModalOperation();
            try
            {
                Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog();
                dlg.Title = "添加应用快捷方式";
                dlg.Filter = "应用与快捷方式 (*.lnk;*.url;*.exe)|*.lnk;*.url;*.exe|所有文件 (*.*)|*.*";
                dlg.Multiselect = true;
                dlg.DereferenceLinks = false;
                dlg.CheckFileExists = true;

                if (dlg.ShowDialog() != true || dlg.FileNames == null || dlg.FileNames.Length == 0)
                {
                    return;
                }

                ItemOperationResult res = _itemManager.AddShortcutFiles(folderId, dlg.FileNames);
                if (!res.Success)
                {
                    System.Windows.Forms.MessageBox.Show(
                        res.ErrorMessage,
                        "添加应用",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
            }
            finally
            {
                _panelHost.EndModalOperation();
            }
        }

        private void OnPanelExternalFilesDropped(object sender, ExternalFilesDroppedEventArgs e)
        {
            if (_exiting || _itemManager == null || e == null)
            {
                return;
            }
            HandleDroppedFiles(e.FolderId, e.FilePaths);
        }

        private void OnBarExternalFilesDropped(object sender, FolderFilesDroppedEventArgs e)
        {
            if (_exiting || _itemManager == null || e == null)
            {
                return;
            }
            HandleDroppedFiles(e.FolderId, e.FilePaths);
        }

        private void HandleDroppedFiles(string folderId, string[] filePaths)
        {
            ItemOperationResult res = _itemManager.AddShortcutFiles(folderId, filePaths);
            if (!res.Success)
            {
                if (_panelHost != null)
                {
                    _panelHost.BeginModalOperation();
                }
                try
                {
                    System.Windows.Forms.MessageBox.Show(
                        res.ErrorMessage,
                        "添加应用",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
                finally
                {
                    if (_panelHost != null)
                    {
                        _panelHost.EndModalOperation();
                    }
                }
            }
        }

        private void OnPanelItemsReorderedRequested(object sender, ItemsReorderedEventArgs e)
        {
            if (_exiting || _itemManager == null || e == null)
            {
                return;
            }
            ItemOperationResult res = _itemManager.ReorderItems(e.FolderId, e.OrderedFileNames);
            if (!res.Success)
            {
                AppLogger.Warn(res.ErrorMessage);
            }
        }

        private void OnPanelRenameItemRequested(object sender, RenameItemRequestedEventArgs e)
        {
            if (_exiting || _itemManager == null || _panelHost == null || e == null || e.Item == null)
            {
                return;
            }

            _panelHost.BeginModalOperation();
            try
            {
                FolderNameDialog dlg = new FolderNameDialog("重命名应用", "请输入新的应用名称：", e.Item.DisplayName);
                if (dlg.ShowDialog() != true)
                {
                    return;
                }

                ItemOperationResult res = _itemManager.RenameItem(e.FolderId, e.Item.FileName, dlg.EnteredName);
                if (!res.Success)
                {
                    System.Windows.Forms.MessageBox.Show(
                        res.ErrorMessage,
                        "重命名应用",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
            }
            finally
            {
                _panelHost.EndModalOperation();
            }
        }

        private void OnRemoveItemRequested(object sender, AppShortcutItem item)
        {
            if (_exiting || item == null || _itemManager == null || _catalogService == null)
            {
                return;
            }

            string folderId = _panelHost != null ? _panelHost.ActiveFolderId : null;
            if (string.IsNullOrEmpty(folderId))
            {
                string parentDir = Path.GetDirectoryName(item.FullPath);
                IList<FolderSnapshot> folders = _catalogService.GetFolders();
                for (int i = 0; i < folders.Count; i++)
                {
                    if (string.Equals(folders[i].FullPath, parentDir, StringComparison.OrdinalIgnoreCase))
                    {
                        folderId = folders[i].Id;
                        break;
                    }
                }
            }

            ItemOperationResult res = _itemManager.RemoveItem(folderId, item.FileName);
            if (!res.Success)
            {
                System.Windows.Forms.MessageBox.Show(
                    res.ErrorMessage,
                    "从文件夹移除",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private void OnLaunchErrorOccurred(object sender, string message)
        {
            if (_exiting || string.IsNullOrEmpty(message))
            {
                return;
            }
            System.Windows.Forms.MessageBox.Show(
                message,
                "任务栏文件夹",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        private void OnCatalogChanged(object sender, CatalogChangedEventArgs e)
        {
            int folderCount = e.Folders.Count;
            int totalItems = 0;
            for (int i = 0; i < folderCount; i++)
            {
                totalItems += e.Folders[i].Items != null ? e.Folders[i].Items.Count : 0;
            }
            AppLogger.Info(string.Format(
                "CatalogChanged ({0}): folders={1}, items={2}",
                e.Reason,
                folderCount,
                totalItems));

            DispatchUi(delegate
            {
                if (_exiting)
                {
                    return;
                }

                if (_panelHost != null)
                {
                    _panelHost.UpdateAllFolders(e.Folders);
                }

                if (_taskbarHost != null)
                {
                    _taskbarHost.UpdateFolders(e.Folders);
                    _taskbarHost.SetActiveFolder(_panelHost != null ? _panelHost.ActiveFolderId : null);
                }
                if (_trayService != null)
                {
                    _trayService.UpdateFoldersMenu(e.Folders);
                }
                SyncPinnedShortcutsSafe(e.Folders);
            });
        }

        private void OnGlobalHotkeyPressed(object sender, EventArgs e)
        {
            DispatchUi(delegate
            {
                if (_exiting || _catalogService == null || _panelHost == null)
                {
                    return;
                }

                NativeMethods.POINT pt;
                if (!NativeMethods.GetCursorPos(out pt))
                {
                    pt = new NativeMethods.POINT();
                    pt.X = 400;
                    pt.Y = 300;
                }

                Point cursorPx = new Point(pt.X, pt.Y);
                MonitorDisplayInfo monInfo = TaskbarGeometryHelper.QueryMonitorInfoForPointPx(cursorPx);
                _panelHost.ToggleRootOverviewAtCursor(_catalogService.GetFolders(), cursorPx, monInfo);
                if (_taskbarHost != null)
                {
                    _taskbarHost.SetActiveFolder(_panelHost.ActiveFolderId);
                }
            });
        }

        private void ApplyGlobalHotkeyRegistration(AppSettings settings, bool showFailureBalloon)
        {
            if (_shellWindow == null || settings == null)
            {
                return;
            }
            bool ok = _shellWindow.RegisterGlobalHotkey(
                settings.EnableGlobalHotkey,
                settings.HotkeyModifiers,
                settings.HotkeyVirtualKey);
            if (!ok && showFailureBalloon && _trayService != null && settings.EnableGlobalHotkey)
            {
                _trayService.ShowBalloon(
                    "快捷键冲突",
                    string.Format(
                        "无法注册全局快捷键 {0}，可能已被其他程序占用，请在设置中更换按键。",
                        HotkeyDisplayFormatter.Format(settings.HotkeyModifiers, settings.HotkeyVirtualKey)));
            }
        }

        private void OnShellOpenFolderRequested(object sender, OpenFolderRequestEventArgs e)
        {
            DispatchUi(delegate
            {
                HandleOpenPinnedFolderRequest(e);
            });
        }

        private void HandleOpenPinnedFolderRequest(OpenFolderRequestEventArgs req)
        {
            if (_exiting || req == null || string.IsNullOrEmpty(req.FolderId) || _catalogService == null || _panelHost == null)
            {
                return;
            }

            IList<FolderSnapshot> folders = _catalogService.GetFolders();
            FolderSnapshot target = null;
            for (int i = 0; i < folders.Count; i++)
            {
                if (string.Equals(folders[i].Id, req.FolderId, StringComparison.OrdinalIgnoreCase))
                {
                    target = folders[i];
                    break;
                }
            }

            if (target == null)
            {
                AppLogger.Warn("Pinned folder request not found for Id=" + req.FolderId);
                return;
            }

            NativeMethods.POINT pt = new NativeMethods.POINT();
            if (req.HasCursorPosition)
            {
                pt.X = req.CursorX;
                pt.Y = req.CursorY;
            }
            else if (!NativeMethods.GetCursorPos(out pt))
            {
                pt.X = 400;
                pt.Y = 1040;
            }

            TaskbarGeometry geo = TaskbarGeometryHelper.QueryTaskbarGeometry();
            MonitorDisplayInfo monInfo = TaskbarGeometryHelper.QueryMonitorInfoForPointPx(new Point(pt.X, pt.Y));
            double scaleX = (monInfo != null && monInfo.DpiScaleX > 0.1) ? monInfo.DpiScaleX : geo.MonitorDpiScaleX;
            double scaleY = (monInfo != null && monInfo.DpiScaleY > 0.1) ? monInfo.DpiScaleY : geo.MonitorDpiScaleY;

            double btnPxW = Math.Round(40.0 * scaleX);
            double btnPxH = Math.Round(40.0 * scaleY);
            Rect tbPx = geo.TaskbarRectPx;
            double anchorX = pt.X - (btnPxW / 2.0);
            double anchorY = tbPx.Height > 0 ? tbPx.Top : (pt.Y - (btnPxH / 2.0));
            if (geo.Edge == TaskbarEdge.Top)
            {
                anchorY = tbPx.Bottom - btnPxH;
            }
            else if (geo.Edge == TaskbarEdge.Left)
            {
                anchorX = tbPx.Right - btnPxW;
                anchorY = pt.Y - (btnPxH / 2.0);
            }
            else if (geo.Edge == TaskbarEdge.Right)
            {
                anchorX = tbPx.Left;
                anchorY = pt.Y - (btnPxH / 2.0);
            }

            Rect btnScreenPx = new Rect(anchorX, anchorY, btnPxW, btnPxH);
            FolderAnchorInfo anchor = new FolderAnchorInfo();
            anchor.FolderId = target.Id;
            anchor.FolderName = target.FolderName;
            anchor.ButtonScreenBoundsPx = btnScreenPx;
            anchor.ButtonBoundsDip = new Rect(anchorX / scaleX, anchorY / scaleY, btnPxW / scaleX, btnPxH / scaleY);
            anchor.TaskbarBoundsPx = geo.TaskbarRectPx;
            anchor.MonitorBoundsPx = (monInfo != null && monInfo.MonitorRectPx.Width > 0) ? monInfo.MonitorRectPx : geo.MonitorRectPx;
            anchor.MonitorWorkAreaPx = (monInfo != null && monInfo.WorkAreaRectPx.Width > 0) ? monInfo.WorkAreaRectPx : geo.WorkAreaRectPx;
            anchor.TaskbarEdge = geo.Edge;
            anchor.DpiScaleX = scaleX;
            anchor.DpiScaleY = scaleY;

            _panelHost.ToggleFolder(target, anchor);
            if (_taskbarHost != null)
            {
                _taskbarHost.SetActiveFolder(_panelHost.ActiveFolderId);
            }
        }

        private void OnPinFolderToTaskbarRequested(object sender, FolderSnapshot folder)
        {
            if (_exiting || folder == null)
            {
                return;
            }

            if (_panelHost != null)
            {
                _panelHost.BeginModalOperation();
            }
            try
            {
                string exePath = ResolveCurrentExecutablePath();
                string lnkPath = PinnedShortcutService.CreateOrUpdateFolderShortcut(folder, exePath, null);
                PinnedShortcutService.OpenAndSelectShortcutInExplorer(lnkPath);

                string lnkFileName = Path.GetFileName(lnkPath);
                string guide = string.Format(
                    "已为您生成并定位“{0}”的任务栏固定快捷方式：\n{1}\n\n" +
                    "【固定到任务栏（2 步）】\n" +
                    "1. 在刚刚打开的资源管理器窗口中，直接将“{0}”拖到系统任务栏上；\n" +
                    "   或右键点击“{0}”→ 选择“固定到任务栏”（Win11 可先点“显示更多选项”）。\n" +
                    "2. 固定后可像普通程序图标一样自由拖动排位，点击即可在正上方弹出文件夹面板。\n\n" +
                    "提示：若先固定后又更换了自定义图标，请先右键任务栏旧图标选“从任务栏取消固定”，再重新固定一次即可刷新图标。",
                    lnkFileName,
                    lnkPath);

                System.Windows.Forms.MessageBox.Show(
                    guide,
                    "如何将文件夹固定到任务栏",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                AppLogger.Error("Failed to prepare pinnable shortcut for folder '" + folder.FolderName + "'.", ex);
                System.Windows.Forms.MessageBox.Show(
                    "生成可固定任务栏快捷方式失败：\n" + ex.Message,
                    "固定到任务栏",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
            finally
            {
                if (_panelHost != null)
                {
                    _panelHost.EndModalOperation();
                }
            }
        }

        private void SyncPinnedShortcutsSafe(IList<FolderSnapshot> folders)
        {
            try
            {
                string exePath = ResolveCurrentExecutablePath();
                if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                {
                    PinnedShortcutService.SyncAllShortcuts(folders, exePath, null);
                }
            }
            catch (Exception ex)
            {
                AppLogger.Warn("SyncPinnedShortcutsSafe failed: " + ex.Message);
            }
        }

        private static string ResolveCurrentExecutablePath()
        {
            try
            {
                Process proc = Process.GetCurrentProcess();
                if (proc != null && proc.MainModule != null && !string.IsNullOrEmpty(proc.MainModule.FileName))
                {
                    return proc.MainModule.FileName;
                }
            }
            catch
            {
                // Fallback below.
            }
            Assembly asm = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
            return asm != null ? asm.Location : string.Empty;
        }

        private void OnFolderButtonClicked(object sender, FolderButtonClickedEventArgs e)
        {
            if (_exiting || e == null || e.Folder == null)
            {
                return;
            }
            if (_panelHost != null)
            {
                _panelHost.ToggleFolder(e.Folder, e.Anchor);
                if (_taskbarHost != null)
                {
                    _taskbarHost.SetActiveFolder(_panelHost.ActiveFolderId);
                }
            }
        }

        private void OnFoldersReorderedRequested(object sender, IList<string> orderedIds)
        {
            if (_exiting || _catalogService == null || orderedIds == null)
            {
                return;
            }
            try
            {
                _catalogService.ReorderFolders(orderedIds);
            }
            catch (Exception ex)
            {
                AppLogger.Error("Failed to reorder taskbar folders.", ex);
                System.Windows.Forms.MessageBox.Show(
                    "保存按钮顺序失败：\n" + ex.Message,
                    "任务栏文件夹",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private void OnCreateFolderRequested(object sender, EventArgs e)
        {
            if (_exiting || _folderManager == null)
            {
                return;
            }

            if (_panelHost != null)
            {
                _panelHost.BeginModalOperation();
            }
            try
            {
                FolderNameDialog dlg = new FolderNameDialog("新建文件夹", "请输入新文件夹的名称：", string.Empty);
                if (dlg.ShowDialog() != true)
                {
                    return;
                }

                FolderOperationResult res = _folderManager.CreateFolder(dlg.EnteredName);
                if (!res.Success && !res.Cancelled)
                {
                    System.Windows.Forms.MessageBox.Show(
                        res.ErrorMessage,
                        "新建文件夹",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
            }
            finally
            {
                if (_panelHost != null)
                {
                    _panelHost.EndModalOperation();
                }
            }
        }

        private void OnRenameFolderRequested(object sender, FolderSnapshot folder)
        {
            if (_exiting || folder == null || _folderManager == null)
            {
                return;
            }

            if (_panelHost != null)
            {
                _panelHost.BeginModalOperation();
            }
            try
            {
                RenameFolderDialog dlg = new RenameFolderDialog(folder.FolderName);
                if (dlg.ShowDialog() != true)
                {
                    return;
                }

                FolderOperationResult res = _folderManager.RenameFolder(folder.Id, dlg.NewFolderName);
                if (!res.Success && !res.Cancelled)
                {
                    System.Windows.Forms.MessageBox.Show(
                        res.ErrorMessage,
                        "重命名文件夹",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
            }
            finally
            {
                if (_panelHost != null)
                {
                    _panelHost.EndModalOperation();
                }
            }
        }

        private void OnChangeIconRequested(object sender, FolderSnapshot folder)
        {
            if (_exiting || folder == null || _folderManager == null)
            {
                return;
            }

            if (_panelHost != null)
            {
                _panelHost.BeginModalOperation();
            }
            try
            {
                Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog();
                dlg.Title = "选择文件夹图标 - " + folder.FolderName;
                dlg.Filter = "图标与程序文件 (*.ico;*.png;*.exe;*.dll)|*.ico;*.png;*.exe;*.dll|所有文件 (*.*)|*.*";
                dlg.CheckFileExists = true;

                if (dlg.ShowDialog() != true)
                {
                    return;
                }

                FolderOperationResult res = _folderManager.ChangeFolderIcon(folder.Id, dlg.FileName);
                if (!res.Success)
                {
                    System.Windows.Forms.MessageBox.Show(
                        res.ErrorMessage,
                        "更换图标",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
            }
            finally
            {
                if (_panelHost != null)
                {
                    _panelHost.EndModalOperation();
                }
            }
        }

        private void OnResetIconRequested(object sender, FolderSnapshot folder)
        {
            if (_exiting || folder == null || _folderManager == null)
            {
                return;
            }

            FolderOperationResult res = _folderManager.ChangeFolderIcon(folder.Id, null);
            if (!res.Success)
            {
                System.Windows.Forms.MessageBox.Show(
                    res.ErrorMessage,
                    "恢复默认图标",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        private void OnDeleteFolderRequested(object sender, FolderSnapshot folder)
        {
            if (_exiting || folder == null || _folderManager == null)
            {
                return;
            }

            if (_panelHost != null)
            {
                _panelHost.BeginModalOperation();
            }
            try
            {
                FolderOperationResult res = _folderManager.DeleteFolder(folder.Id, delegate(FolderSnapshot target)
                {
                    int itemCount = target.Items != null ? target.Items.Count : 0;
                    string prompt = string.Format(
                        "确定要删除文件夹“{0}”吗？\n\n该文件夹（包含其中的 {1} 个快捷方式）将被移入系统回收站，并从任务栏移除。",
                        target.FolderName,
                        itemCount);
                    return System.Windows.Forms.MessageBox.Show(
                        prompt,
                        "确认删除文件夹",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning,
                        MessageBoxDefaultButton.Button2) == DialogResult.Yes;
                });

                if (res.Success)
                {
                    if (_panelHost != null &&
                        string.Equals(_panelHost.ActiveFolderId, folder.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        _panelHost.Hide();
                    }
                }
                else if (!res.Cancelled)
                {
                    System.Windows.Forms.MessageBox.Show(
                        res.ErrorMessage,
                        "删除文件夹",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
            }
            finally
            {
                if (_panelHost != null)
                {
                    _panelHost.EndModalOperation();
                }
            }
        }

        private void OnOpenFolderRequested(object sender, FolderSnapshot folder)
        {
            if (_exiting || folder == null)
            {
                return;
            }
            try
            {
                if (!Directory.Exists(folder.FullPath))
                {
                    System.Windows.Forms.MessageBox.Show(
                        "文件夹不存在：\n" + folder.FullPath,
                        "任务栏文件夹",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    return;
                }
                ProcessStartInfo psi = new ProcessStartInfo("explorer.exe", "\"" + folder.FullPath + "\"");
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                AppLogger.Error("Failed to open folder '" + folder.FullPath + "'.", ex);
                System.Windows.Forms.MessageBox.Show(
                    "无法打开文件夹：\n" + ex.Message,
                    "任务栏文件夹",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private void OnRemoveFolderRequested(object sender, FolderSnapshot folder)
        {
            if (_exiting || folder == null || _catalogService == null)
            {
                return;
            }
            try
            {
                if (_panelHost != null &&
                    string.Equals(_panelHost.ActiveFolderId, folder.Id, StringComparison.OrdinalIgnoreCase))
                {
                    _panelHost.Hide();
                }
                _catalogService.ExcludeFolder(folder.Id);
                AppLogger.Info("Removed folder from taskbar (disk folder preserved): " + folder.FolderName);
            }
            catch (Exception ex)
            {
                AppLogger.Error("Failed to remove folder from taskbar: " + folder.FolderName, ex);
                System.Windows.Forms.MessageBox.Show(
                    "从任务栏移除失败：\n" + ex.Message,
                    "任务栏文件夹",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private void OnOpenRootFolderRequested(object sender, EventArgs e)
        {
            try
            {
                string rootPath = _catalogService != null
                    ? _catalogService.RootFolder
                    : AppPaths.EnsureDefaultRootFolderExists();
                if (!Directory.Exists(rootPath))
                {
                    Directory.CreateDirectory(rootPath);
                }
                AppLogger.Info("Opening root folder in Explorer: " + rootPath);
                ProcessStartInfo psi = new ProcessStartInfo("explorer.exe", "\"" + rootPath + "\"");
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                AppLogger.Error("Failed to open root folder.", ex);
                System.Windows.Forms.MessageBox.Show(
                    "无法打开文件夹根目录：\n" + ex.Message,
                    "任务栏文件夹",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private void OnOpenSettingsRequested(object sender, EventArgs e)
        {
            if (_exiting || _catalogService == null)
            {
                return;
            }

            AppLogger.Info("Opening settings window.");
            if (_settingsWindow != null)
            {
                if (_settingsWindow.WindowState == WindowState.Minimized)
                {
                    _settingsWindow.WindowState = WindowState.Normal;
                }
                _settingsWindow.ReloadFromServices();
                _settingsWindow.Show();
                _settingsWindow.Activate();
                _settingsWindow.Focus();
                return;
            }

            ThemePalette palette = _themeManager != null ? _themeManager.CurrentPalette : null;
            _settingsWindow = new SettingsWindow(_catalogService, _startupService, palette);
            _settingsWindow.Closed += delegate
            {
                _settingsWindow = null;
            };
            _settingsWindow.Show();
            _settingsWindow.Activate();
        }

        private void DispatchUi(Action action)
        {
            if (_wpfApp != null && _wpfApp.Dispatcher != null)
            {
                _wpfApp.Dispatcher.BeginInvoke(action);
            }
        }

        private void RequestExit(string source)
        {
            DispatchUi(delegate
            {
                if (_exiting)
                {
                    return;
                }
                _exiting = true;

                AppLogger.Info("Clean exit requested from: " + source);
                DisposeHostResources();

                if (_wpfApp != null)
                {
                    _wpfApp.Shutdown(0);
                }
            });
        }

        private void OnWpfExit(object sender, ExitEventArgs e)
        {
            DisposeHostResources();
            AppLogger.Info("TaskbarFolders cleanly shut down.");
        }

        private void DisposeHostResources()
        {
            if (_settingsWindow != null)
            {
                try
                {
                    _settingsWindow.Close();
                }
                catch
                {
                    // Ignore window close failure during teardown.
                }
                _settingsWindow = null;
            }
            if (_catalogService != null)
            {
                _catalogService.CatalogChanged -= OnCatalogChanged;
                _catalogService.SettingsChanged -= OnSettingsChanged;
                _catalogService.Dispose();
                _catalogService = null;
            }
            if (_themeManager != null)
            {
                _themeManager.ThemeChanged -= OnThemeChanged;
                _themeManager.Dispose();
                _themeManager = null;
            }
            if (_trayService != null)
            {
                _trayService.CreateFolderRequested -= OnCreateFolderRequested;
                _trayService.RenameFolderRequested -= OnRenameFolderRequested;
                _trayService.ChangeIconRequested -= OnChangeIconRequested;
                _trayService.ResetIconRequested -= OnResetIconRequested;
                _trayService.OpenFolderRequested -= OnOpenFolderRequested;
                _trayService.DeleteFolderRequested -= OnDeleteFolderRequested;
                _trayService.PinFolderRequested -= OnPinFolderToTaskbarRequested;
                _trayService.ThemeModeSelected -= OnTrayThemeModeSelected;
                _trayService.Dispose();
                _trayService = null;
            }
            if (_panelHost != null)
            {
                _panelHost.PanelVisibilityChanged -= OnPanelVisibilityChanged;
                _panelHost.CreateFolderRequested -= OnCreateFolderRequested;
                _panelHost.RenameFolderRequested -= OnRenameFolderRequested;
                _panelHost.ChangeIconRequested -= OnChangeIconRequested;
                _panelHost.ResetIconRequested -= OnResetIconRequested;
                _panelHost.PinFolderToTaskbarRequested -= OnPinFolderToTaskbarRequested;
                _panelHost.OpenFolderRequested -= OnOpenFolderRequested;
                _panelHost.DeleteFolderRequested -= OnDeleteFolderRequested;
                _panelHost.AddAppsRequested -= OnAddAppsRequested;
                _panelHost.ExternalFilesDropped -= OnPanelExternalFilesDropped;
                _panelHost.ItemsReorderedRequested -= OnPanelItemsReorderedRequested;
                _panelHost.RenameItemRequested -= OnPanelRenameItemRequested;
                _panelHost.RemoveItemRequested -= OnRemoveItemRequested;
                _panelHost.LaunchErrorOccurred -= OnLaunchErrorOccurred;
                _panelHost.Dispose();
                _panelHost = null;
            }
            if (_taskbarHost != null)
            {
                _taskbarHost.OverlaySuppressionChanged -= OnOverlaySuppressionChanged;
                _taskbarHost.FolderButtonClicked -= OnFolderButtonClicked;
                _taskbarHost.FoldersReorderedRequested -= OnFoldersReorderedRequested;
                _taskbarHost.ExternalFilesDropped -= OnBarExternalFilesDropped;
                _taskbarHost.CreateFolderRequested -= OnCreateFolderRequested;
                _taskbarHost.PinFolderToTaskbarRequested -= OnPinFolderToTaskbarRequested;
                _taskbarHost.RenameFolderRequested -= OnRenameFolderRequested;
                _taskbarHost.ChangeIconRequested -= OnChangeIconRequested;
                _taskbarHost.ResetIconRequested -= OnResetIconRequested;
                _taskbarHost.OpenFolderRequested -= OnOpenFolderRequested;
                _taskbarHost.RemoveFolderRequested -= OnRemoveFolderRequested;
                _taskbarHost.DeleteFolderRequested -= OnDeleteFolderRequested;
                _taskbarHost.Dispose();
                _taskbarHost = null;
            }
            if (_shellWindow != null)
            {
                _shellWindow.GlobalHotkeyPressed -= OnGlobalHotkeyPressed;
                _shellWindow.OpenFolderRequested -= OnShellOpenFolderRequested;
                _shellWindow.DisplayOrWorkAreaChanged -= OnDisplayOrWorkAreaChanged;
                _shellWindow.SystemThemeChanged -= OnSystemThemeChanged;
                _shellWindow.Dispose();
                _shellWindow = null;
            }
        }
    }
}
