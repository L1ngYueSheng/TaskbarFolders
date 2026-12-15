using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TaskbarFolders.Data.Services;

namespace TaskbarFolders.Shell.UI
{
    /// <summary>
    /// Simplified Chinese modal dialog used for creating or renaming a taskbar folder.
    /// </summary>
    public sealed class FolderNameDialog : Window
    {
        private readonly TextBox _nameBox;

        public string EnteredName { get; private set; }

        public FolderNameDialog(string title, string promptText, string initialName)
        {
            Title = title ?? "文件夹名称";
            Width = 350;
            Height = 168;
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
            prompt.Text = promptText ?? "请输入文件夹名称：";
            prompt.FontSize = 13;
            prompt.Margin = new Thickness(0, 0, 0, 8);
            Grid.SetRow(prompt, 0);
            root.Children.Add(prompt);

            _nameBox = new TextBox();
            _nameBox.Text = initialName ?? string.Empty;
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

            EnteredName = normalized;
            DialogResult = true;
        }
    }
}
