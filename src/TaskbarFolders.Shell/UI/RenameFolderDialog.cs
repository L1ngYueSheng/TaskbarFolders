using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TaskbarFolders.Data.Services;

namespace TaskbarFolders.Shell.UI
{
    /// <summary>
    /// Simple Simplified Chinese modal dialog for renaming a taskbar folder.
    /// </summary>
    public sealed class RenameFolderDialog : Window
    {
        private readonly TextBox _nameBox;

        public string NewFolderName { get; private set; }

        public RenameFolderDialog(string currentName)
        {
            Title = "重命名文件夹";
            Width = 340;
            Height = 165;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Background = new SolidColorBrush(Color.FromRgb(248, 249, 251));

            Grid root = new Grid();
            root.Margin = new Thickness(16);
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            TextBlock prompt = new TextBlock();
            prompt.Text = "请输入新的文件夹名称：";
            prompt.FontSize = 13;
            prompt.Margin = new Thickness(0, 0, 0, 8);
            Grid.SetRow(prompt, 0);
            root.Children.Add(prompt);

            _nameBox = new TextBox();
            _nameBox.Text = currentName ?? string.Empty;
            _nameBox.FontSize = 13;
            _nameBox.Padding = new Thickness(6, 4, 6, 4);
            Grid.SetRow(_nameBox, 1);
            root.Children.Add(_nameBox);

            StackPanel buttons = new StackPanel();
            buttons.Orientation = Orientation.Horizontal;
            buttons.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetRow(buttons, 3);

            Button okBtn = new Button();
            okBtn.Content = "确定";
            okBtn.Width = 76;
            okBtn.Height = 28;
            okBtn.IsDefault = true;
            okBtn.Margin = new Thickness(0, 0, 8, 0);
            okBtn.Click += OnOkClicked;

            Button cancelBtn = new Button();
            cancelBtn.Content = "取消";
            cancelBtn.Width = 76;
            cancelBtn.Height = 28;
            cancelBtn.IsCancel = true;

            buttons.Children.Add(okBtn);
            buttons.Children.Add(cancelBtn);
            root.Children.Add(buttons);

            Content = root;

            Loaded += delegate
            {
                _nameBox.Focus();
                _nameBox.SelectAll();
            };
        }

        private void OnOkClicked(object sender, RoutedEventArgs e)
        {
            string normalized;
            string error;
            if (!FolderManagementService.ValidateFolderName(_nameBox.Text, out normalized, out error))
            {
                MessageBox.Show(this, error, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                _nameBox.Focus();
                return;
            }

            NewFolderName = normalized;
            DialogResult = true;
        }
    }
}
