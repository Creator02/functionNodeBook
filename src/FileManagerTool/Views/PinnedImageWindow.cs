using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FileManagerTool.Views
{
    public sealed class PinnedImageWindow : Window
    {
        public PinnedImageWindow(BitmapSource image, Point origin)
        {
            Title = "钉图";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;
            Foreground = Brushes.White;
            Background = Brushes.Black;
            var area = SystemParameters.WorkArea;
            var dpi = VisualTreeHelper.GetDpi(Application.Current.MainWindow);
            double scale = Math.Min(1, Math.Min((area.Width - 4) / (image.PixelWidth / dpi.DpiScaleX), (area.Height - 36) / (image.PixelHeight / dpi.DpiScaleY)));
            Width = Math.Max(160, image.PixelWidth / dpi.DpiScaleX * scale + 2);
            Height = image.PixelHeight / dpi.DpiScaleY * scale + 34;
            Left = Math.Max(area.Left, Math.Min(origin.X, area.Right - Width));
            Top = Math.Max(area.Top, Math.Min(origin.Y, area.Bottom - Height));
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });
            grid.RowDefinitions.Add(new RowDefinition());
            var header = new DockPanel { Background = new SolidColorBrush(Color.FromRgb(36, 42, 52)) };
            var close = new Button { Content = "×", Width = 32, Padding = new Thickness(0), Margin = new Thickness(0), ToolTip = "关闭钉图", Foreground = Brushes.Black };
            close.Click += (sender, args) => Close();
            DockPanel.SetDock(close, Dock.Right);
            header.Children.Add(close);
            header.Children.Add(new TextBlock { Text = "钉图 · 拖动移动", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) });
            grid.Children.Add(header);
            var preview = new Image { Source = image, Stretch = Stretch.Uniform };
            Grid.SetRow(preview, 1);
            grid.Children.Add(preview);
            Content = new Border { BorderBrush = Brushes.DeepSkyBlue, BorderThickness = new Thickness(1), Child = grid };
            header.MouseLeftButtonDown += (sender, args) => { if (!close.IsMouseOver) DragMove(); };
            preview.MouseLeftButtonDown += (sender, args) => DragMove();
            KeyDown += (sender, args) => { if (args.Key == Key.Escape) Close(); };
        }
    }
}
