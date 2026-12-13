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
        public PinnedImageWindow(BitmapSource image, Point origin, double initialScale)
        {
            Title = "固定到屏幕";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;
            Foreground = Brushes.White;
            Background = Brushes.Transparent;
            var area = SystemParameters.WorkArea;
            double scale = Math.Max(0.01, initialScale);
            Width = (image.PixelWidth + 2) * scale;
            Height = (image.PixelHeight + 2) * scale;
            Left = Math.Max(area.Left, Math.Min(origin.X, area.Right - Width));
            Top = Math.Max(area.Top, Math.Min(origin.Y, area.Bottom - Height));
            var preview = new ScreenshotEditor(image, scale);
            Content = preview;
            var copy = new MenuItem { Header = "复制" };
            copy.Click += (sender, args) => preview.Copy(this);
            preview.ContextMenu.Items.Add(new Separator());
            preview.ContextMenu.Items.Add(copy);
            var close = new MenuItem { Header = "销毁图片" };
            close.Click += (sender, args) => Close();
            preview.ContextMenu.Items.Add(close);
            preview.DisplaySizeChanged += (width, height) =>
            {
                Width = width;
                Height = height;
                Left = Math.Max(area.Left, Math.Min(Left, area.Right - Width));
                Top = Math.Max(area.Top, Math.Min(Top, area.Bottom - Height));
            };
            preview.PreviewMouseLeftButtonDown += (sender, args) =>
            {
                if (preview.IsBrowsing && !args.Handled)
                {
                    try { DragMove(); } catch (InvalidOperationException) { }
                    args.Handled = true;
                }
            };
            KeyDown += (sender, args) => { if (args.Key == Key.Escape) Close(); };
        }

        public PinnedImageWindow(BitmapSource image, Point origin)
            : this(image, origin, 1) { }
    }
}
