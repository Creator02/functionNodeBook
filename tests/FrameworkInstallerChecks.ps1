$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$innoCandidates = @(
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
    (Join-Path $env:USERPROFILE 'AppData\Local\Programs\Inno Setup 6\ISCC.exe'),
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
)
$innoCompiler = $innoCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $innoCompiler) { throw 'Inno Setup 6 was not found.' }
& $innoCompiler /Q (Join-Path $PSScriptRoot 'FrameworkInstallerChecks.iss')
if ($LASTEXITCODE -ne 0) { throw 'Framework verification installer build failed.' }
$checkRoot = Join-Path $repositoryRoot ('artifacts\framework-check\' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $checkRoot | Out-Null
$resultPath = Join-Path $checkRoot 'result.txt'
$logPath = Join-Path $checkRoot 'checks.log'
$arguments = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/RESULT=`"$resultPath`"", "/LOG=`"$logPath`"")
$process = Start-Process -FilePath (Join-Path $repositoryRoot 'artifacts\framework-check\FrameworkInstallerChecks.exe') -ArgumentList $arguments -WindowStyle Hidden -PassThru
if (-not $process.WaitForExit(30000)) { throw 'Framework checks did not finish within 30 seconds.' }
# InitializeSetup deliberately returns false, so no installation is performed.
if (-not (Test-Path -LiteralPath $resultPath)) { throw "Framework checks did not produce results. See $logPath" }
$result = Get-Content -LiteralPath $resultPath -Raw
if ($result -notmatch '^PASS 21 framework installer checks$') { throw $result }
Write-Output $result
Write-Output "Verification log: $logPath"
