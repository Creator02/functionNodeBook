using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace FileManagerTool
{
    internal static class Program
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int MessageBoxW(IntPtr window, string text, string caption, uint type);

        [STAThread]
        private static int Main(string[] args)
        {
            // Check before constructing Application: a native WPF render-thread failure
            // cannot reliably be caught by DispatcherUnhandledException.
            string logPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FileManagerTool", "InstallerLogs", "startup.log");
            Action<string> log = message => WriteStartupLog(logPath, message);
            log("Starting " + typeof(Program).Assembly.GetName().Version + "; OS=" + Environment.OSVersion +
                "; Process=" + (Environment.Is64BitProcess ? "x64" : "x86") + "; CLR=" + Environment.Version);
            AppDomain.CurrentDomain.UnhandledException += (sender, eventArgs) => log("Unhandled: " + eventArgs.ExceptionObject);
            try
            {
                string error = Services.NativeStartupCheck.Check(log);
                if (error != null)
                {
                    log(error);
                    if (!Array.Exists(args, argument => argument.Equals("/check-startup", StringComparison.OrdinalIgnoreCase)))
                        MessageBoxW(IntPtr.Zero, error + "\n\n诊断日志：" + logPath, "文件管理器启动失败", 0x10);
                    return 1;
                }
                if (Array.Exists(args, argument => argument.Equals("/check-startup", StringComparison.OrdinalIgnoreCase)))
                {
                    log("Native startup checks passed. Diagnostic mode: application not opened.");
                    return 0;
                }
                return RunApplication();
            }
            catch (Exception exception)
            {
                log(exception.ToString());
                MessageBoxW(IntPtr.Zero, "启动失败：" + exception.Message + "\n\n诊断日志：" + logPath,
                    "文件管理器", 0x10);
                return 1;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int RunApplication()
        {
            var application = new App();
            application.InitializeComponent();
            return application.Run();
        }

        private static void WriteStartupLog(string path, string message)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                if (File.Exists(path) && new FileInfo(path).Length > 1024 * 1024) File.WriteAllText(path, "");
                File.AppendAllText(path, DateTime.Now.ToString("O") + " " + message + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
