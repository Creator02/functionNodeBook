param([string]$BuildDirectory = (Join-Path (Split-Path -Parent $PSScriptRoot) 'src\FileManagerTool\bin\Release'))
$ErrorActionPreference = 'Stop'
$architecture = if ([IntPtr]::Size -eq 8) { 'x64' } else { 'x86' }
$dllPath = Join-Path $BuildDirectory ($architecture + '\D3DCompiler_47.dll')
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class PrivateCompilerSmoke {
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    private static extern IntPtr LoadLibraryW(string path);
    [DllImport("kernel32.dll", CharSet=CharSet.Ansi, ExactSpelling=true)]
    private static extern IntPtr GetProcAddress(IntPtr module, string name);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string name);
    [DllImport("kernel32.dll")] private static extern bool FreeLibrary(IntPtr module);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int Compile(IntPtr source, UIntPtr size,
        [MarshalAs(UnmanagedType.LPStr)] string sourceName, IntPtr defines, IntPtr include,
        [MarshalAs(UnmanagedType.LPStr)] string entryPoint, [MarshalAs(UnmanagedType.LPStr)] string target,
        uint flags, uint flags2, out IntPtr code, out IntPtr errors);
    public static void Run(string path) {
        IntPtr module = LoadLibraryW(path);
        if (module == IntPtr.Zero) throw new Exception("Load failed: " + Marshal.GetLastWin32Error());
        IntPtr source = IntPtr.Zero, code = IntPtr.Zero, errors = IntPtr.Zero;
        try {
            if (GetModuleHandleW("D3DCompiler_47.dll") != module)
                throw new Exception("Default delay-load name did not resolve the private compiler");
            IntPtr export = GetProcAddress(module, "D3DCompile");
            if (export == IntPtr.Zero) throw new Exception("D3DCompile export missing");
            Compile compile = (Compile)Marshal.GetDelegateForFunctionPointer(export, typeof(Compile));
            byte[] bytes = Encoding.ASCII.GetBytes("float4 main() : SV_Target { return float4(1, 0, 0, 1); }");
            source = Marshal.AllocHGlobal(bytes.Length);
            Marshal.Copy(bytes, 0, source, bytes.Length);
            int result = compile(source, new UIntPtr((uint)bytes.Length), "smoke.hlsl", IntPtr.Zero, IntPtr.Zero,
                "main", "ps_4_0", 0, 0, out code, out errors);
            if (result < 0 || code == IntPtr.Zero) throw new Exception("Shader compilation failed: " + result);
        } finally {
            if (errors != IntPtr.Zero) Marshal.Release(errors);
            if (code != IntPtr.Zero) Marshal.Release(code);
            if (source != IntPtr.Zero) Marshal.FreeHGlobal(source);
            FreeLibrary(module);
        }
    }
}
'@
[PrivateCompilerSmoke]::Run($dllPath)
Write-Output ('PASS PrivateCompiler_' + $architecture + '_CompilesActualShader: ' + $dllPath)
