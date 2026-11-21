using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FileManagerTool.Services;

namespace FileManagerTool.Views
{
    public sealed class DeletionConfirmationDialog : Window
    {
        public DeletionConfirmationDialog(Window owner, IReadOnlyList<DeletionTarget> targets)
        {
            Owner = owner; Title = "确认物理删除"; Width = 740; Height = 470;
            MinWidth = 540; MinHeight = 350; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            var panel = new DockPanel { Margin = new Thickness(20) }; Content = panel;
            var warning = new TextBlock
            {
                Text = "将永久删除以下 " + targets.Count + " 个磁盘项目，目录包含其全部内容。\n所有对应引用及关联目录分组会移除；分组内指向范围外的磁盘文件不会删除。\n未保存的编辑会先保留草稿。此操作不可撤销，请核对完整路径。",
                Foreground = Brushes.DarkRed, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14)
            };
            DockPanel.SetDock(warning, Dock.Top); panel.Children.Add(warning);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            var delete = new Button { Content = "永久删除", Foreground = Brushes.DarkRed, MinWidth = 100 };
            var cancel = new Button { Content = "取消", IsCancel = true, IsDefault = true, MinWidth = 90 };
            delete.Click += (sender, args) => DialogResult = true;
            buttons.Children.Add(delete); buttons.Children.Add(cancel);
            DockPanel.SetDock(buttons, Dock.Bottom); panel.Children.Add(buttons);
            panel.Children.Add(new ListBox { ItemsSource = targets, DisplayMemberPath = "Display", HorizontalContentAlignment = HorizontalAlignment.Stretch });
            Loaded += (sender, args) => cancel.Focus();
        }
    }
}
