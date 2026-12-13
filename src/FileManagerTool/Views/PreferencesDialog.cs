using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using FileManagerTool.Services;
using Forms = System.Windows.Forms;

namespace FileManagerTool.Views
{
    public sealed class PreferencesDialog : Window
    {
        private readonly TextBox _background;
        private readonly Dictionary<string, ShortcutCaptureBox> _shortcuts = new Dictionary<string, ShortcutCaptureBox>();
        private readonly RadioButton _fixedDirectory;
        private readonly TextBox _screenshotDirectory;
        private readonly TextBlock _hint;
        public AppPreferences Preferences { get; private set; }

        public PreferencesDialog(Window owner, AppPreferences current, Func<AppPreferences, bool> apply, bool showScreenshots = false)
        {
            Owner = owner; Title = "设置"; Width = 590; Height = 520;
            MinWidth = 550; MinHeight = 480; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            FontFamily = new FontFamily("Microsoft YaHei UI"); FontSize = 13;
            Background = new SolidColorBrush(Color.FromRgb(244, 246, 250));
            Foreground = new SolidColorBrush(Color.FromRgb(32, 36, 43));
            var layout = new DockPanel { Margin = new Thickness(20) }; Content = layout;
            var footer = new StackPanel(); DockPanel.SetDock(footer, Dock.Bottom); layout.Children.Add(footer);
            _hint = new TextBlock { Text = "修改后点击“应用”保存；取消则保持原设置。", TextWrapping = TextWrapping.Wrap, MinHeight = 40, Margin = new Thickness(0, 12, 0, 8) };
            footer.Children.Add(_hint);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var save = new Button { Content = "应用", IsDefault = true };
            var cancel = new Button { Content = "取消", IsCancel = true };
            buttons.Children.Add(save); buttons.Children.Add(cancel); footer.Children.Add(buttons);
            var tabs = new TabControl(); layout.Children.Add(tabs);

            var appearance = CreatePage(tabs, "外观");
            appearance.Children.Add(new TextBlock { Text = "背景颜色" });
            var colorRow = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            var chooseColor = new Button { Content = "选择颜色…", Margin = new Thickness(8, 0, 0, 0) };
            DockPanel.SetDock(chooseColor, Dock.Right); colorRow.Children.Add(chooseColor);
            _background = new TextBox { Text = current.Background, ToolTip = "颜色代码，例如 #F4F6FA；也可点击“选择颜色”。" }; colorRow.Children.Add(_background); appearance.Children.Add(colorRow);
            chooseColor.Click += (sender, args) =>
            {
                using (var dialog = new Forms.ColorDialog { FullOpen = true })
                    if (dialog.ShowDialog(new DialogOwner(this)) == Forms.DialogResult.OK) _background.Text = "#" + dialog.Color.R.ToString("X2") + dialog.Color.G.ToString("X2") + dialog.Color.B.ToString("X2");
            };

            var shortcuts = CreatePage(tabs, "快捷键");
            shortcuts.Children.Add(new TextBlock { Text = "点击快捷键框后直接按键，支持单独使用 F1、F2 等功能键。", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
            for (int i = 0; i < AppPreferences.Actions.Length; i++)
            {
                var row = new DockPanel { Margin = new Thickness(0, 5, 0, 0) };
                row.Children.Add(new TextBlock { Text = AppPreferences.Labels[i], Width = 105, VerticalAlignment = VerticalAlignment.Center });
                var input = new ShortcutCaptureBox { Text = current.Shortcuts[AppPreferences.Actions[i]], Padding = new Thickness(9, 5, 9, 5) };
                System.Windows.Automation.AutomationProperties.SetName(input, AppPreferences.Labels[i] + "快捷键，按键录入");
                input.CaptureHint += hint => _hint.Text = hint;
                _shortcuts.Add(AppPreferences.Actions[i], input); row.Children.Add(input); shortcuts.Children.Add(row);
            }
            shortcuts.Children.Add(new TextBlock { Text = "查找 Ctrl+F、替换 Ctrl+H 等编辑快捷键保留。全局截图快捷键会在应用后台继续生效。", Foreground = Brushes.SlateGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) });

            var screenshots = CreatePage(tabs, "截图");
            screenshots.Children.Add(new TextBlock { Text = "截图保存位置", FontWeight = FontWeights.SemiBold });
            screenshots.Children.Add(new TextBlock { Text = "复制的截图可直接粘贴到笔记；粘贴时会将 PNG 保存到笔记旁的“截图”文件夹。", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 16) });
            var besideNote = new RadioButton { Content = "笔记所在文件夹中的“截图”文件夹", GroupName = "ScreenshotLocation", Margin = new Thickness(0, 0, 0, 14), IsChecked = string.IsNullOrWhiteSpace(current.ScreenshotDirectory) };
            _fixedDirectory = new RadioButton { Content = "指定文件夹", GroupName = "ScreenshotLocation", IsChecked = !string.IsNullOrWhiteSpace(current.ScreenshotDirectory) };
            screenshots.Children.Add(besideNote); screenshots.Children.Add(_fixedDirectory);
            var directoryRow = new DockPanel { Margin = new Thickness(20, 10, 0, 0), IsEnabled = _fixedDirectory.IsChecked == true };
            var browse = new Button { Content = "选择文件夹…", Margin = new Thickness(8, 0, 0, 0) };
            DockPanel.SetDock(browse, Dock.Right); directoryRow.Children.Add(browse);
            _screenshotDirectory = new TextBox { Text = current.ScreenshotDirectory ?? "", IsReadOnly = true, ToolTip = current.ScreenshotDirectory };
            System.Windows.Automation.AutomationProperties.SetName(_screenshotDirectory, "截图保存文件夹");
            directoryRow.Children.Add(_screenshotDirectory); screenshots.Children.Add(directoryRow);
            _fixedDirectory.Checked += (sender, args) => directoryRow.IsEnabled = true;
            _fixedDirectory.Unchecked += (sender, args) => directoryRow.IsEnabled = false;
            browse.Click += (sender, args) =>
            {
                using (var dialog = new Forms.FolderBrowserDialog { Description = "选择截图保存文件夹", SelectedPath = _screenshotDirectory.Text, ShowNewFolderButton = true })
                    if (dialog.ShowDialog(new DialogOwner(this)) == Forms.DialogResult.OK)
                    {
                        _screenshotDirectory.Text = dialog.SelectedPath;
                        _screenshotDirectory.ToolTip = dialog.SelectedPath;
                    }
            };
            tabs.SelectedIndex = showScreenshots ? 2 : 0;
            save.Click += (sender, args) =>
            {
                try
                {
                    if (_fixedDirectory.IsChecked == true && string.IsNullOrWhiteSpace(_screenshotDirectory.Text)) throw new ArgumentException("请先选择截图保存文件夹。");
                    var value = new AppPreferences { Background = _background.Text.Trim(), ScreenshotDirectory = _fixedDirectory.IsChecked == true ? _screenshotDirectory.Text : null };
                    foreach (var entry in _shortcuts) value.Shortcuts[entry.Key] = entry.Value.Text;
                    value.Validate();
                    if (!apply(value)) return;
                    Preferences = value; DialogResult = true;
                }
                catch (Exception exception) { _hint.Text = "设置未保存：" + exception.Message; }
            };
        }

        private static StackPanel CreatePage(TabControl tabs, string title)
        {
            var panel = new StackPanel { Margin = new Thickness(16) };
            tabs.Items.Add(new TabItem { Header = title, Padding = new Thickness(15, 6, 15, 6), Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } });
            return panel;
        }

        private sealed class DialogOwner : Forms.IWin32Window
        {
            public IntPtr Handle { get; }
            public DialogOwner(Window window) { Handle = new WindowInteropHelper(window).Handle; }
        }
    }
}
