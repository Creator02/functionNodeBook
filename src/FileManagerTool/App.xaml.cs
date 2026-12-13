using System;
using System.IO;
using System.Threading;
using System.Windows;
using FileManagerTool.Services;

namespace FileManagerTool
{
    public partial class App : Application
    {
        private Mutex _instance;
        private EventWaitHandle _activation;
        private RegisteredWaitHandle _activationWait;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            bool created;
            _instance = new Mutex(true, "Local\\FileManagerTool.Desktop", out created);
            if (!created)
            {
                try { using (var activation = EventWaitHandle.OpenExisting("Local\\FileManagerTool.Activate")) activation.Set(); }
                catch (WaitHandleCannotBeOpenedException) { MessageBox.Show("文件管理器正在启动，请稍后从任务栏或托盘打开。", "文件管理器"); }
                Shutdown();
                return;
            }
            _activation = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\FileManagerTool.Activate");
            _activationWait = ThreadPool.RegisterWaitForSingleObject(_activation, (state, timedOut) =>
            {
                if (!Dispatcher.HasShutdownStarted)
                    Dispatcher.BeginInvoke(new Action(() => (MainWindow as MainWindow)?.RestoreFromTray()));
            }, null, Timeout.Infinite, false);
            DispatcherUnhandledException += (sender, args) =>
            {
                args.Handled = true;
                Log(args.Exception.ToString());
                MessageBox.Show("操作未完成，请重试。\n" + args.Exception.Message, "文件管理器", MessageBoxButton.OK, MessageBoxImage.Warning);
            };
            try
            {
                var paths = new AppPaths(AppDomain.CurrentDomain.BaseDirectory);
                paths.Initialize();
                var repository = new LibraryRepository(paths);
                MainWindow = new MainWindow(paths, repository);
                MainWindow.Show();
            }
            catch (Exception exception)
            {
                MessageBox.Show("启动失败。请确认安装目录可写，且程序文件完整。\n" + exception.Message, "文件管理器", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _activationWait?.Unregister(null);
            _activation?.Dispose();
            if (_instance != null) _instance.Dispose();
            base.OnExit(e);
        }

        internal static void Log(string message)
        {
            try
            {
                string directory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "cache");
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, "application.log");
                if (File.Exists(path) && new FileInfo(path).Length > 1024 * 1024) File.WriteAllText(path, "");
                File.AppendAllText(path, DateTime.Now.ToString("O") + " " + message + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
