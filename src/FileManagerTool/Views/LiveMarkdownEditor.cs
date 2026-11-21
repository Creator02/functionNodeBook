using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;
using System.Windows.Threading;
using FileManagerTool.Services;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace FileManagerTool.Views
{
    public sealed class LiveMarkdownEditor : TextEditor
    {
        private MarkdownLiveLayout _layout;
        private bool _markdownEnabled;
        private int _activeLine;
        private bool _mouseSelecting;
        private readonly MarkdownImageService _images = new MarkdownImageService();
        private string _documentPath;
        private bool _imageDisposed;
        public string DocumentPath
        {
            get => _documentPath;
            set { if (_documentPath == value) return; _documentPath = value; RefreshImages(); }
        }
        public void RefreshImages() { if (_imageDisposed) return; _images.Clear(); TextArea.TextView.Redraw(); }
        public void DisposeImages() { _imageDisposed = true; _images.Dispose(); }
        public bool MarkdownEnabled
        {
            get => _markdownEnabled;
            set { _markdownEnabled = value; _layout = null; TextArea.TextView.Redraw(); }
        }

        private int SourceLine => _activeLine;
        private MarkdownLiveLayout Layout => _layout ?? (_layout = MarkdownLiveLayout.Parse(Document.GetText(0, Math.Min(Document.TextLength, 200000))));

        public LiveMarkdownEditor()
        {
            WordWrap = true;
            ShowLineNumbers = false;
            Options.EnableHyperlinks = false;
            Options.EnableEmailHyperlinks = false;
            TextArea.TextView.ElementGenerators.Add(new ConcealmentGenerator(this));
            TextArea.TextView.LineTransformers.Add(new MarkdownTransformer(this));
            TextChanged += (sender, args) => { _layout = null; };
            _images.ImageLoaded += () =>
            {
                if (_imageDisposed || Dispatcher.HasShutdownStarted) return;
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => { if (!_imageDisposed && MarkdownEnabled) TextArea.TextView.Redraw(); }));
            };
            SizeChanged += (sender, args) => { if (MarkdownEnabled) TextArea.TextView.Redraw(); };
            TextArea.Caret.PositionChanged += (sender, args) => RefreshActiveLine();
            IsKeyboardFocusWithinChanged += (sender, args) => RefreshActiveLine();
            PreviewMouseLeftButtonDown += (sender, args) => { _mouseSelecting = true; };
            PreviewMouseLeftButtonUp += (sender, args) => CompleteMouseSelection();
            LostMouseCapture += (sender, args) => { if (Mouse.LeftButton != MouseButtonState.Pressed) CompleteMouseSelection(); };
        }

        private void CompleteMouseSelection()
        {
            // Changing heading height during mouse-down would turn a click into a drag selection.
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                _mouseSelecting = false;
                RefreshActiveLine();
            }));
        }

        private void RefreshActiveLine()
        {
            if (_mouseSelecting) return;
            int line = IsKeyboardFocusWithin ? TextArea.Caret.Line : 0;
            if (line == _activeLine) return;
            _activeLine = line;
            TextArea.TextView.Redraw();
        }

        private UIElement CreateImage(MarkdownConcealment token)
        {
            var loading = _images.LoadAsync(token.ImageUrl, DocumentPath);
            if (loading.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && loading.Result.Image != null)
            {
                var bitmap = loading.Result.Image;
                double available = TextArea.TextView.ActualWidth > 0 ? Math.Max(60, TextArea.TextView.ActualWidth - 32) : 640;
                double scale = Math.Min(1, Math.Min(Math.Min(720, available) / bitmap.PixelWidth, 480.0 / bitmap.PixelHeight));
                return new Border
                {
                    Child = new Image { Source = bitmap, Width = bitmap.PixelWidth * scale, Height = bitmap.PixelHeight * scale, Stretch = Stretch.Uniform },
                    Background = Brushes.White, BorderBrush = new SolidColorBrush(Color.FromRgb(220, 230, 242)), BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6), Padding = new Thickness(5), Margin = new Thickness(0, 6, 0, 8), IsHitTestVisible = false
                };
            }
            bool complete = loading.IsCompleted;
            string alt = string.IsNullOrWhiteSpace(token.ImageAlt) ? "图片" : token.ImageAlt;
            string error = loading.Status == System.Threading.Tasks.TaskStatus.RanToCompletion ? loading.Result.Error : "";
            return new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(237, 242, 249)), CornerRadius = new CornerRadius(5), Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 5, 0, 5),
                Child = new TextBlock { Text = complete ? "图片加载失败 · " + alt + "（" + error + "）" : "正在加载图片 · " + alt, MaxWidth = 520, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12, Foreground = Brushes.SlateGray },
                IsHitTestVisible = false
            };
        }

        private sealed class ConcealmentGenerator : VisualLineElementGenerator
        {
            private readonly LiveMarkdownEditor _editor;
            private bool _sourcePreviewAdded;
            public ConcealmentGenerator(LiveMarkdownEditor editor) { _editor = editor; }

            public override void StartGeneration(ITextRunConstructionContext context)
            {
                base.StartGeneration(context);
                _sourcePreviewAdded = false;
            }

            public override int GetFirstInterestedOffset(int startOffset)
            {
                if (!_editor.MarkdownEnabled) return -1;
                var line = CurrentContext.Document.GetLineByOffset(startOffset);
                if (line.LineNumber == _editor.SourceLine)
                    return !_sourcePreviewAdded && _editor.Layout.Concealments.Any(item => item.ImageUrl != null && item.Start >= line.Offset && item.Start < line.EndOffset) ? line.EndOffset : -1;
                var token = _editor.Layout.Concealments.FirstOrDefault(item => item.Start >= startOffset && item.Start < line.EndOffset);
                return token?.Start ?? -1;
            }

            public override VisualLineElement ConstructElement(int offset)
            {
                var line = CurrentContext.Document.GetLineByOffset(offset);
                if (line.LineNumber == _editor.SourceLine && offset == line.EndOffset)
                {
                    _sourcePreviewAdded = true;
                    var images = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false };
                    foreach (var image in _editor.Layout.Concealments.Where(item => item.ImageUrl != null && item.Start >= line.Offset && item.Start < line.EndOffset))
                        images.Children.Add(_editor.CreateImage(image));
                    // A presentation-only object after the editable source; no newline is inserted into the document.
                    return new SourceImageElement(images);
                }
                var token = _editor.Layout.Concealments.FirstOrDefault(item => item.Start == offset);
                if (token == null) return null;
                UIElement visual;
                if (token.ImageUrl != null) visual = _editor.CreateImage(token);
                else if (string.IsNullOrEmpty(token.Replacement)) visual = new Border { Width = 0, Height = 0, IsHitTestVisible = false };
                else visual = new TextBlock { Text = token.Replacement, FontFamily = _editor.FontFamily, FontSize = _editor.FontSize, Foreground = Brushes.SlateGray, IsHitTestVisible = false };
                return new InlineObjectElement(token.Length, visual);
            }
        }

        private sealed class SourceImageElement : VisualLineElement
        {
            private readonly UIElement _images;
            public SourceImageElement(UIElement images) : base(2, 0) { _images = images; }
            public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context)
            {
                if (startVisualColumn == VisualColumn) return new TextEndOfLine(1);
                return new InlineObjectRun(1, TextRunProperties, _images);
            }
            public override int GetVisualColumn(int relativeTextOffset) => VisualColumn;
            public override int GetRelativeOffset(int visualColumn) => RelativeTextOffset;
            public override int GetNextCaretPosition(int visualColumn, System.Windows.Documents.LogicalDirection direction, CaretPositioningMode mode) => -1;
        }

        private sealed class MarkdownTransformer : DocumentColorizingTransformer
        {
            private readonly LiveMarkdownEditor _editor;
            public MarkdownTransformer(LiveMarkdownEditor editor) { _editor = editor; }

            protected override void ColorizeLine(DocumentLine line)
            {
                if (!_editor.MarkdownEnabled || line.LineNumber == _editor.SourceLine || line.Length == 0) return;
                foreach (var style in _editor.Layout.Styles)
                {
                    int start = Math.Max(line.Offset, style.Start);
                    int end = Math.Min(line.EndOffset, style.Start + style.Length);
                    if (end <= start) continue;
                    ChangeLinePart(start, end, element =>
                    {
                        var properties = element.TextRunProperties;
                        var current = properties.Typeface;
                        switch (style.Kind)
                        {
                            case "heading":
                                double[] sizes = { 2.0, 1.65, 1.4, 1.2, 1.1, 1.0 };
                                properties.SetFontRenderingEmSize(_editor.FontSize * sizes[Math.Max(0, Math.Min(5, style.HeadingLevel - 1))]);
                                properties.SetTypeface(new Typeface(current.FontFamily, current.Style, FontWeights.SemiBold, current.Stretch));
                                break;
                            case "bold": properties.SetTypeface(new Typeface(current.FontFamily, current.Style, FontWeights.Bold, current.Stretch)); break;
                            case "italic": properties.SetTypeface(new Typeface(current.FontFamily, FontStyles.Italic, current.Weight, current.Stretch)); break;
                            case "strike": properties.SetTextDecorations(TextDecorations.Strikethrough); break;
                            case "code":
                                properties.SetTypeface(new Typeface(new FontFamily("Consolas"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal));
                                properties.SetBackgroundBrush(new SolidColorBrush(Color.FromRgb(243, 246, 250)));
                                break;
                            case "link": properties.SetForegroundBrush(Brushes.RoyalBlue); break;
                        }
                    });
                }
            }
        }
    }
}
