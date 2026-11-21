$ErrorActionPreference = 'Stop'
$dependencyRoot = Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts\dependencies\wpf-redist'
$files = @(
    @{ Architecture = 'x86'; ArchiveHash = 'C137DE6E19760936986FEE027696C824E904B4094D5FC882A22593819C8D08715597D89004DD97042B8E89E4E49EB1052C5D79CB0002F0F5FD057F198686D0C9'; DllHash = 'B6BB03086BF06F348A21618E5D5767ABA764D07A40A2872BE486B8A70D9AA1EB' },
    @{ Architecture = 'x64'; ArchiveHash = 'CEE88FEF07643DCEB3D34EA71B64EEAE85B8E39E7042BC4D35BC3A1F1DF29373681DC48E31C01C9F593EC412699F6762B6FC5817433283C89DF35A27CE8885BF'; DllHash = 'A05D04A270F68C8C6D6EA2D23BEBF8CD1D5453B26B5442FA54965F90F1C62082' }
)
Add-Type -AssemblyName System.IO.Compression.FileSystem
foreach ($file in $files) {
    $architecture = $file.Architecture
    $directory = Join-Path $dependencyRoot $architecture
    $dllPath = Join-Path $directory 'D3DCompiler_47.dll'
    if (-not (Test-Path -LiteralPath $dllPath)) {
        New-Item -ItemType Directory -Force -Path $directory | Out-Null
        $archiveName = 'windowsdesktop-runtime-6.0.36-win-' + $architecture + '.zip'
        $archivePath = Join-Path $dependencyRoot $archiveName
        if (-not (Test-Path -LiteralPath $archivePath)) {
            Invoke-WebRequest -Uri ('https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/6.0.36/' + $archiveName) -OutFile ($archivePath + '.download') -UseBasicParsing -TimeoutSec 300
            if ((Get-FileHash -LiteralPath ($archivePath + '.download') -Algorithm SHA512).Hash -ne $file.ArchiveHash) { throw 'WPF redistributable archive hash validation failed.' }
            Move-Item -LiteralPath ($archivePath + '.download') -Destination $archivePath
        }
        if ((Get-FileHash -LiteralPath $archivePath -Algorithm SHA512).Hash -ne $file.ArchiveHash) { throw 'WPF redistributable archive hash validation failed.' }
        $archive = [IO.Compression.ZipFile]::OpenRead($archivePath)
        try {
            $entry = $archive.GetEntry('shared/Microsoft.WindowsDesktop.App/6.0.36/D3DCompiler_47_cor3.dll')
            if (-not $entry) { throw 'Official WPF redistributable was not found in runtime archive.' }
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $dllPath, $false)
        } finally { $archive.Dispose() }
    }
    $signature = Get-AuthenticodeSignature -LiteralPath $dllPath
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'CN=Microsoft Corporation,' -or
        (Get-FileHash -LiteralPath $dllPath -Algorithm SHA256).Hash -ne $file.DllHash) { throw 'A verified Microsoft-signed D3DCompiler redistributable is required.' }
}
