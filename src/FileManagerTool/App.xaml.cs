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

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            bool created;
            _instance = new Mutex(true, "Local\\FileManagerTool.Desktop", out created);
            if (!created)
            {
                MessageBox.Show("文件管理器已在运行，请查看任务栏。", "文件管理器");
                Shutdown();
                return;
            }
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
