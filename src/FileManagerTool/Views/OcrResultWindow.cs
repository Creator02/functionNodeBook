using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using FileManagerTool.Services;
using Microsoft.Win32;

namespace FileManagerTool.Views
{
    public sealed class OcrResultWindow : Window
    {
        private readonly Func<Task<BitmapSource>> _loadImage;
        private readonly TextBox _text;
        private readonly TextBlock _status;
        private readonly ComboBox _language;
        private readonly CheckBox _sparse;
        private readonly Button _recognize, _copy, _save;
        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
        private bool _closed;
        private BitmapSource _image;

        public OcrResultWindow(Window owner, Func<Task<BitmapSource>> loadImage)
        {
            Owner = owner; Topmost = owner?.Topmost == true;
            Title = "识别图片文字";
            Width = 760; Height = 560; MinWidth = 520; MinHeight = 340;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            _loadImage = loadImage;
            var panel = new DockPanel { Margin = new Thickness(16) };
            var tools = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            _language = new ComboBox { Width = 120, Margin = new Thickness(3) };
            foreach (string name in new[] { "简体中文 + 英文", "简体中文", "英文" }) _language.Items.Add(name);
            _language.SelectedIndex = 0; tools.Children.Add(_language);
            _sparse = new CheckBox { Content = "零散文字", ToolTip = "适合界面截图；不勾选时自动分析文档段落", IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8) };
            tools.Children.Add(_sparse);
            _recognize = new Button { Content = "重新识别" };
            _recognize.Click += async (sender, args) => await RecognizeAsync(); tools.Children.Add(_recognize);
            _copy = new Button { Content = "复制文字", IsEnabled = false };
            _copy.Click += (sender, args) =>
            {
                try { Clipboard.SetText(_text.Text); _status.Text = "文字已复制。"; }
                catch (COMException) { _status.Text = "剪贴板正被其他程序占用，请重试。"; }
            };
            tools.Children.Add(_copy);
            _save = new Button { Content = "保存文本…", IsEnabled = false };
            _save.Click += (sender, args) => SaveText(); tools.Children.Add(_save);
            DockPanel.SetDock(tools, Dock.Top); panel.Children.Add(tools);
            _status = new TextBlock { Text = "正在准备识别…", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
            DockPanel.SetDock(_status, Dock.Top); panel.Children.Add(_status);
            _text = new TextBox { AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.NoWrap, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontSize = 16, Padding = new Thickness(10) };
            _text.TextChanged += (sender, args) => _copy.IsEnabled = _save.IsEnabled = !string.IsNullOrWhiteSpace(_text.Text);
            panel.Children.Add(_text); Content = panel;
            Loaded += async (sender, args) => await RecognizeAsync();
            Closed += (sender, args) => { _closed = true; _lifetime.Cancel(); _lifetime.Dispose(); };
        }

        private async Task RecognizeAsync()
        {
            if (!_recognize.IsEnabled || _closed) return;
            if (!string.IsNullOrEmpty(_text.Text) && MessageBox.Show(this, "重新识别将替换当前结果（包括手动修改），是否继续？", "重新识别", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            var cancellation = _lifetime.Token;
            var language = (OcrLanguage)_language.SelectedIndex;
            bool sparse = _sparse.IsChecked == true;
            _recognize.IsEnabled = _language.IsEnabled = _sparse.IsEnabled = false;
            _text.IsReadOnly = true;
            _status.Text = "正在本地识别，图片不会上传。可关闭此窗口返回。";
            try
            {
                if (_image == null) _image = await _loadImage();
                if (_closed) return;
                var result = await new OcrService().RecognizeAsync(_image, language, sparse, cancellation);
                if (_closed) return;
                _text.Text = result.Text;
                _status.Text = string.IsNullOrWhiteSpace(result.Text) ? "没有识别到文字。可以切换语言、调整“零散文字”选项，或截取更清晰的区域后重试。" :
                    "识别完成，请检查文字是否准确，再复制或保存。";
            }
            catch (OperationCanceledException) { }
            catch (Exception exception) { if (!_closed) { _status.Text = exception.Message; App.Log(exception.ToString()); } }
            finally { if (!_closed) { _recognize.IsEnabled = _language.IsEnabled = _sparse.IsEnabled = true; _text.IsReadOnly = false; } }
        }

        private void SaveText()
        {
            var dialog = new SaveFileDialog { Title = "保存识别文字", Filter = "文本文件 (*.txt)|*.txt", DefaultExt = ".txt", AddExtension = true, FileName = "识别文字_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt" };
            if (dialog.ShowDialog(this) != true) return;
            try { OcrService.SaveText(dialog.FileName, _text.Text); _status.Text = "文字已保存：" + dialog.FileName; }
            catch (Exception exception) { _status.Text = "保存未完成：" + exception.Message; }
        }
    }
}
