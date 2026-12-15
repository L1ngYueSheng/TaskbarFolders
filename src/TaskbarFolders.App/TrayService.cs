using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using TaskbarFolders.Data.Diagnostics;
using TaskbarFolders.Data.Models;

namespace TaskbarFolders.App
{
    /// <summary>
    /// Manages the system tray icon and its Simplified Chinese context menu.
    /// </summary>
    internal sealed class TrayService : IDisposable
    {
        private NotifyIcon _notifyIcon;
        private ContextMenuStrip _contextMenu;
        private ToolStripMenuItem _manageFoldersMenu;
        private ToolStripMenuItem _pinFoldersMenu;
        private ToolStripMenuItem _themeAutoItem;
        private ToolStripMenuItem _themeLightItem;
        private ToolStripMenuItem _themeDarkItem;
        private Icon _appIcon;
        private bool _disposed;

        public event EventHandler CreateFolderRequested;
        public event EventHandler<FolderSnapshot> RenameFolderRequested;
        public event EventHandler<FolderSnapshot> ChangeIconRequested;
        public event EventHandler<FolderSnapshot> ResetIconRequested;
        public event EventHandler<FolderSnapshot> OpenFolderRequested;
        public event EventHandler<FolderSnapshot> DeleteFolderRequested;
        public event EventHandler<FolderSnapshot> PinFolderRequested;
        public event EventHandler<ThemeMode> ThemeModeSelected;
        public event EventHandler OpenRootFolderRequested;
        public event EventHandler OpenSettingsRequested;
        public event EventHandler ExitRequested;

        public TrayService()
        {
            _appIcon = LoadApplicationIcon();
            _contextMenu = BuildContextMenu();
            CreateNotifyIcon();
        }

        /// <summary>
        /// Rebuilds the tray icon after Explorer restarts and broadcasts TaskbarCreated.
        /// </summary>
        public void RebuildTrayIcon()
        {
            if (_disposed)
            {
                return;
            }

            DisposeNotifyIconOnly();
            CreateNotifyIcon();
            AppLogger.Info("System tray NotifyIcon rebuilt.");
        }

        public void UpdateFoldersMenu(IList<FolderSnapshot> folders)
        {
            if (_disposed || _pinFoldersMenu == null)
            {
                return;
            }

            _pinFoldersMenu.DropDownItems.Clear();
            if (_manageFoldersMenu != null)
            {
                _manageFoldersMenu.DropDownItems.Clear();
            }

            if (folders == null || folders.Count == 0)
            {
                ToolStripMenuItem emptyItem = new ToolStripMenuItem("（请先新建文件夹）");
                emptyItem.Enabled = false;
                _pinFoldersMenu.DropDownItems.Add(emptyItem);

                if (_manageFoldersMenu != null)
                {
                    ToolStripMenuItem emptyManage = new ToolStripMenuItem("（请先新建文件夹）");
                    emptyManage.Enabled = false;
                    _manageFoldersMenu.DropDownItems.Add(emptyManage);
                }
                return;
            }

            for (int i = 0; i < folders.Count; i++)
            {
                FolderSnapshot folder = folders[i];
                if (folder == null)
                {
                    continue;
                }
                FolderSnapshot captured = folder;

                ToolStripMenuItem pinItem = new ToolStripMenuItem(folder.FolderName + "...");
                pinItem.Click += delegate
                {
                    RaiseFolderEvent(PinFolderRequested, captured);
                };
                _pinFoldersMenu.DropDownItems.Add(pinItem);

                if (_manageFoldersMenu != null)
                {
                    ToolStripMenuItem folderSub = new ToolStripMenuItem(folder.FolderName);

                    ToolStripMenuItem changeIconItem = new ToolStripMenuItem("更换图标...");
                    changeIconItem.Click += delegate { RaiseFolderEvent(ChangeIconRequested, captured); };

                    ToolStripMenuItem resetIconItem = new ToolStripMenuItem("恢复默认图标");
                    resetIconItem.Enabled = !string.IsNullOrEmpty(folder.IconPath);
                    resetIconItem.Click += delegate { RaiseFolderEvent(ResetIconRequested, captured); };

                    ToolStripMenuItem renameItem = new ToolStripMenuItem("重命名");
                    renameItem.Click += delegate { RaiseFolderEvent(RenameFolderRequested, captured); };

                    ToolStripMenuItem subPinItem = new ToolStripMenuItem("固定到任务栏...");
                    subPinItem.Click += delegate { RaiseFolderEvent(PinFolderRequested, captured); };

                    ToolStripMenuItem openDirItem = new ToolStripMenuItem("打开文件夹");
                    openDirItem.Click += delegate { RaiseFolderEvent(OpenFolderRequested, captured); };

                    ToolStripMenuItem deleteItem = new ToolStripMenuItem("删除文件夹...");
                    deleteItem.Click += delegate { RaiseFolderEvent(DeleteFolderRequested, captured); };

                    folderSub.DropDownItems.Add(changeIconItem);
                    folderSub.DropDownItems.Add(resetIconItem);
                    folderSub.DropDownItems.Add(new ToolStripSeparator());
                    folderSub.DropDownItems.Add(renameItem);
                    folderSub.DropDownItems.Add(subPinItem);
                    folderSub.DropDownItems.Add(openDirItem);
                    folderSub.DropDownItems.Add(new SeparatorSubstitute());
                    folderSub.DropDownItems.Add(deleteItem);

                    _manageFoldersMenu.DropDownItems.Add(folderSub);
                }
            }
        }

        private sealed class SeparatorSubstitute : ToolStripSeparator
        {
        }

        public void SetSelectedThemeMode(ThemeMode mode)
        {
            if (_themeAutoItem != null)
            {
                _themeAutoItem.Checked = (mode == ThemeMode.Auto);
            }
            if (_themeLightItem != null)
            {
                _themeLightItem.Checked = (mode == ThemeMode.Light);
            }
            if (_themeDarkItem != null)
            {
                _themeDarkItem.Checked = (mode == ThemeMode.Dark);
            }
        }

        /// <summary>
        /// Displays a short tray balloon tip.
        /// </summary>
        public void ShowBalloon(string title, string text)
        {
            if (_disposed || _notifyIcon == null)
            {
                return;
            }

            try
            {
                _notifyIcon.ShowBalloonTip(2500, title, text, ToolTipIcon.Info);
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Failed to show tray balloon tip: " + ex.Message);
            }
        }

        private ContextMenuStrip BuildContextMenu()
        {
            ContextMenuStrip menu = new ContextMenuStrip();

            ToolStripMenuItem createItem = new ToolStripMenuItem("新建文件夹");
            createItem.Click += delegate
            {
                RaiseEvent(CreateFolderRequested);
            };

            ToolStripMenuItem openRootItem = new ToolStripMenuItem("打开文件夹根目录");
            openRootItem.Click += delegate
            {
                RaiseEvent(OpenRootFolderRequested);
            };

            _manageFoldersMenu = new ToolStripMenuItem("文件夹管理（改图标/重命名）");
            _pinFoldersMenu = new ToolStripMenuItem("固定文件夹到任务栏");
            UpdateFoldersMenu(null);

            ToolStripMenuItem themeMenu = new ToolStripMenuItem("主题");
            _themeAutoItem = new ToolStripMenuItem("跟随系统");
            _themeAutoItem.Checked = true;
            _themeAutoItem.Click += delegate { RaiseThemeSelected(ThemeMode.Auto); };

            _themeLightItem = new ToolStripMenuItem("浅色");
            _themeLightItem.Click += delegate { RaiseThemeSelected(ThemeMode.Light); };

            _themeDarkItem = new ToolStripMenuItem("深色");
            _themeDarkItem.Click += delegate { RaiseThemeSelected(ThemeMode.Dark); };

            themeMenu.DropDownItems.Add(_themeAutoItem);
            themeMenu.DropDownItems.Add(_themeLightItem);
            themeMenu.DropDownItems.Add(_themeDarkItem);

            ToolStripMenuItem settingsItem = new ToolStripMenuItem("设置");
            settingsItem.Click += delegate
            {
                RaiseEvent(OpenSettingsRequested);
            };

            ToolStripMenuItem exitItem = new ToolStripMenuItem("退出");
            exitItem.Click += delegate
            {
                RaiseEvent(ExitRequested);
            };

            menu.Items.Add(createItem);
            menu.Items.Add(_manageFoldersMenu);
            menu.Items.Add(_pinFoldersMenu);
            menu.Items.Add(openRootItem);
            menu.Items.Add(themeMenu);
            menu.Items.Add(settingsItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exitItem);

            return menu;
        }

        private void CreateNotifyIcon()
        {
            _notifyIcon = new NotifyIcon();
            _notifyIcon.Text = "任务栏文件夹 (TaskbarFolders)";
            _notifyIcon.Icon = _appIcon;
            _notifyIcon.ContextMenuStrip = _contextMenu;
            _notifyIcon.DoubleClick += delegate
            {
                RaiseEvent(OpenRootFolderRequested);
            };
            _notifyIcon.Visible = true;
        }

        private static Icon LoadApplicationIcon()
        {
            try
            {
                string exePath = Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(exePath))
                {
                    Icon extracted = Icon.ExtractAssociatedIcon(exePath);
                    if (extracted != null)
                    {
                        return extracted;
                    }
                }
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Failed to extract associated application icon: " + ex.Message);
            }

            return (Icon)SystemIcons.Application.Clone();
        }

        private void RaiseFolderEvent(EventHandler<FolderSnapshot> handler, FolderSnapshot folder)
        {
            if (handler != null && folder != null)
            {
                handler(this, folder);
            }
        }

        private void RaiseThemeSelected(ThemeMode mode)
        {
            EventHandler<ThemeMode> handler = ThemeModeSelected;
            if (handler != null)
            {
                handler(this, mode);
            }
        }

        private void RaiseEvent(EventHandler handler)
        {
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        private void DisposeNotifyIconOnly()
        {
            if (_notifyIcon != null)
            {
                try
                {
                    _notifyIcon.Visible = false;
                    _notifyIcon.ContextMenuStrip = null;
                    _notifyIcon.Dispose();
                }
                catch
                {
                    // Ignore teardown errors during shutdown or Explorer restart.
                }
                _notifyIcon = null;
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;

            DisposeNotifyIconOnly();

            if (_contextMenu != null)
            {
                _contextMenu.Dispose();
                _contextMenu = null;
            }

            if (_appIcon != null)
            {
                _appIcon.Dispose();
                _appIcon = null;
            }
        }
    }
}
