param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [switch]$Test,
    [switch]$Installer,
    [string]$FrameworkInstaller
)

$ErrorActionPreference = 'Stop'
$vswherePath = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (-not (Test-Path -LiteralPath $vswherePath)) { throw 'Install Visual Studio with .NET desktop development or the corresponding Build Tools workload.' }
$msbuildPath = & $vswherePath -latest -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
if (-not $msbuildPath) { throw 'MSBuild was not found.' }

Push-Location $PSScriptRoot
try {
    & (Join-Path $PSScriptRoot 'installer\PrepareWpfRedist.ps1')
    & (Join-Path $PSScriptRoot 'installer\PrepareOcrData.ps1')
    & $msbuildPath FileManagerTool.sln /restore "/p:Configuration=$Configuration" /nologo /verbosity:minimal
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    if ($Test) {
        & (Join-Path $PSScriptRoot "tests\FileManagerTool.Tests\bin\$Configuration\FileManagerTool.Tests.exe")
        if ($LASTEXITCODE -ne 0) { throw 'Behavioral checks failed.' }
    }
    if ($Installer) {
        if ($Configuration -ne 'Release') { throw 'Use Release configuration for the installer.' }
        if (-not $FrameworkInstaller) {
            $FrameworkInstaller = Join-Path $PSScriptRoot 'artifacts\dependencies\ndp48-x86-x64-allos-enu.exe'
            if (-not (Test-Path -LiteralPath $FrameworkInstaller)) {
                New-Item -ItemType Directory -Force -Path (Split-Path -Parent $FrameworkInstaller) | Out-Null
                $downloadPath = $FrameworkInstaller + '.download'
                Invoke-WebRequest -Uri 'https://go.microsoft.com/fwlink/?linkid=2088631' -OutFile $downloadPath -TimeoutSec 300 -UseBasicParsing
                $signature = Get-AuthenticodeSignature -LiteralPath $downloadPath
                if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'CN=Microsoft Corporation,') { throw 'Bundled .NET installer signature validation failed.' }
                Move-Item -LiteralPath $downloadPath -Destination $FrameworkInstaller
            }
        }
        $frameworkPath = (Resolve-Path -LiteralPath $FrameworkInstaller).Path
        $frameworkSignature = Get-AuthenticodeSignature -LiteralPath $frameworkPath
        if ($frameworkSignature.Status -ne 'Valid' -or $frameworkSignature.SignerCertificate.Subject -notmatch 'CN=Microsoft Corporation,') { throw 'A valid Microsoft-signed .NET Framework installer is required.' }
        $innoCandidates = @(
            (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
            (Join-Path $env:USERPROFILE 'AppData\Local\Programs\Inno Setup 6\ISCC.exe'),
            "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
            "${env:ProgramFiles}\Inno Setup 6\ISCC.exe"
        )
        $innoCompiler = $innoCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
        if (-not $innoCompiler) { throw 'Inno Setup 6 was not found.' }
        if ($Test) {
            & (Join-Path $PSScriptRoot 'tests\FrameworkInstallerChecks.ps1')
        }
        $innoArguments = @('/Qp', "/DFrameworkInstaller=$frameworkPath")
        $innoArguments += 'installer\FileManagerTool.iss'
        & $innoCompiler @innoArguments
        if ($LASTEXITCODE -ne 0) { throw 'Installer build failed.' }
    }
} finally { Pop-Location }
