# Read-only diagnostics, compatible with Windows 7's Windows PowerShell 2.0.
# Writes one report to TEMP. Does not install updates or change services.
$ErrorActionPreference = 'Continue'
$reportArchitecture = if ([IntPtr]::Size -eq 8) { 'x64' } else { 'x86' }
$reportPath = Join-Path ([IO.Path]::GetTempPath()) ('FileManagerTool-Win7-' + $reportArchitecture + '-' + [Guid]::NewGuid().ToString('N') + '.txt')
function Write-Report($value) {
    $value | Out-String -Width 220 | Out-File -FilePath $reportPath -Append -Encoding UTF8
}
Write-Report ('FileManagerTool startup diagnostics: ' + (Get-Date).ToString('s'))
Write-Report ('Process architecture: ' + $reportArchitecture + '; PowerShell CLR: ' + [Environment]::Version)
try {
    Write-Report (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion' -ErrorAction Stop | Select-Object ProductName, CurrentVersion, CurrentBuildNumber, CSDVersion, InstallationType)
} catch { Write-Report $_.Exception.Message }
if ($reportArchitecture -eq 'x86' -and $env:PROCESSOR_ARCHITEW6432) {
    Write-Report '32-bit process on 64-bit Windows: System32 DLL accesses below are redirected to SysWOW64.'
}
try {
    Write-Report (Get-WmiObject Win32_OperatingSystem -ErrorAction Stop | Select-Object Caption, Version, OSArchitecture, ServicePackMajorVersion, BuildNumber)
} catch { Write-Report $_.Exception.Message }
foreach ($serviceName in @('wuauserv', 'msiserver', 'TrustedInstaller', 'BITS', 'CryptSvc')) {
    try {
        Write-Report (Get-WmiObject Win32_Service -Filter ("Name='" + $serviceName + "'") -ErrorAction Stop | Select-Object Name, State, StartMode)
    } catch { Write-Report $_.Exception.Message }
}
foreach ($registryPath in @('HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'HKLM:\SOFTWARE\Wow6432Node\Microsoft\NET Framework Setup\NDP\v4\Full')) {
    Write-Report $registryPath
    try {
        Write-Report (Get-ItemProperty -LiteralPath $registryPath -ErrorAction Stop | Select-Object Release, Version, Install)
    } catch { Write-Report $_.Exception.Message }
}
try {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class FileManagerNativeDiagnostic {
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    private static extern IntPtr LoadLibraryW(string path);
    [DllImport("kernel32.dll", CharSet=CharSet.Ansi, ExactSpelling=true, SetLastError=true)]
    private static extern IntPtr GetProcAddress(IntPtr module, string name);
    [DllImport("kernel32.dll")] private static extern bool FreeLibrary(IntPtr module);
    public static int Probe(string path, string exportName) {
        IntPtr module = LoadLibraryW(path);
        if (module == IntPtr.Zero) return Marshal.GetLastWin32Error();
        try { return GetProcAddress(module, exportName) == IntPtr.Zero ? 127 : 0; }
        finally { FreeLibrary(module); }
    }
}
'@ -ErrorAction Stop
    foreach ($name in @('D3DCompiler_47.dll', 'WindowsCodecs.dll')) {
        $systemPath = Join-Path ([Environment]::GetFolderPath('System')) $name
        Write-Report ('Native component: ' + $systemPath)
        if (Test-Path -LiteralPath $systemPath) {
            Write-Report ((Get-Item -LiteralPath $systemPath).VersionInfo | Select-Object FileVersion, ProductVersion, OriginalFilename)
        } else { Write-Report 'File does not exist.' }
        $exportName = if ($name -eq 'D3DCompiler_47.dll') { 'D3DCompile' } else { 'WICCreateImagingFactory_Proxy' }
        $probeResult = [FileManagerNativeDiagnostic]::Probe($systemPath, $exportName)
        Write-Report ('Load/export Windows error: ' + $probeResult + ' (0 = passed)')
    }
} catch { Write-Report $_.Exception.ToString() }
try {
    $installedUpdate = @(Get-WmiObject Win32_QuickFixEngineering -Filter "HotFixID='KB4019990'" -ErrorAction Stop)
    Write-Report ('KB4019990 QFE records: ' + $installedUpdate.Count + ' (absence does not prove the component is missing or exclude a superseding update)')
    if ($installedUpdate.Count -gt 0) { Write-Report ($installedUpdate | Select-Object HotFixID, InstalledOn, Description) }
} catch { Write-Report $_.Exception.Message }
Write-Host ('Diagnostic report: ' + $reportPath)
