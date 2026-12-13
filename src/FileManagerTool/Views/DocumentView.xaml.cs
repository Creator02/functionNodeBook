using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FileManagerTool.Models;
using FileManagerTool.Services;

namespace FileManagerTool.Views
{
    public partial class DocumentView : UserControl, INotifyPropertyChanged, IDisposable
    {
        private NoteSnapshot _snapshot;
        private bool _loading, _disposed, _sheetsLoading;
        private int _loadVersion;
        private readonly DraftStore _draftStore;
        private string _draftKey;
        private readonly DispatcherTimer _draftTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private readonly DispatcherTimer _mediaTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        public FileItem File { get; private set; }
        public bool IsDirty => _snapshot != null && Editor.Text != _snapshot.Text;
        public string DocumentTitle => File.Name + (IsDirty ? " *" : "");
        public event PropertyChangedEventHandler PropertyChanged;
        public event Action<DocumentView> Saved;
        private Window OwnerWindow => Window.GetWindow(this) ?? Application.Current.MainWindow;
        public bool HasNoteFocus
        {
            get
            {
                var focused = FocusManager.GetFocusedElement(OwnerWindow) as DependencyObject;
                return _snapshot != null && !_disposed &&
                    (Editor.IsKeyboardFocusWithin || (focused != null && Editor.IsAncestorOf(focused)));
            }
        }
        public int NoteInsertionOffset => Editor.CaretOffset;
        public bool CanSearchText => _snapshot != null && !_disposed && IsEnabled && EditorPanel.Visibility == Visibility.Visible;
        public string SearchText => Editor.Text;
        public string SelectedSearchText => Editor.SelectedText;
        public int SearchSelectionStart => Editor.SelectionStart;
        public int SearchSelectionLength => Editor.SelectionLength;

        public void SelectSearchMatch(TextSearchMatch match)
        {
            Editor.Select(match.Offset, match.Length);
            Editor.ScrollTo(match.Line, match.Column);
        }

        public void ReplaceSearchMatches(string expectedText, System.Collections.Generic.IList<TextSearchMatch> matches)
        {
            if (!CanSearchText || Editor.Text != expectedText) throw new InvalidOperationException("文件内容已变化，请重新查找后再替换。");
            using (Editor.Document.RunUpdate())
                for (int i = matches.Count - 1; i >= 0; i--)
                    Editor.Document.Replace(matches[i].Offset, matches[i].Length, matches[i].Replacement);
        }

        public void InsertScreenshot(string imagePath, int offset)
        {
            if (_snapshot == null || _disposed) throw new InvalidOperationException("原笔记已关闭，图片已保存在：" + imagePath);
            string reference = ScreenCaptureService.ImageReference(File.Path, imagePath, Editor.MarkdownEnabled);
            string newline = Editor.Text.Contains("\r\n") ? "\r\n" : "\n";
            int insertion = Math.Min(offset, Editor.Document.TextLength);
            string snippet = newline + reference + newline;
            Editor.Document.Insert(insertion, snippet);
            Editor.Select(insertion + snippet.Length, 0);
            Editor.CaretOffset = insertion + snippet.Length;
            Editor.Focus();
        }

        public DocumentView(FileItem file, DraftStore draftStore = null)
        {
            _draftStore = draftStore; _draftKey = file.Id ?? Path.GetFullPath(file.Path);
            File = file; InitializeComponent();
            AddEditorContextMenu();
            Editor.TextArea.PreviewKeyDown += (sender, args) =>
            {
                if (args.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control && PasteClipboardImage()) args.Handled = true;
            };
            _draftTimer.Tick += async (sender, args) =>
            {
                try { await PreserveDraftAsync(); }
                catch (Exception exception)
                {
                    App.Log(exception.ToString());
                    Notice.Text = "草稿保留失败，请及时 Ctrl+S 保存或另存为：" + exception.Message;
                    Notice.Visibility = Visibility.Visible;
                    if (!_disposed) _draftTimer.Start();
                }
            };
            Editor.TextArea.Caret.PositionChanged += (sender, args) => { if (IsDirty) ScheduleDraft(); };
            _mediaTimer.Tick += (sender, args) => { if (!MediaPosition.IsMouseCaptureWithin) MediaPosition.Value = Player.Position.TotalSeconds; };
            Unloaded += (sender, args) => { Player.Pause(); _mediaTimer.Stop(); };
        }

        public void UpdateFile(FileItem file)
        {
            bool moved = _snapshot != null && !string.Equals(_snapshot.Path, file.Path, StringComparison.OrdinalIgnoreCase);
            File = file;
            Editor.DocumentPath = file.Path;
            if (_snapshot != null) _snapshot.Path = file.Path;
            if (moved && IsDirty) ScheduleDraft();
            DocumentName.Text = file.Name; PathLabel.Text = file.Path; PathLabel.ToolTip = file.Path;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DocumentTitle)));
        }

        public async Task LoadAsync(int sheet = 0, NoteDraft draft = null)
        {
            RecognizeImage.Visibility = Visibility.Collapsed;
            int version = ++_loadVersion;
            UpdateFile(File);
            Player.Stop(); _mediaTimer.Stop();
            foreach (var panel in new UIElement[] { EditorPanel, ImagePreview, TextPreview, DocumentPreview, TablePreview, MediaPanel, SheetPicker }) panel.Visibility = Visibility.Collapsed;
            Message.Text = "正在加载…"; Message.Visibility = Visibility.Visible; Notice.Visibility = Visibility.Collapsed;
            try
            {
                if ((draft != null || NoteFileService.CanEdit(File.Path)) && !File.IsDirectory)
                {
                    NoteSnapshot snapshot = null;
                    try { snapshot = await Task.Run(() => NoteFileService.Load(File.Path)); }
                    catch (Exception) when (draft != null) { /* A missing/unreadable source must not hide its recovery copy. */ }
                    if (_disposed || version != _loadVersion) return;
                    bool recovered = draft != null && (snapshot == null || snapshot.Text != draft.Text);
                    bool conflict = recovered && (snapshot == null || !snapshot.Hash.SequenceEqual(draft.Original.Hash));
                    _snapshot = recovered ? draft.Original : snapshot;
                    _snapshot.Path = File.Path;
                    if (draft != null) _draftKey = draft.DocumentId;
                    _loading = true;
                    Editor.MarkdownEnabled = NoteFileService.IsMarkdown(File.Path);
                    Editor.Text = recovered ? draft.Text : _snapshot.Text;
                    if (recovered)
                    {
                        int start = Math.Max(0, Math.Min(draft.SelectionStart, Editor.Document.TextLength));
                        Editor.Select(start, Math.Max(0, Math.Min(draft.SelectionLength, Editor.Document.TextLength - start)));
                        Editor.CaretOffset = Math.Max(0, Math.Min(draft.CaretOffset, Editor.Document.TextLength));
                    }
                    _loading = false;
                    EditorPanel.Visibility = Visibility.Visible;
                    Message.Visibility = Visibility.Collapsed;
                    if (Editor.Text.Length > 200000) { Notice.Text = "前 20 万个字符显示排版效果，其余内容显示原文。保存时会保留全部内容。"; Notice.Visibility = Visibility.Visible; }
                    if (recovered)
                    {
                        Notice.Text = _draftKey.StartsWith("reload-", StringComparison.Ordinal) ? "这是重新加载前保留的修改，可通过“另存为”保存。" :
                            conflict ? "已恢复草稿，但原文件已变化或暂时无法找到。建议先另存为，再与原文件比较。" : "已恢复未保存的内容。按 Ctrl+S 保存到原文件；关闭后仍会保留草稿。";
                        Notice.Visibility = Visibility.Visible;
                    }
                    else if (draft != null && _draftStore != null) await _draftStore.DeleteAsync(_draftKey);
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DocumentTitle))); return;
                }
                var preview = await PreviewService.LoadAsync(File.Path, sheet);
                if (_disposed || version != _loadVersion) return;
                Message.Visibility = Visibility.Collapsed;
                Notice.Text = preview.Notice; Notice.Visibility = string.IsNullOrEmpty(preview.Notice) ? Visibility.Collapsed : Visibility.Visible;
                switch (preview.Kind)
                {
                    case "image": ImagePreview.Source = preview.Image; ImagePreview.Visibility = RecognizeImage.Visibility = Visibility.Visible; break;
                    case "text": TextPreview.Text = preview.Text; TextPreview.Visibility = Visibility.Visible; break;
                    case "document":
                        var document = new FlowDocument { FontFamily = new FontFamily("Microsoft YaHei UI"), FontSize = 14, PagePadding = new Thickness(20) };
                        foreach (var paragraph in preview.Paragraphs) document.Blocks.Add(new Paragraph(new Run(paragraph.Text)) { FontSize = paragraph.Heading ? 22 : 14, FontWeight = paragraph.Heading ? FontWeights.SemiBold : FontWeights.Normal });
                        DocumentPreview.Document = document; DocumentPreview.Visibility = Visibility.Visible; break;
                    case "table":
                        TablePreview.ItemsSource = preview.Table.DefaultView; TablePreview.Visibility = Visibility.Visible;
                        if (preview.Sheets != null) { _sheetsLoading = true; SheetPicker.ItemsSource = preview.Sheets; SheetPicker.SelectedIndex = sheet; SheetPicker.Visibility = Visibility.Visible; _sheetsLoading = false; }
                        break;
                    case "media": Player.Source = new Uri(File.Path); Player.Volume = Volume.Value; MediaPanel.Visibility = Visibility.Visible; Player.Play(); _mediaTimer.Start(); break;
                    default: Message.Text = preview.Text; Message.Visibility = Visibility.Visible; break;
                }
            }
            catch (Exception exception)
            {
                if (_disposed || version != _loadVersion) return;
                Message.Text = "无法打开此内容。\n" + exception.Message; Message.Visibility = Visibility.Visible;
            }
        }

        private void OnEditorChanged(object sender, EventArgs args)
        {
            if (_loading || _snapshot == null) return;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DocumentTitle)));
            ScheduleDraft();
        }

        public async Task<NoteDraft> ReloadAsync()
        {
            if (_disposed) return null;
            if (_snapshot == null) { await LoadAsync(); return null; }
            string path = File.Path, before = Editor.Text;
            int caret = Editor.CaretOffset;
            var snapshot = await Task.Run(() => NoteFileService.Load(path));
            if (_disposed || Editor.Text != before || File.Path != path) throw new InvalidOperationException("文件内容或路径已变化，未执行重新加载，请重试。");
            NoteDraft backup = null;
            if (IsDirty)
            {
                if (_draftStore == null) throw new InvalidOperationException("无法保留原来的修改，已取消重新加载。");
                backup = NoteDraft.Capture("reload-" + Guid.NewGuid().ToString("N"), _snapshot, before, Editor.SelectionStart, Editor.SelectionLength, caret);
                backup.Original.Path = Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + "（重新加载前的草稿-" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6) + "）" + Path.GetExtension(path));
                await _draftStore.SaveAsync(backup);
                if (_disposed || Editor.Text != before || File.Path != path) throw new InvalidOperationException("文件内容或路径已变化，原来的修改已保留为草稿；未重新加载，请重试。");
            }
            _draftTimer.Stop();
            _loading = true;
            try
            {
                _snapshot = snapshot;
                Editor.RefreshImages();
                Editor.MarkdownEnabled = NoteFileService.IsMarkdown(path);
                Editor.Text = snapshot.Text;
                Editor.CaretOffset = Math.Min(caret, Editor.Document.TextLength);
            }
            finally { _loading = false; }
            Notice.Text = backup == null ? "已重新加载文件内容。" : "已重新加载文件内容；原来的修改保留在独立的“重新加载前的草稿”标签页中。";
            Notice.Visibility = Visibility.Visible;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DocumentTitle)));
            if (_draftStore != null) await _draftStore.DeleteAsync(_draftKey);
            return backup;
        }

        private void ScheduleDraft() { if (_draftStore != null && !_disposed && !_loading) _draftTimer.Start(); }

        public async Task PreserveDraftAsync()
        {
            _draftTimer.Stop();
            if (_draftStore == null || _snapshot == null || _disposed) return;
            if (IsDirty)
                await _draftStore.SaveAsync(NoteDraft.Capture(_draftKey, _snapshot, Editor.Text, Editor.SelectionStart, Editor.SelectionLength, Editor.CaretOffset));
            else await _draftStore.DeleteAsync(_draftKey);
        }

        private async void ClearSavedDraft()
        {
            try { await PreserveDraftAsync(); }
            catch (Exception exception) { App.Log(exception.ToString()); Notice.Text = "原文件已保存，但草稿记录暂时未能更新，程序会自动重试。"; Notice.Visibility = Visibility.Visible; ScheduleDraft(); }
        }

        private void AddEditorContextMenu()
        {
            var menu = new ContextMenu();
            menu.Items.Add(new MenuItem { Header = "撤销", Command = ApplicationCommands.Undo, CommandTarget = Editor.TextArea });
            menu.Items.Add(new MenuItem { Header = "重做", Command = ApplicationCommands.Redo, CommandTarget = Editor.TextArea });
            menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem { Header = "剪切", Command = ApplicationCommands.Cut, CommandTarget = Editor.TextArea });
            menu.Items.Add(new MenuItem { Header = "复制", Command = ApplicationCommands.Copy, CommandTarget = Editor.TextArea });
            var paste = new MenuItem { Header = "粘贴" };
            paste.Click += (sender, args) =>
            {
                if (!PasteClipboardImage()) ApplicationCommands.Paste.Execute(null, Editor.TextArea);
            };
            menu.Items.Add(paste);
            menu.Items.Add(new MenuItem { Header = "全选", Command = ApplicationCommands.SelectAll, CommandTarget = Editor.TextArea });
            menu.Items.Add(new Separator());
            var format = new MenuItem { Header = "整理代码格式" };
            foreach (bool json in new[] { true, false })
            {
                var item = new MenuItem { Header = json ? "格式化 JSON" : "格式化 XML" };
                item.Click += async (sender, args) =>
                {
                    try { await FormatTextAsync(json); }
                    catch (Exception exception) { Notice.Text = "格式化未完成：" + exception.Message; Notice.Visibility = Visibility.Visible; }
                };
                format.Items.Add(item);
            }
            menu.Items.Add(format);
            var refreshImages = new MenuItem { Header = "重新加载图片", ToolTip = "重新读取本地图片或重新获取 HTTP/HTTPS 图片" };
            refreshImages.Click += (sender, args) => Editor.RefreshImages();
            menu.Opened += (sender, args) => refreshImages.Visibility = Editor.MarkdownEnabled ? Visibility.Visible : Visibility.Collapsed;
            menu.Items.Add(refreshImages);
            Editor.ContextMenu = menu;
        }

        private bool PasteClipboardImage()
        {
            if (_snapshot == null || _disposed || !Clipboard.ContainsImage()) return false;
            try
            {
                var image = Clipboard.GetImage();
                if (image == null) return false;
                string folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(File.Path)), "截图");
                Directory.CreateDirectory(folder);
                string path = Path.Combine(folder, "截图_" + Guid.NewGuid().ToString("N") + ".png");
                ScreenCaptureService.SaveImageToFile(image, path);
                InsertScreenshot(path, Editor.CaretOffset);
                return true;
            }
            catch (Exception exception)
            {
                Notice.Text = "粘贴截图未完成：" + exception.Message;
                Notice.Visibility = Visibility.Visible;
                return true;
            }
        }

        public async Task FormatTextAsync(bool json)
        {
            if (!CanSearchText) return;
            string before = Editor.Text;
            int start = Editor.SelectionLength > 0 ? Editor.SelectionStart : 0;
            int length = Editor.SelectionLength > 0 ? Editor.SelectionLength : before.Length;
            string target = before.Substring(start, length);
            string newline = before.Contains("\r\n") ? "\r\n" : before.Contains("\n") ? "\n" : Environment.NewLine;
            string formatted = await Task.Run(() => json ? TextFormattingService.FormatJson(target, newline) : TextFormattingService.FormatXml(target, newline));
            if (!CanSearchText || Editor.Text != before) throw new InvalidOperationException("格式化期间内容已改变，未修改原文，请重试。");
            if (formatted != target)
                using (Editor.Document.RunUpdate()) Editor.Document.Replace(start, length, formatted);
            Editor.Select(start, formatted.Length);
            Editor.Focus();
        }

        public bool Save()
        {
            if (_snapshot == null || !IsDirty) return true;
            try
            {
                NoteFileService.Save(_snapshot, Editor.Text);
                ClearSavedDraft();
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DocumentTitle)));
                Saved?.Invoke(this); return true;
            }
            catch (Exception exception) { MessageBox.Show(OwnerWindow, exception.Message, "保存未完成", MessageBoxButton.OK, MessageBoxImage.Warning); return false; }
        }

        public bool SaveAs(string destination, Action<string> relink)
        {
            try
            {
                if (File.IsDirectory) throw new InvalidOperationException("请选择文件进行另存为。");
                NoteSnapshot saved = null;
                if (_snapshot != null) saved = NoteFileService.SaveAs(_snapshot, Editor.Text, destination);
                else if (!string.Equals(File.Path, destination, StringComparison.OrdinalIgnoreCase)) System.IO.File.Copy(File.Path, destination, true);
                relink(destination);
                if (saved != null) { _snapshot = saved; Editor.MarkdownEnabled = NoteFileService.IsMarkdown(destination); ClearSavedDraft(); }
                File.Path = destination;
                UpdateFile(File); Saved?.Invoke(this); return true;
            }
            catch (Exception exception) { MessageBox.Show(OwnerWindow, exception.Message, "另存为未完成", MessageBoxButton.OK, MessageBoxImage.Warning); return false; }
        }

        private async void OnSheetChanged(object sender, SelectionChangedEventArgs args) { if (!_sheetsLoading && SheetPicker.SelectedIndex >= 0) await LoadAsync(SheetPicker.SelectedIndex); }
        private void OnPlay(object sender, RoutedEventArgs args) { Player.Play(); _mediaTimer.Start(); }
        private void OnPause(object sender, RoutedEventArgs args) { Player.Pause(); }
        private void OnStop(object sender, RoutedEventArgs args) { Player.Stop(); MediaPosition.Value = 0; }
        private void OnSeek(object sender, MouseButtonEventArgs args) { Player.Position = TimeSpan.FromSeconds(MediaPosition.Value); }
        private void OnVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> args) { if (Player != null) Player.Volume = args.NewValue; }
        private void OnMediaOpened(object sender, RoutedEventArgs args) { MediaPosition.Maximum = Player.NaturalDuration.HasTimeSpan ? Math.Max(1, Player.NaturalDuration.TimeSpan.TotalSeconds) : 1; }
        private void OnMediaFailed(object sender, ExceptionRoutedEventArgs args) { Notice.Text = "系统无法播放此文件。" + args.ErrorException.Message; Notice.Visibility = Visibility.Visible; }
        private void OnRecognizeImage(object sender, RoutedEventArgs args)
        {
            string path = File.Path;
            new OcrResultWindow(OwnerWindow, () => Task.Run(() => OcrService.LoadImage(path))).ShowDialog();
        }

        public void Dispose() { _disposed = true; _loadVersion++; _draftTimer.Stop(); _mediaTimer.Stop(); Editor.DisposeImages(); Player.Close(); }
    }
}
