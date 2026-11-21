using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;

namespace FileManagerTool.Services
{
    public static class NativeStartupCheck
    {
        // Keep the selected compiler loaded so WPF's later delay-load resolves the
        // same module, including the application-private copy on unpatched Win7.
        private static readonly System.Collections.Generic.List<IntPtr> _compilerModules = new System.Collections.Generic.List<IntPtr>();
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryW(string path);
        [DllImport("kernel32.dll")]
        private static extern bool FreeLibrary(IntPtr module);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);

        public static string Check(Action<string> log)
        {
            string systemDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System);
            string privateCompiler = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                Environment.Is64BitProcess ? "x64" : "x86", "D3DCompiler_47.dll");
            string compilerError = CheckCompiler(Path.Combine(systemDirectory, "D3DCompiler_47.dll"), privateCompiler, log);
            if (compilerError != null) return compilerError;
            string codecPath = Path.Combine(systemDirectory, "WindowsCodecs.dll");
            int error = Probe(codecPath, "WICCreateImagingFactory_Proxy");
            log("Native dependency: " + codecPath + "; Windows error=" + error);
            return error == 0 ? null : DescribeFailure("WindowsCodecs.dll", codecPath, error, Environment.OSVersion.Version);
        }

        public static string CheckCompiler(string systemPath, string privatePath, Action<string> log)
        {
            int error = LoadCompiler(systemPath);
            log("System compiler: " + systemPath + "; Windows error=" + error);
            if (error == 0) return null;
            error = LoadCompiler(privatePath);
            log("Application-private compiler: " + privatePath + "; Windows error=" + error);
            return error == 0 ? null : DescribeFailure("D3DCompiler_47.dll", privatePath, error, Environment.OSVersion.Version);
        }

        private static int LoadCompiler(string path)
        {
            IntPtr module = LoadLibraryW(path);
            if (module == IntPtr.Zero) return Marshal.GetLastWin32Error();
            if (GetProcAddress(module, "D3DCompile") == IntPtr.Zero)
            {
                FreeLibrary(module);
                return 127;
            }
            lock (_compilerModules) _compilerModules.Add(module);
            return 0;
        }

        public static int Probe(string path, string requiredExport)
        {
            IntPtr module = LoadLibraryW(path);
            if (module == IntPtr.Zero) return Marshal.GetLastWin32Error();
            try
            {
                if (GetProcAddress(module, requiredExport) == IntPtr.Zero) return 127;
                return 0;
            }
            finally { FreeLibrary(module); }
        }

        public static string DescribeFailure(string name, string path, int error, Version windowsVersion)
        {
            string message = "无法加载 WPF 必需的系统组件 " + name + "。\n路径：" + path +
                "\nWindows 错误码 " + error + "：" + new Win32Exception(error).Message;
            if (name.Equals("D3DCompiler_47.dll", StringComparison.OrdinalIgnoreCase))
                message += "\n系统组件与应用随附组件均无法使用。请将完整新版安装包安装到原目录，恢复与程序位数匹配的 x86/x64 组件；若仍失败，请提供启动日志。";
            else
                message += "\n请通过 Windows 更新或系统组件修复恢复此组件，完成后重启再试。";
            return message;
        }
    }
}
