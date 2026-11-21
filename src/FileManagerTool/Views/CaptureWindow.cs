using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using FileManagerTool.Services;
using Forms = System.Windows.Forms;

namespace FileManagerTool.Views
{
    public sealed class CaptureWindow : Window
    {
        private readonly Canvas _canvas;
        private readonly Rectangle _selection;
        private readonly Border _toolbar;
        private readonly TextBlock _hint;
        private readonly BitmapSource _screen;
        private readonly Path _shade;
        private readonly CheckBox _saveToNote;
        private Point _start;
        private bool _dragging;
        public BitmapSource Result { get; private set; }
        public bool PinRequested { get; private set; }
        public bool SaveToNote => _saveToNote.IsChecked == true;
        public Point SelectionOrigin { get; private set; }

        public CaptureWindow(bool allowSaveToNote = false)
        {
            Title = "截图选择";
            _screen = ScreenCaptureService.CapturePrimaryScreen();
            var bounds = Forms.Screen.PrimaryScreen.Bounds;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;
            Cursor = Cursors.Cross;
            Background = Brushes.Black;
            Foreground = Brushes.White;
            var grid = new Grid();
            grid.Children.Add(new Image { Source = _screen, Stretch = Stretch.Fill });
            _canvas = new Canvas { Background = Brushes.Transparent, ClipToBounds = true };
            grid.Children.Add(_canvas);
            _shade = new Path { Fill = new SolidColorBrush(Color.FromArgb(105, 0, 0, 0)), IsHitTestVisible = false };
            _canvas.Children.Add(_shade);
            _selection = new Rectangle { Stroke = Brushes.DeepSkyBlue, StrokeThickness = 1, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            _canvas.Children.Add(_selection);
            _hint = new TextBlock
            {
                Text = "拖动框选 · 松开后选择复制或钉图 · Esc / 右键取消",
                Foreground = Brushes.White, Background = Brushes.Black,
                Padding = new Thickness(10), IsHitTestVisible = false
            };
            Canvas.SetTop(_hint, 12);
            Canvas.SetLeft(_hint, 12);
            _canvas.Children.Add(_hint);
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            _saveToNote = new CheckBox
            {
                Content = "保存图片并插入笔记", Foreground = Brushes.Black,
                Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
                Visibility = allowSaveToNote ? Visibility.Visible : Visibility.Collapsed,
                ToolTip = "保存 PNG 并在原光标处插入引用；笔记内容仍需 Ctrl+S 保存"
            };
            actions.Children.Add(_saveToNote);
            AddButton(actions, "复制", () => Complete(false));
            AddButton(actions, "钉图", () => Complete(true));
            AddButton(actions, "取消", () => DialogResult = false);
            _toolbar = new Border
            {
                Background = Brushes.White, BorderBrush = Brushes.DeepSkyBlue,
                BorderThickness = new Thickness(1), Padding = new Thickness(4),
                Child = actions, Cursor = Cursors.Arrow, Visibility = Visibility.Collapsed
            };
            _canvas.Children.Add(_toolbar);
            Content = grid;
            SourceInitialized += (sender, args) =>
            {
                var transform = PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice;
                var origin = transform.Transform(new Point(bounds.Left, bounds.Top));
                var size = transform.Transform(new Point(bounds.Width, bounds.Height));
                Left = origin.X; Top = origin.Y; Width = size.X; Height = size.Y;
            };
            _canvas.SizeChanged += (sender, args) => UpdateShade();
            KeyDown += (sender, args) => { if (args.Key == Key.Escape) DialogResult = false; };
            MouseRightButtonUp += (sender, args) => DialogResult = false;
            _canvas.MouseLeftButtonDown += BeginSelection;
            _canvas.MouseMove += (sender, args) => { if (_dragging) UpdateRectangle(args.GetPosition(_canvas)); };
            _canvas.MouseLeftButtonUp += FinishSelection;
        }

        private static void AddButton(Panel panel, string label, Action action)
        {
            var button = new Button { Content = label, MinWidth = 60, Margin = new Thickness(3), Padding = new Thickness(10, 5, 10, 5), Foreground = Brushes.Black };
            button.Click += (sender, args) => { args.Handled = true; action(); };
            panel.Children.Add(button);
        }

        private void BeginSelection(object sender, MouseButtonEventArgs args)
        {
            if (_toolbar.IsMouseOver) return;
            Result = null;
            _toolbar.Visibility = Visibility.Collapsed;
            _hint.Visibility = Visibility.Collapsed;
            _start = args.GetPosition(_canvas);
            _dragging = true;
            _canvas.CaptureMouse();
            _selection.Visibility = Visibility.Visible;
            UpdateRectangle(_start);
            args.Handled = true;
        }

        private void UpdateRectangle(Point end)
        {
            end.X = Math.Max(0, Math.Min(_canvas.ActualWidth, end.X));
            end.Y = Math.Max(0, Math.Min(_canvas.ActualHeight, end.Y));
            Canvas.SetLeft(_selection, Math.Min(_start.X, end.X));
            Canvas.SetTop(_selection, Math.Min(_start.Y, end.Y));
            _selection.Width = Math.Abs(end.X - _start.X);
            _selection.Height = Math.Abs(end.Y - _start.Y);
            UpdateShade();
        }

        private Rect Selection => new Rect(Canvas.GetLeft(_selection), Canvas.GetTop(_selection), _selection.Width, _selection.Height);

        private void UpdateShade()
        {
            var geometry = new GeometryGroup { FillRule = FillRule.EvenOdd };
            geometry.Children.Add(new RectangleGeometry(new Rect(0, 0, _canvas.ActualWidth, _canvas.ActualHeight)));
            if (_selection.Visibility == Visibility.Visible) geometry.Children.Add(new RectangleGeometry(Selection));
            _shade.Data = geometry;
        }

        private void FinishSelection(object sender, MouseButtonEventArgs args)
        {
            if (!_dragging) return;
            UpdateRectangle(args.GetPosition(_canvas));
            _dragging = false;
            _canvas.ReleaseMouseCapture();
            var pixels = ScreenCaptureService.GetPixelBounds(Selection, _canvas.RenderSize, _screen.PixelWidth, _screen.PixelHeight);
            if (pixels.IsEmpty)
            {
                _selection.Visibility = Visibility.Collapsed;
                _hint.Visibility = Visibility.Visible;
                UpdateShade();
                return;
            }
            Result = new CroppedBitmap(_screen, pixels);
            Result.Freeze();
            SelectionOrigin = new Point(Left + Selection.Left, Top + Selection.Top);
            _toolbar.Visibility = Visibility.Visible;
            _toolbar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double width = _toolbar.DesiredSize.Width, height = _toolbar.DesiredSize.Height;
            Canvas.SetLeft(_toolbar, Math.Max(0, Math.Min(_canvas.ActualWidth - width, Selection.Right - width)));
            double top = Selection.Bottom + 8;
            if (top + height > _canvas.ActualHeight) top = Math.Max(0, Selection.Top - height - 8);
            Canvas.SetTop(_toolbar, top);
        }

        private void Complete(bool pin)
        {
            if (Result == null) return;
            if (!pin)
            {
                try { Clipboard.SetImage(Result); }
                catch (COMException)
                {
                    MessageBox.Show(this, "剪贴板正被其他程序占用，请重试复制，或选择钉图。", "复制未完成");
                    return;
                }
            }
            PinRequested = pin;
            DialogResult = true;
        }
    }
}
