using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace FileManagerTool.Views
{
    public sealed class TagSelectionDialog : Window
    {
        private readonly ListBox _tags;
        public List<string> SelectedTags => _tags.SelectedItems.Cast<string>().ToList();

        public TagSelectionDialog(Window owner, string name, IList<string> tags)
        {
            Owner = owner; Title = "删除标签"; Width = 430; Height = 340;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            var panel = new DockPanel { Margin = new Thickness(20) };
            var caption = new TextBlock { Text = "选择“" + name + "”要删除的标签，可按 Ctrl 多选。", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
            DockPanel.SetDock(caption, Dock.Top); panel.Children.Add(caption);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            var delete = new Button { Content = "删除所选", IsDefault = true };
            delete.Click += (sender, args) => { if (_tags.SelectedItems.Count > 0) DialogResult = true; };
            buttons.Children.Add(delete); buttons.Children.Add(new Button { Content = "取消", IsCancel = true });
            DockPanel.SetDock(buttons, Dock.Bottom); panel.Children.Add(buttons);
            _tags = new ListBox { ItemsSource = tags, SelectionMode = SelectionMode.Extended, Padding = new Thickness(8) };
            panel.Children.Add(_tags); Content = panel;
        }
    }
}
