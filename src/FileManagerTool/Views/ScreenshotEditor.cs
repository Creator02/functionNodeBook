using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using FileManagerTool.Services;
using Microsoft.Win32;

namespace FileManagerTool.Views
{
    // Coordinates are always source pixels; zoom only transforms the preview.
    public sealed class ScreenshotEditor : Grid
    {
        private readonly BitmapSource _source;
        private readonly Canvas _drawing;
        private readonly ScrollViewer _viewport;
        private readonly ScaleTransform _scale = new ScaleTransform(1, 1);
        private readonly List<UIElement> _annotations = new List<UIElement>();
        private int _selectedTool;
        private TextBox _textInput;
        private Point _start;
        private Shape _pending;
        private bool _initialized;
        private readonly double _initialZoom;

        public ScreenshotEditor(BitmapSource source, double initialZoom = 1)
        {
            _source = source;
            _initialZoom = initialZoom;
            Background = Brushes.Transparent;
            RowDefinitions.Add(new RowDefinition());
            ContextMenu = BuildContextMenu();
            _drawing = new Canvas { Width = source.PixelWidth, Height = source.PixelHeight, ClipToBounds = true, Background = Brushes.Transparent };
            _drawing.ContextMenu = ContextMenu;
            _drawing.Children.Add(new Image { Source = source, Width = source.PixelWidth, Height = source.PixelHeight, Stretch = Stretch.Fill, IsHitTestVisible = false });
            var zoomSurface = new Border
            {
                Child = _drawing, LayoutTransform = _scale, Background = Brushes.Transparent,
                BorderBrush = new SolidColorBrush(Color.FromArgb(90, 24, 28, 34)), BorderThickness = new Thickness(1)
            };
            _viewport = new ScrollViewer { Content = zoomSurface, Background = Brushes.Transparent, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, ToolTip = "滚轮缩放图片；浏览模式拖动钉图" };
            SetRow(_viewport, 0);
            Children.Add(_viewport);
            Loaded += (sender, args) => { if (!_initialized) { _initialized = true; SetZoom(_initialZoom); } };
            _viewport.PreviewMouseWheel += (sender, args) => { Zoom(args.Delta > 0 ? 1.2 : 1 / 1.2); args.Handled = true; };
            _drawing.MouseLeftButtonDown += Begin;
            _drawing.MouseMove += (sender, args) => { if (_pending != null) UpdateShape(args.GetPosition(_drawing)); };
            _drawing.MouseLeftButtonUp += (sender, args) =>
            {
                if (_pending == null) return;
                UpdateShape(args.GetPosition(_drawing));
                if (_pending.Width < 2 || _pending.Height < 2) _drawing.Children.Remove(_pending);
                else _annotations.Add(_pending);
                _pending = null;
                _drawing.ReleaseMouseCapture();
                args.Handled = true;
            };
            _drawing.LostMouseCapture += (sender, args) =>
            {
                if (_pending == null) return;
                _drawing.Children.Remove(_pending);
                _pending = null;
            };
        }

        public bool IsBrowsing => _selectedTool == 0;
        public double ZoomFactor => _scale.ScaleX;
        public event Action<double, double> DisplaySizeChanged;

        private ContextMenu BuildContextMenu()
        {
            var menu = new ContextMenu();
            foreach (var item in new[] { Tuple.Create("浏览", 0), Tuple.Create("添加文字", 1), Tuple.Create("矩形", 2), Tuple.Create("圆形", 3) })
            {
                var entry = new MenuItem { Header = item.Item1 };
                entry.Click += (sender, args) => _selectedTool = item.Item2;
                menu.Items.Add(entry);
            }
            menu.Items.Add(new Separator());
            foreach (var entry in new[] { Tuple.Create("撤销", (Action)Undo), Tuple.Create("缩小", (Action)(() => Zoom(1 / 1.2))), Tuple.Create("放大", (Action)(() => Zoom(1.2))), Tuple.Create("适应窗口", (Action)Fit), Tuple.Create("识别文字", (Action)(() => new OcrResultWindow(Window.GetWindow(this), () => System.Threading.Tasks.Task.FromResult(_source)).ShowDialog())), Tuple.Create("保存 PNG…", (Action)(() => Save(Window.GetWindow(this)))) })
            {
                var menuItem = new MenuItem { Header = entry.Item1 };
                menuItem.Click += (sender, args) => entry.Item2();
                menu.Items.Add(menuItem);
            }
            return menu;
        }

        private void Fit()
        {
            SetZoom(Math.Min(8, Math.Min(_viewport.ActualWidth / (_source.PixelWidth + 2),
                _viewport.ActualHeight / (_source.PixelHeight + 2))));
        }

        private void Zoom(double factor) { SetZoom(_scale.ScaleX * factor); }

        private void SetZoom(double zoom)
        {
            zoom = Math.Max(0.05, Math.Min(8, zoom));
            _scale.ScaleX = _scale.ScaleY = zoom;
            Width = (_source.PixelWidth + 2) * zoom;
            Height = (_source.PixelHeight + 2) * zoom;
            DisplaySizeChanged?.Invoke(Width, Height);
        }

        private Point Clamp(Point point)
        {
            return new Point(Math.Max(0, Math.Min(_source.PixelWidth, point.X)), Math.Max(0, Math.Min(_source.PixelHeight, point.Y)));
        }

        private void Begin(object sender, MouseButtonEventArgs args)
        {
            if (IsBrowsing) return;
            args.Handled = true;
            _start = Clamp(args.GetPosition(_drawing));
            if (_selectedTool == 1)
            {
                StartTextInput(_start);
                return;
            }
            _pending = _selectedTool == 2 ? (Shape)new Rectangle() : new Ellipse();
            _pending.Stroke = Brushes.Red; _pending.StrokeThickness = 3; _pending.IsHitTestVisible = false;
            _drawing.Children.Add(_pending);
            UpdateShape(_start);
            _drawing.CaptureMouse();
        }

        private void StartTextInput(Point point)
        {
            if (_textInput != null) FinishTextInput(true);
            _textInput = new TextBox { MinWidth = 100, MinHeight = 30, FontSize = 24, FontFamily = new FontFamily("Microsoft YaHei"), Foreground = Brushes.Red, Background = new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)), BorderThickness = new Thickness(0), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
            Canvas.SetLeft(_textInput, point.X); Canvas.SetTop(_textInput, point.Y);
            _drawing.Children.Add(_textInput);
            _textInput.LostKeyboardFocus += (sender, args) => FinishTextInput(true);
            _textInput.PreviewKeyDown += (sender, args) =>
            {
                if (args.Key == Key.Escape) { FinishTextInput(false); args.Handled = true; }
                else if (args.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { FinishTextInput(true); args.Handled = true; }
            };
            _textInput.Focus();
        }

        private void FinishTextInput(bool commit)
        {
            if (_textInput == null) return;
            var input = _textInput;
            _textInput = null;
            input.LostKeyboardFocus -= (sender, args) => FinishTextInput(true);
            if (!commit || string.IsNullOrWhiteSpace(input.Text)) { _drawing.Children.Remove(input); return; }
            var text = new TextBlock { Text = input.Text, FontSize = input.FontSize, FontFamily = input.FontFamily, Foreground = input.Foreground, IsHitTestVisible = false };
            Canvas.SetLeft(text, Canvas.GetLeft(input)); Canvas.SetTop(text, Canvas.GetTop(input));
            _drawing.Children.Remove(input); _drawing.Children.Add(text); _annotations.Add(text);
        }

        private void UpdateShape(Point point)
        {
            point = Clamp(point);
            Canvas.SetLeft(_pending, Math.Min(_start.X, point.X));
            Canvas.SetTop(_pending, Math.Min(_start.Y, point.Y));
            _pending.Width = Math.Abs(point.X - _start.X);
            _pending.Height = Math.Abs(point.Y - _start.Y);
        }

        private void Undo()
        {
            if (_annotations.Count == 0) return;
            _drawing.Children.Remove(_annotations[_annotations.Count - 1]);
            _annotations.RemoveAt(_annotations.Count - 1);
        }

        public BitmapSource Export()
        {
            if (_annotations.Count == 0) return _source;
            // Render source coordinates directly; WPF visual snapshots can inherit zoom/DPI rasterization.
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                var bounds = new Rect(0, 0, _source.PixelWidth, _source.PixelHeight);
                context.PushClip(new RectangleGeometry(bounds));
                context.DrawImage(_source, bounds);
                foreach (var annotation in _annotations)
                {
                    double x = Canvas.GetLeft(annotation), y = Canvas.GetTop(annotation);
                    var shape = annotation as Shape;
                    if (shape != null)
                    {
                        double half = shape.StrokeThickness / 2;
                        var rect = new Rect(x + half, y + half, Math.Max(0, shape.Width - 2 * half), Math.Max(0, shape.Height - 2 * half));
                        var pen = new Pen(shape.Stroke, shape.StrokeThickness);
                        if (shape is Ellipse) context.DrawEllipse(null, pen, new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2), rect.Width / 2, rect.Height / 2);
                        else context.DrawRectangle(null, pen, rect);
                    }
                    var text = annotation as TextBlock;
                    if (text != null)
                    {
                        var formatted = new FormattedText(text.Text, System.Globalization.CultureInfo.CurrentUICulture,
                            FlowDirection.LeftToRight, new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch), text.FontSize, text.Foreground, 1.0);
                        context.DrawText(formatted, new Point(x, y));
                    }
                }
                context.Pop();
            }
            var bitmap = new RenderTargetBitmap(_source.PixelWidth, _source.PixelHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual); bitmap.Freeze();
            return bitmap;
        }

        public bool Copy(Window owner)
        {
            try
            {
                string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "FileManagerTool", "clipboard");
                System.IO.Directory.CreateDirectory(folder);
                string path = System.IO.Path.Combine(folder, SnowflakeFileName() + ".png");
                ScreenCaptureService.SaveImageToFile(Export(), path);
                var data = new DataObject();
                data.SetImage(Export());
                data.SetFileDropList(new System.Collections.Specialized.StringCollection { path });
                Clipboard.SetDataObject(data, true);
                return true;
            }
            catch (COMException) { MessageBox.Show(owner, "剪贴板正被其他程序占用，请重试。", "复制未完成"); return false; }
            catch (Exception exception) { MessageBox.Show(owner, exception.Message, "复制未完成", MessageBoxButton.OK, MessageBoxImage.Warning); return false; }
        }

        private static string SnowflakeFileName()
        {
            // 13 digit millisecond timestamp plus 19 random digits gives a sortable 32 digit identifier.
            return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString("D13") + Guid.NewGuid().ToString("N").Substring(0, 19);
        }

        public string Save(Window owner)
        {
            var dialog = new SaveFileDialog { Title = "保存截图", Filter = "PNG 图片 (*.png)|*.png", DefaultExt = ".png", AddExtension = true,
                FileName = "截图_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".png" };
            if (dialog.ShowDialog(owner) != true) return null;
            try { ScreenCaptureService.SaveImageToFile(Export(), dialog.FileName); return dialog.FileName; }
            catch (Exception exception) { MessageBox.Show(owner, exception.Message, "保存截图未完成", MessageBoxButton.OK, MessageBoxImage.Warning); return null; }
        }
    }
}
