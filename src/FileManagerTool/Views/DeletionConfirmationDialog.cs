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
            Owner = owner; Title = "确认永久删除"; Width = 740; Height = 470;
            MinWidth = 540; MinHeight = 350; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            var panel = new DockPanel { Margin = new Thickness(20) }; Content = panel;
            var warning = new TextBlock
            {
                Text = "永久删除以下 " + targets.Count + " 项？文件夹中的所有内容也会删除，且不会放入回收站。\n其他分组中的相同文件也会从列表移除，相关文件夹分组会一并移除。分组中位于删除范围之外的文件不受影响。\n未保存的修改会先保留为草稿。此操作无法撤销，请确认下方文件位置。",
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
