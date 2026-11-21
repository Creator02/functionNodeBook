using System.Windows;
using System.Windows.Controls;

namespace FileManagerTool.Views
{
    public sealed class InputDialog : Window
    {
        private readonly TextBox _input;
        public string Value => _input.Text;

        public InputDialog(Window owner, string title, string label, string initial = "", bool multiline = false)
        {
            Owner = owner; Title = title; Width = 440; Height = multiline ? 310 : 200;
            ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            var panel = new DockPanel { Margin = new Thickness(20) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            var save = new Button { Content = "确定", IsDefault = true };
            save.Click += (sender, args) => { DialogResult = true; };
            buttons.Children.Add(save); buttons.Children.Add(new Button { Content = "取消", IsCancel = true });
            DockPanel.SetDock(buttons, Dock.Bottom); panel.Children.Add(buttons);
            var caption = new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap };
            DockPanel.SetDock(caption, Dock.Top); panel.Children.Add(caption);
            _input = new TextBox { Text = initial, AcceptsReturn = multiline, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            panel.Children.Add(_input); Content = panel;
            Loaded += (sender, args) => { _input.Focus(); _input.SelectAll(); };
        }
    }
}
