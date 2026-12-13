using System.Windows;
using System.Windows.Controls;

namespace FileManagerTool.Views
{
    public enum CloseWindowChoice { Cancel, Background, Exit }

    public sealed class CloseWindowDialog : Window
    {
        public CloseWindowChoice Choice { get; private set; }

        public CloseWindowDialog(Window owner)
        {
            Owner = owner; Title = "关闭文件管理器"; Width = 510; SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            var panel = new StackPanel { Margin = new Thickness(22) };
            panel.Children.Add(new TextBlock { Text = "退出程序，还是在后台继续运行？", FontSize = 18, Margin = new Thickness(0, 0, 0, 12) });
            panel.Children.Add(new TextBlock
            {
                Text = "选择“后台运行”后，窗口会隐藏，仍可使用截图快捷键。点击屏幕右下角的向上箭头，可找到程序图标；双击图标打开窗口，右键可退出程序。\n\n无论选择哪一种，未保存的内容都会保留为草稿，下次打开程序时可恢复。",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 20)
            });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var background = new Button { Content = "后台运行", IsDefault = true };
            background.Click += (sender, args) => { Choice = CloseWindowChoice.Background; DialogResult = true; };
            var exit = new Button { Content = "退出程序" };
            exit.Click += (sender, args) => { Choice = CloseWindowChoice.Exit; DialogResult = true; };
            buttons.Children.Add(background); buttons.Children.Add(exit);
            buttons.Children.Add(new Button { Content = "取消", IsCancel = true });
            panel.Children.Add(buttons); Content = panel;
        }
    }
}
