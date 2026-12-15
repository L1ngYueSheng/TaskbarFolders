using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TaskbarFolders.Data.Diagnostics;
using TaskbarFolders.Data.Models;
using TaskbarFolders.Data.Paths;
using TaskbarFolders.Data.Services;
using TaskbarFolders.Shell.Interop;
using TaskbarFolders.Shell.Theme;

namespace TaskbarFolders.Shell.UI
{
    /// <summary>
    /// TF-10 settings window for root folder path switching, theme mode, current-user autostart,
    /// panel maximum height, and open/close animation and acrylic preferences.
    /// </summary>
    public sealed class SettingsWindow : Window
    {
        private readonly FolderCatalogService _catalogService;
        private readonly StartupRegistrationService _startupService;

        private readonly List<Border> _sectionCards = new List<Border>();
        private readonly List<TextBlock> _primaryLabels = new List<TextBlock>();
        private readonly List<TextBlock> _secondaryLabels = new List<TextBlock>();

        private readonly TextBox _rootPathBox;
        private readonly Button _browseRootButton;
        private readonly Button _applyRootButton;
        private readonly TextBlock _rootNoticeText;

        private readonly ComboBox _themeCombo;
        private readonly ComboBox _barModeCombo;
        private readonly CheckBox _autoStartCheck;
        private readonly CheckBox _hotkeyEnabledCheck;
        private readonly TextBox _hotkeyBox;
        private readonly Button _resetHotkeyButton;
        private readonly Slider _maxHeightSlider;
        private readonly TextBlock _maxHeightValueText;
        private readonly CheckBox _animationCheck;
        private readonly CheckBox _acrylicCheck;

        private readonly TextBlock _statusText;
        private readonly Button _openPinnedDirButton;
        private readonly Button _openRootButton;
        private readonly Button _closeButton;

        private bool _isLoading;
        private uint _capturedHotkeyMods = AppSettings.DefaultHotkeyModifiers;
        private uint _capturedHotkeyVk = AppSettings.DefaultHotkeyVirtualKey;

        public Func<string, string, bool> ConfirmRootFolderChangeForTest { get; set; }

        public SettingsWindow(
            FolderCatalogService catalogService,
            StartupRegistrationService startupService,
            ThemePalette initialPalette)
        {
            if (catalogService == null)
            {
                throw new ArgumentNullException("catalogService");
            }

            _catalogService = catalogService;
            _startupService = startupService ?? new StartupRegistrationService();

            Title = "任务栏文件夹 - 设置";
            Width = 540;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = true;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);

            StackPanel mainStack = new StackPanel();
            mainStack.Margin = new Thickness(18, 16, 18, 16);

            // Section 1: Root folder path
            Border rootCard = CreateSectionCard();
            StackPanel rootStack = new StackPanel();
            rootStack.Children.Add(CreateSectionHeader("文件夹根目录"));

            Grid pathRow = new Grid();
            pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            pathRow.Margin = new Thickness(0, 6, 0, 6);

            _rootPathBox = new TextBox();
            _rootPathBox.FontSize = 12.5;
            _rootPathBox.Padding = new Thickness(6, 5, 6, 5);
            _rootPathBox.VerticalContentAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_rootPathBox, 0);

            _browseRootButton = new Button();
            _browseRootButton.Content = "浏览...";
            _browseRootButton.Width = 70;
            _browseRootButton.Height = 28;
            _browseRootButton.Margin = new Thickness(8, 0, 0, 0);
            _browseRootButton.Click += OnBrowseRootClicked;
            Grid.SetColumn(_browseRootButton, 1);

            _applyRootButton = new Button();
            _applyRootButton.Content = "切换并扫描";
            _applyRootButton.Width = 88;
            _applyRootButton.Height = 28;
            _applyRootButton.Margin = new Thickness(8, 0, 0, 0);
            _applyRootButton.Click += OnApplyRootClicked;
            Grid.SetColumn(_applyRootButton, 2);

            pathRow.Children.Add(_rootPathBox);
            pathRow.Children.Add(_browseRootButton);
            pathRow.Children.Add(_applyRootButton);
            rootStack.Children.Add(pathRow);

            _rootNoticeText = CreateSecondaryText("提示：修改根目录仅切换扫描路径，原目录中的文件夹不会自动搬迁。");
            rootStack.Children.Add(_rootNoticeText);
            rootCard.Child = rootStack;
            mainStack.Children.Add(rootCard);

            // Section 2: Appearance & Panel Behavior
            Border appearanceCard = CreateSectionCard();
            StackPanel appStack = new StackPanel();
            appStack.Children.Add(CreateSectionHeader("外观与面板"));

            Grid themeRow = new Grid();
            themeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            themeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            themeRow.Margin = new Thickness(0, 8, 0, 8);

            TextBlock themeLabel = CreatePrimaryText("主题模式：");
            themeLabel.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(themeLabel, 0);

            _themeCombo = new ComboBox();
            _themeCombo.Width = 180;
            _themeCombo.HorizontalAlignment = HorizontalAlignment.Left;
            _themeCombo.Height = 26;
            _themeCombo.Items.Add(new ComboBoxItem { Content = "跟随系统", Tag = ThemeMode.Auto });
            _themeCombo.Items.Add(new ComboBoxItem { Content = "浅色", Tag = ThemeMode.Light });
            _themeCombo.Items.Add(new ComboBoxItem { Content = "深色", Tag = ThemeMode.Dark });
            _themeCombo.SelectionChanged += OnThemeComboChanged;
            Grid.SetColumn(_themeCombo, 1);

            themeRow.Children.Add(themeLabel);
            themeRow.Children.Add(_themeCombo);
            appStack.Children.Add(themeRow);

            Grid barModeRow = new Grid();
            barModeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            barModeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            barModeRow.Margin = new Thickness(0, 0, 0, 8);

            TextBlock barModeLabel = CreatePrimaryText("任务栏按钮栏：");
            barModeLabel.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(barModeLabel, 0);

            _barModeCombo = new ComboBox();
            _barModeCombo.Width = 260;
            _barModeCombo.HorizontalAlignment = HorizontalAlignment.Left;
            _barModeCombo.Height = 26;
            _barModeCombo.Items.Add(new ComboBoxItem { Content = "仅使用原生固定图标（隐藏悬浮栏，推荐）", Tag = ButtonBarMode.Hidden });
            _barModeCombo.Items.Add(new ComboBoxItem { Content = "贴靠任务栏上方悬浮栏", Tag = ButtonBarMode.FloatingAboveTaskbar });
            _barModeCombo.SelectionChanged += OnBarModeComboChanged;
            Grid.SetColumn(_barModeCombo, 1);

            barModeRow.Children.Add(barModeLabel);
            barModeRow.Children.Add(_barModeCombo);
            appStack.Children.Add(barModeRow);

            TextBlock pinGuideNote = CreateSecondaryText(
                "自定义图标与固定方法：在 Alt+Q 总览中右键文件夹（或右键系统托盘图标）选「更换图标...」或「固定到任务栏...」；在自动打开的文件夹中把 .lnk 直接拖到任务栏（或右键选「固定到任务栏」）即可混排固定。");
            pinGuideNote.Margin = new Thickness(0, 0, 0, 8);
            appStack.Children.Add(pinGuideNote);

            Grid heightRow = new Grid();
            heightRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            heightRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            heightRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });
            heightRow.Margin = new Thickness(0, 4, 0, 10);

            TextBlock heightLabel = CreatePrimaryText("面板最大高度：");
            heightLabel.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(heightLabel, 0);

            _maxHeightSlider = new Slider();
            _maxHeightSlider.Minimum = AppSettings.MinPanelMaxHeight;
            _maxHeightSlider.Maximum = AppSettings.MaxPanelMaxHeight;
            _maxHeightSlider.TickFrequency = 20.0;
            _maxHeightSlider.IsSnapToTickEnabled = true;
            _maxHeightSlider.VerticalAlignment = VerticalAlignment.Center;
            _maxHeightSlider.ValueChanged += OnMaxHeightSliderChanged;
            Grid.SetColumn(_maxHeightSlider, 1);

            _maxHeightValueText = CreatePrimaryText("420 DIP");
            _maxHeightValueText.VerticalAlignment = VerticalAlignment.Center;
            _maxHeightValueText.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(_maxHeightValueText, 2);

            heightRow.Children.Add(heightLabel);
            heightRow.Children.Add(_maxHeightSlider);
            heightRow.Children.Add(_maxHeightValueText);
            appStack.Children.Add(heightRow);

            _animationCheck = new CheckBox();
            _animationCheck.Content = "启用面板打开与关闭动画（不超过 150ms）";
            _animationCheck.FontSize = 12.5;
            _animationCheck.Margin = new Thickness(0, 2, 0, 6);
            _animationCheck.Checked += OnBehaviorToggleChanged;
            _animationCheck.Unchecked += OnBehaviorToggleChanged;
            appStack.Children.Add(_animationCheck);

            _acrylicCheck = new CheckBox();
            _acrylicCheck.Content = "启用亚克力半透明背景（不支持时自动退化为纯色半透明）";
            _acrylicCheck.FontSize = 12.5;
            _acrylicCheck.Margin = new Thickness(0, 2, 0, 2);
            _acrylicCheck.Checked += OnBehaviorToggleChanged;
            _acrylicCheck.Unchecked += OnBehaviorToggleChanged;
            appStack.Children.Add(_acrylicCheck);

            appearanceCard.Child = appStack;
            mainStack.Children.Add(appearanceCard);

            // Section 3: Startup
            Border startupCard = CreateSectionCard();
            StackPanel startupStack = new StackPanel();
            startupStack.Children.Add(CreateSectionHeader("启动选项"));

            _autoStartCheck = new CheckBox();
            _autoStartCheck.Content = "开机自动启动（仅写入当前用户启动项 HKCU\\...\\Run）";
            _autoStartCheck.FontSize = 12.5;
            _autoStartCheck.Margin = new Thickness(0, 8, 0, 4);
            _autoStartCheck.Checked += OnAutoStartCheckChanged;
            _autoStartCheck.Unchecked += OnAutoStartCheckChanged;
            startupStack.Children.Add(_autoStartCheck);

            TextBlock startupNote = CreateSecondaryText("关闭开关将从当前用户启动项移除，不修改系统级注册表，也不需要管理员权限。");
            startupStack.Children.Add(startupNote);

            startupCard.Child = startupStack;
            mainStack.Children.Add(startupCard);

            // Section 4: Global Hotkey (Cursor Root Overview)
            Border hotkeyCard = CreateSectionCard();
            StackPanel hotkeyStack = new StackPanel();
            hotkeyStack.Children.Add(CreateSectionHeader("全局快捷键（鼠标旁总文件夹）"));

            _hotkeyEnabledCheck = new CheckBox();
            _hotkeyEnabledCheck.Content = "按下快捷键在鼠标旁弹出全部文件夹总览（再次按下关闭）";
            _hotkeyEnabledCheck.FontSize = 12.5;
            _hotkeyEnabledCheck.Margin = new Thickness(0, 8, 0, 8);
            _hotkeyEnabledCheck.Checked += OnHotkeyToggleChanged;
            _hotkeyEnabledCheck.Unchecked += OnHotkeyToggleChanged;
            hotkeyStack.Children.Add(_hotkeyEnabledCheck);

            Grid hotkeyRow = new Grid();
            hotkeyRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            hotkeyRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hotkeyRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock hotkeyLabel = CreatePrimaryText("自定义按键：");
            hotkeyLabel.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(hotkeyLabel, 0);

            _hotkeyBox = new TextBox();
            _hotkeyBox.IsReadOnly = true;
            _hotkeyBox.FontSize = 12.5;
            _hotkeyBox.Padding = new Thickness(6, 5, 6, 5);
            _hotkeyBox.VerticalContentAlignment = VerticalAlignment.Center;
            _hotkeyBox.ToolTip = "点击此处后直接按下您想设置的按键组合（例如 Alt+Q、Ctrl+Shift+Space、F8 等）";
            _hotkeyBox.PreviewKeyDown += OnHotkeyBoxPreviewKeyDown;
            Grid.SetColumn(_hotkeyBox, 1);

            _resetHotkeyButton = new Button();
            _resetHotkeyButton.Content = "恢复默认 (Alt+Q)";
            _resetHotkeyButton.Width = 118;
            _resetHotkeyButton.Height = 28;
            _resetHotkeyButton.Margin = new Thickness(8, 0, 0, 0);
            _resetHotkeyButton.Click += OnResetHotkeyClicked;
            Grid.SetColumn(_resetHotkeyButton, 2);

            hotkeyRow.Children.Add(hotkeyLabel);
            hotkeyRow.Children.Add(_hotkeyBox);
            hotkeyRow.Children.Add(_resetHotkeyButton);
            hotkeyStack.Children.Add(hotkeyRow);

            TextBlock hotkeyNote = CreateSecondaryText("总览中点击任意文件夹直接进入内部应用；左上角返回键或 Backspace 可回到总览。");
            hotkeyNote.Margin = new Thickness(0, 6, 0, 0);
            hotkeyStack.Children.Add(hotkeyNote);

            hotkeyCard.Child = hotkeyStack;
            mainStack.Children.Add(hotkeyCard);

            // Footer
            Grid footer = new Grid();
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            footer.Margin = new Thickness(0, 4, 0, 0);

            _statusText = CreateSecondaryText(string.Empty);
            _statusText.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_statusText, 0);

            _openPinnedDirButton = new Button();
            _openPinnedDirButton.Content = "固定图标目录";
            _openPinnedDirButton.ToolTip = "打开已生成的可固定任务栏快捷方式目录";
            _openPinnedDirButton.Width = 96;
            _openPinnedDirButton.Height = 28;
            _openPinnedDirButton.Margin = new Thickness(8, 0, 0, 0);
            _openPinnedDirButton.Click += OnOpenPinnedShortcutsClicked;
            Grid.SetColumn(_openPinnedDirButton, 1);

            _openRootButton = new Button();
            _openRootButton.Content = "打开根目录";
            _openRootButton.Width = 86;
            _openRootButton.Height = 28;
            _openRootButton.Margin = new Thickness(8, 0, 8, 0);
            _openRootButton.Click += OnOpenCurrentRootClicked;
            Grid.SetColumn(_openRootButton, 2);

            _closeButton = new Button();
            _closeButton.Content = "关闭";
            _closeButton.Width = 72;
            _closeButton.Height = 28;
            _closeButton.IsCancel = true;
            _closeButton.Click += delegate { Close(); };
            Grid.SetColumn(_closeButton, 3);

            footer.Children.Add(_statusText);
            footer.Children.Add(_openPinnedDirButton);
            footer.Children.Add(_openRootButton);
            footer.Children.Add(_closeButton);
            mainStack.Children.Add(footer);

            Content = mainStack;

            PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape && !_hotkeyBox.IsKeyboardFocusWithin)
                {
                    Close();
                    e.Handled = true;
                }
            };

            LoadFromState();
            ApplyTheme(initialPalette);
        }

        public string RootChangeNoticeTextForTest
        {
            get { return _rootNoticeText.Text; }
        }

        public string CurrentRootPathTextForTest
        {
            get { return _rootPathBox.Text; }
        }

        public ThemeMode SelectedThemeModeForTest
        {
            get
            {
                ComboBoxItem item = _themeCombo.SelectedItem as ComboBoxItem;
                if (item != null && item.Tag is ThemeMode)
                {
                    return (ThemeMode)item.Tag;
                }
                return ThemeMode.Auto;
            }
        }

        public ButtonBarMode SelectedBarModeForTest
        {
            get
            {
                ComboBoxItem item = _barModeCombo.SelectedItem as ComboBoxItem;
                if (item != null && item.Tag is ButtonBarMode)
                {
                    return (ButtonBarMode)item.Tag;
                }
                return ButtonBarMode.Hidden;
            }
        }

        public bool IsHotkeyEnabledForTest
        {
            get { return _hotkeyEnabledCheck.IsChecked == true; }
        }

        public string HotkeyDisplayTextForTest
        {
            get { return _hotkeyBox.Text; }
        }

        public void SetHotkeyForTest(bool enabled, uint modifiers, uint virtualKey)
        {
            _hotkeyEnabledCheck.IsChecked = enabled;
            _capturedHotkeyMods = modifiers & 0x000Fu;
            _capturedHotkeyVk = virtualKey;
            _hotkeyBox.Text = HotkeyDisplayFormatter.Format(_capturedHotkeyMods, _capturedHotkeyVk);
            PersistAppearanceSettings();
        }

        public void SelectBarModeForTest(ButtonBarMode mode)
        {
            SelectBarModeComboItem(mode);
        }

        public bool IsAutoStartCheckedForTest
        {
            get { return _autoStartCheck.IsChecked == true; }
        }

        public double PanelMaxHeightValueForTest
        {
            get { return _maxHeightSlider.Value; }
        }

        public bool IsAnimationCheckedForTest
        {
            get { return _animationCheck.IsChecked == true; }
        }

        public bool IsAcrylicCheckedForTest
        {
            get { return _acrylicCheck.IsChecked == true; }
        }

        public void SelectThemeModeForTest(ThemeMode mode)
        {
            SelectThemeComboItem(mode);
        }

        public void SetAutoStartForTest(bool enabled)
        {
            _autoStartCheck.IsChecked = enabled;
        }

        public void SetPanelMaxHeightForTest(double height)
        {
            _maxHeightSlider.Value = height;
        }

        public void SetAnimationEnabledForTest(bool enabled)
        {
            _animationCheck.IsChecked = enabled;
        }

        public void SetAcrylicEnabledForTest(bool enabled)
        {
            _acrylicCheck.IsChecked = enabled;
        }

        public bool ApplyRootFolderChangeForTest(string newRootPath)
        {
            _rootPathBox.Text = newRootPath ?? string.Empty;
            return ApplyRootFolderChange(newRootPath);
        }

        public void ApplyTheme(ThemePalette palette)
        {
            bool isDark = palette != null && !palette.IsLight;

            Background = FreezeBrush(isDark ? Color.FromRgb(32, 34, 40) : Color.FromRgb(245, 247, 250));
            Brush cardBg = FreezeBrush(isDark ? Color.FromRgb(42, 45, 52) : Color.FromRgb(255, 255, 255));
            Brush cardBorder = FreezeBrush(isDark ? Color.FromRgb(72, 76, 88) : Color.FromRgb(214, 220, 230));
            Brush textPrimary = FreezeBrush(isDark ? Color.FromRgb(236, 240, 246) : Color.FromRgb(26, 30, 36));
            Brush textSecondary = FreezeBrush(isDark ? Color.FromRgb(176, 184, 198) : Color.FromRgb(92, 100, 114));

            for (int i = 0; i < _sectionCards.Count; i++)
            {
                _sectionCards[i].Background = cardBg;
                _sectionCards[i].BorderBrush = cardBorder;
            }
            for (int i = 0; i < _primaryLabels.Count; i++)
            {
                _primaryLabels[i].Foreground = textPrimary;
            }
            for (int i = 0; i < _secondaryLabels.Count; i++)
            {
                _secondaryLabels[i].Foreground = textSecondary;
            }

            _animationCheck.Foreground = textPrimary;
            _acrylicCheck.Foreground = textPrimary;
            _autoStartCheck.Foreground = textPrimary;
            _hotkeyEnabledCheck.Foreground = textPrimary;

            _rootPathBox.Background = FreezeBrush(isDark ? Color.FromRgb(28, 30, 36) : Colors.White);
            _rootPathBox.Foreground = textPrimary;
            _rootPathBox.BorderBrush = cardBorder;

            _hotkeyBox.Background = FreezeBrush(isDark ? Color.FromRgb(28, 30, 36) : Colors.White);
            _hotkeyBox.Foreground = textPrimary;
            _hotkeyBox.BorderBrush = cardBorder;
        }

        public void ReloadFromServices()
        {
            LoadFromState();
        }

        private void LoadFromState()
        {
            _isLoading = true;
            try
            {
                _rootPathBox.Text = _catalogService.RootFolder ?? string.Empty;

                AppSettings settings = _catalogService.GetSettings();
                SelectThemeComboItem(settings.ThemeMode);
                SelectBarModeComboItem(settings.ButtonBarMode);
                _maxHeightSlider.Value = settings.PanelMaxHeight;
                _maxHeightValueText.Text = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0:0} DIP",
                    settings.PanelMaxHeight);
                _animationCheck.IsChecked = settings.EnableAnimation;
                _acrylicCheck.IsChecked = settings.EnableAcrylic;
                _hotkeyEnabledCheck.IsChecked = settings.EnableGlobalHotkey;
                _capturedHotkeyMods = settings.HotkeyModifiers;
                _capturedHotkeyVk = settings.HotkeyVirtualKey;
                _hotkeyBox.Text = HotkeyDisplayFormatter.Format(_capturedHotkeyMods, _capturedHotkeyVk);
                _hotkeyBox.IsEnabled = settings.EnableGlobalHotkey;
                _autoStartCheck.IsChecked = _startupService.IsEnabled();
            }
            finally
            {
                _isLoading = false;
            }
        }

        private void SelectThemeComboItem(ThemeMode mode)
        {
            for (int i = 0; i < _themeCombo.Items.Count; i++)
            {
                ComboBoxItem item = _themeCombo.Items[i] as ComboBoxItem;
                if (item != null && item.Tag is ThemeMode && (ThemeMode)item.Tag == mode)
                {
                    _themeCombo.SelectedIndex = i;
                    return;
                }
            }
            _themeCombo.SelectedIndex = 0;
        }

        private void SelectBarModeComboItem(ButtonBarMode mode)
        {
            for (int i = 0; i < _barModeCombo.Items.Count; i++)
            {
                ComboBoxItem item = _barModeCombo.Items[i] as ComboBoxItem;
                if (item != null && item.Tag is ButtonBarMode && (ButtonBarMode)item.Tag == mode)
                {
                    _barModeCombo.SelectedIndex = i;
                    return;
                }
            }
            _barModeCombo.SelectedIndex = 0;
        }

        private void OnBrowseRootClicked(object sender, RoutedEventArgs e)
        {
            using (System.Windows.Forms.FolderBrowserDialog dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = "选择任务栏文件夹根目录（仅切换扫描路径，不自动搬迁旧文件夹）";
                dlg.ShowNewFolderButton = true;
                if (!string.IsNullOrEmpty(_rootPathBox.Text) && Directory.Exists(_rootPathBox.Text))
                {
                    dlg.SelectedPath = _rootPathBox.Text;
                }

                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrEmpty(dlg.SelectedPath))
                {
                    _rootPathBox.Text = dlg.SelectedPath;
                }
            }
        }

        private void OnApplyRootClicked(object sender, RoutedEventArgs e)
        {
            ApplyRootFolderChange(_rootPathBox.Text);
        }

        private bool ApplyRootFolderChange(string candidatePath)
        {
            if (string.IsNullOrEmpty(candidatePath) || candidatePath.Trim().Length == 0)
            {
                MessageBox.Show(this, "根目录路径不能为空。", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                _rootPathBox.Text = _catalogService.RootFolder ?? string.Empty;
                return false;
            }

            string normalized;
            try
            {
                normalized = Path.GetFullPath(candidatePath.Trim());
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无效的目录路径：\n" + ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            if (File.Exists(normalized))
            {
                MessageBox.Show(this, "所选路径是一个文件而非文件夹：\n" + normalized, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            string currentRoot = _catalogService.RootFolder ?? string.Empty;
            if (string.Equals(normalized, currentRoot, StringComparison.OrdinalIgnoreCase))
            {
                _catalogService.RefreshNow("SettingsManualRescan");
                _rootPathBox.Text = normalized;
                _statusText.Text = "已重新扫描当前根目录。";
                return true;
            }

            string confirmText = string.Format(
                "确定将文件夹根目录切换为：\n{0}\n\n注意：原目录中的旧文件夹不会自动搬迁，系统仅切换扫描路径并立即重新扫描新目录。",
                normalized);

            bool confirmed = ConfirmRootFolderChangeForTest != null
                ? ConfirmRootFolderChangeForTest(currentRoot, normalized)
                : MessageBox.Show(
                    this,
                    confirmText,
                    "确认切换根目录",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information,
                    MessageBoxResult.No) == MessageBoxResult.Yes;

            if (!confirmed)
            {
                _rootPathBox.Text = currentRoot;
                _statusText.Text = "已取消切换根目录。";
                return false;
            }

            try
            {
                _catalogService.SetRootFolder(normalized);
                _rootPathBox.Text = _catalogService.RootFolder;
                _statusText.Text = "已切换根目录并完成重新扫描（旧目录未搬迁）。";
                return true;
            }
            catch (Exception ex)
            {
                AppLogger.Error("Failed to switch root folder from settings window.", ex);
                MessageBox.Show(this, "切换根目录失败：\n" + ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Error);
                _rootPathBox.Text = currentRoot;
                return false;
            }
        }

        private void OnThemeComboChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading)
            {
                return;
            }
            PersistAppearanceSettings();
            _statusText.Text = "主题设置已保存并生效。";
        }

        private void OnBarModeComboChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading)
            {
                return;
            }
            PersistAppearanceSettings();
            _statusText.Text = "任务栏按钮栏模式已保存并生效。";
        }

        private void OnMaxHeightSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            _maxHeightValueText.Text = string.Format(
                CultureInfo.InvariantCulture,
                "{0:0} DIP",
                _maxHeightSlider.Value);

            if (_isLoading)
            {
                return;
            }
            PersistAppearanceSettings();
            _statusText.Text = "面板高度设置已保存并生效。";
        }

        private void OnBehaviorToggleChanged(object sender, RoutedEventArgs e)
        {
            if (_isLoading)
            {
                return;
            }
            PersistAppearanceSettings();
            _statusText.Text = "外观与动画设置已保存并生效。";
        }

        private void OnHotkeyToggleChanged(object sender, RoutedEventArgs e)
        {
            bool enabled = _hotkeyEnabledCheck.IsChecked == true;
            _hotkeyBox.IsEnabled = enabled;
            if (_isLoading)
            {
                return;
            }
            PersistAppearanceSettings();
            _statusText.Text = enabled ? "已启用全局呼出快捷键。" : "已禁用全局呼出快捷键。";
        }

        private void OnHotkeyBoxPreviewKeyDown(object sender, KeyEventArgs e)
        {
            Key actualKey = (e.Key == Key.System) ? e.SystemKey : e.Key;
            e.Handled = true;

            if (actualKey == Key.Escape)
            {
                _closeButton.Focus();
                return;
            }

            if (IsModifierOnlyKey(actualKey))
            {
                return;
            }

            uint vk = (uint)KeyInterop.VirtualKeyFromKey(actualKey);
            if (vk == 0 || vk > 0xFFu)
            {
                return;
            }

            uint mods = 0;
            ModifierKeys kbMods = Keyboard.Modifiers;
            if ((kbMods & ModifierKeys.Control) != 0)
            {
                mods |= NativeMethods.MOD_CONTROL;
            }
            if ((kbMods & ModifierKeys.Alt) != 0)
            {
                mods |= NativeMethods.MOD_ALT;
            }
            if ((kbMods & ModifierKeys.Shift) != 0)
            {
                mods |= NativeMethods.MOD_SHIFT;
            }
            if ((kbMods & ModifierKeys.Windows) != 0)
            {
                mods |= NativeMethods.MOD_WIN;
            }

            _capturedHotkeyMods = mods;
            _capturedHotkeyVk = vk;
            _hotkeyBox.Text = HotkeyDisplayFormatter.Format(mods, vk);
            PersistAppearanceSettings();
            _statusText.Text = "全局快捷键已更新为 " + _hotkeyBox.Text + "。";
        }

        private void OnResetHotkeyClicked(object sender, RoutedEventArgs e)
        {
            _capturedHotkeyMods = AppSettings.DefaultHotkeyModifiers;
            _capturedHotkeyVk = AppSettings.DefaultHotkeyVirtualKey;
            _hotkeyEnabledCheck.IsChecked = true;
            _hotkeyBox.IsEnabled = true;
            _hotkeyBox.Text = HotkeyDisplayFormatter.Format(_capturedHotkeyMods, _capturedHotkeyVk);
            PersistAppearanceSettings();
            _statusText.Text = "已恢复默认快捷键 Alt + Q。";
        }

        private static bool IsModifierOnlyKey(Key key)
        {
            return key == Key.LeftCtrl || key == Key.RightCtrl ||
                key == Key.LeftAlt || key == Key.RightAlt ||
                key == Key.LeftShift || key == Key.RightShift ||
                key == Key.LWin || key == Key.RWin ||
                key == Key.DeadCharProcessed || key == Key.None;
        }

        private void OnAutoStartCheckChanged(object sender, RoutedEventArgs e)
        {
            if (_isLoading)
            {
                return;
            }

            bool wantEnabled = _autoStartCheck.IsChecked == true;
            try
            {
                _startupService.SetEnabled(wantEnabled);
                _statusText.Text = wantEnabled
                    ? "已开启开机自启（当前用户启动项）。"
                    : "已关闭开机自启并移除启动项。";
            }
            catch (Exception ex)
            {
                AppLogger.Error("Failed to toggle current-user autostart.", ex);
                _isLoading = true;
                try
                {
                    _autoStartCheck.IsChecked = !wantEnabled;
                }
                finally
                {
                    _isLoading = false;
                }
                MessageBox.Show(this, "修改开机自启失败：\n" + ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OnOpenPinnedShortcutsClicked(object sender, RoutedEventArgs e)
        {
            try
            {
                string dir = AppPaths.PinnedShortcutsDirectory;
                if (!Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                ProcessStartInfo psi = new ProcessStartInfo("explorer.exe", "\"" + dir + "\"");
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法打开固定图标目录：\n" + ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OnOpenCurrentRootClicked(object sender, RoutedEventArgs e)
        {
            try
            {
                string root = _catalogService.RootFolder;
                if (!Directory.Exists(root))
                {
                    Directory.CreateDirectory(root);
                }
                ProcessStartInfo psi = new ProcessStartInfo("explorer.exe", "\"" + root + "\"");
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法打开根目录：\n" + ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void PersistAppearanceSettings()
        {
            AppSettings next = _catalogService.GetSettings();
            next.ThemeMode = SelectedThemeModeForTest;
            next.ButtonBarMode = SelectedBarModeForTest;
            next.PanelMaxHeight = Math.Round(_maxHeightSlider.Value);
            next.EnableAnimation = _animationCheck.IsChecked == true;
            next.EnableAcrylic = _acrylicCheck.IsChecked == true;
            next.EnableGlobalHotkey = _hotkeyEnabledCheck.IsChecked == true;
            next.HotkeyModifiers = _capturedHotkeyMods;
            next.HotkeyVirtualKey = _capturedHotkeyVk;
            _catalogService.UpdateSettings(next);
        }

        private Border CreateSectionCard()
        {
            Border card = new Border();
            card.CornerRadius = new CornerRadius(8);
            card.BorderThickness = new Thickness(1);
            card.Padding = new Thickness(14, 12, 14, 12);
            card.Margin = new Thickness(0, 0, 0, 12);
            _sectionCards.Add(card);
            return card;
        }

        private TextBlock CreateSectionHeader(string text)
        {
            TextBlock tb = new TextBlock();
            tb.Text = text;
            tb.FontSize = 14;
            tb.FontWeight = FontWeights.SemiBold;
            _primaryLabels.Add(tb);
            return tb;
        }

        private TextBlock CreatePrimaryText(string text)
        {
            TextBlock tb = new TextBlock();
            tb.Text = text;
            tb.FontSize = 12.5;
            _primaryLabels.Add(tb);
            return tb;
        }

        private TextBlock CreateSecondaryText(string text)
        {
            TextBlock tb = new TextBlock();
            tb.Text = text;
            tb.FontSize = 11.5;
            tb.TextWrapping = TextWrapping.Wrap;
            _secondaryLabels.Add(tb);
            return tb;
        }

        private static SolidColorBrush FreezeBrush(Color color)
        {
            SolidColorBrush brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
    }
}
