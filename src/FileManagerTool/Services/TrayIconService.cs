using System;
using System.Drawing;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace FileManagerTool.Services
{
    public sealed class TrayIconService : IDisposable
    {
        private readonly Forms.NotifyIcon _icon;
        private readonly Forms.ContextMenuStrip _menu;
        private readonly Icon _image;
        private bool _disposed;

        public TrayIconService(Dispatcher dispatcher, Action restore, Action exit)
        {
            var resource = Application.GetResourceStream(new Uri("pack://application:,,,/FileManagerTool;component/Assets/FileManagerTool.ico"));
            using (resource.Stream)
            using (var image = new Icon(resource.Stream)) _image = (Icon)image.Clone();
            _menu = new Forms.ContextMenuStrip();
            _menu.Items.Add("打开文件管理器", null, (sender, args) => Dispatch(dispatcher, restore));
            _menu.Items.Add(new Forms.ToolStripSeparator());
            _menu.Items.Add("退出程序", null, (sender, args) => Dispatch(dispatcher, exit));
            _icon = new Forms.NotifyIcon { Icon = _image, Text = "文件管理器 · 双击打开，右键退出", ContextMenuStrip = _menu };
            _icon.DoubleClick += (sender, args) => Dispatch(dispatcher, restore);
        }

        private void Dispatch(Dispatcher dispatcher, Action action)
        {
            if (!_disposed && !dispatcher.HasShutdownStarted)
                dispatcher.BeginInvoke(new Action(() => { if (!_disposed) action(); }));
        }

        public void Show() { _icon.Visible = true; }
        public void Hide() { if (!_disposed) _icon.Visible = false; }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _icon.Visible = false; _icon.Dispose(); _menu.Dispose(); _image.Dispose();
        }
    }
}
