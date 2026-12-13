param([switch]$SkipApplicationLaunch)
$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$checkId = [Guid]::NewGuid().ToString('N')
$checkRoot = Join-Path $repositoryRoot ('artifacts\install-check-' + $checkId)
$installRoot = Join-Path $checkRoot '用户选择的目录\File Manager'
$locationKey = 'Software\FileManagerTool.InstallerVerification.' + $checkId
$outputName = 'FileManagerTool-InstallerVerification-' + $checkId
$installerPath = Join-Path $repositoryRoot ('artifacts\' + $outputName + '.exe')
$innoCandidates = @(
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
    (Join-Path $env:USERPROFILE 'AppData\Local\Programs\Inno Setup 6\ISCC.exe'),
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
)
$innoCompiler = $innoCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $innoCompiler) { throw 'Inno Setup 6 was not found.' }
New-Item -ItemType Directory -Path $checkRoot | Out-Null
& $innoCompiler /Q "/DAppIdValue=FileManagerTool.InstallCheck.$checkId" "/DAppRegistryKey=$locationKey" "/DOutputBaseName=$outputName" "/DDefaultInstallDirectory=$checkRoot\unexpected-default" "/DAppGroupName=FileManagerTool-Verification-$checkId" "/DAppMutexName=Local\FileManagerTool.Verification.$checkId" (Join-Path $repositoryRoot 'installer\FileManagerTool.iss')
if ($LASTEXITCODE -ne 0) { throw 'Verification installer build failed.' }

function Read-UserPath {
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Environment')
    try {
        $exists = $key.GetValueNames() -contains 'Path'
        [PSCustomObject]@{
            Exists = $exists
            Value = $key.GetValue('Path', '', [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
            Kind = if ($exists) { $key.GetValueKind('Path') } else { [Microsoft.Win32.RegistryValueKind]::ExpandString }
        }
    } finally { $key.Dispose() }
}

function Read-Location {
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($locationKey)
    if (-not $key) { return $null }
    try { return $key.GetValue('InstallDir', $null) } finally { $key.Dispose() }
}

function Install-VerificationCopy([switch]$ReusePreviousDirectory) {
    $arguments = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/NOICONS', '/TASKS=""', "/LOG=`"$checkRoot\install.log`"")
    if (-not $ReusePreviousDirectory) { $arguments += "/DIR=`"$installRoot`"" }
    $process = Start-Process -FilePath $installerPath -ArgumentList $arguments -WindowStyle Hidden -PassThru
    if (-not $process.WaitForExit(60000)) { throw 'Installer did not finish within 60 seconds.' }
    if ($process.ExitCode -ne 0) { throw ('Installer exit code ' + $process.ExitCode) }
}

function Uninstall-VerificationCopy([string]$Directory) {
    $uninstaller = Join-Path $Directory 'unins000.exe'
    if (-not (Test-Path -LiteralPath $uninstaller)) { return }
    $process = Start-Process -FilePath $uninstaller -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',"/LOG=`"$checkRoot\uninstall.log`"" -WindowStyle Hidden -PassThru
    if (-not $process.WaitForExit(60000)) { throw 'Uninstaller did not finish within 60 seconds.' }
    if ($process.ExitCode -ne 0) { throw ('Uninstaller exit code ' + $process.ExitCode) }
    # Allow Inno's temporary uninstaller process to release its mutex before the next uninstall.
    Start-Sleep -Seconds 1
}

$originalPath = Read-UserPath
$originalPath | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $checkRoot 'user-path-before.json') -Encoding UTF8
$installedDirectories = New-Object 'System.Collections.Generic.List[string]'
try {
    $externalFile = Join-Path $checkRoot 'original.txt'
    Set-Content -LiteralPath $externalFile -Value 'external original'
    $installedDirectories.Add($installRoot)
    Install-VerificationCopy
    if (-not (Select-String -LiteralPath (Join-Path $checkRoot 'install.log') -Pattern 'Skipping bundled runtime installation' -Quiet)) { throw 'Installer did not skip the bundled runtime on this .NET 4.8+ system.' }
    if ((Read-Location) -ne $installRoot) { throw 'Custom installation location was not recorded.' }
    foreach ($architecture in @('x86', 'x64')) {
        $compilerPath = Join-Path $installRoot ($architecture + '\D3DCompiler_47.dll')
        $expectedCompiler = Join-Path $repositoryRoot ('src\FileManagerTool\bin\Release\' + $architecture + '\D3DCompiler_47.dll')
        if (-not (Test-Path -LiteralPath $compilerPath) -or
            (Get-FileHash -LiteralPath $compilerPath -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $expectedCompiler -Algorithm SHA256).Hash) { throw ('Installed compiler missing or changed: ' + $architecture) }
    }
    foreach ($relativePath in @('Tesseract.dll', 'x86\tesseract50.dll', 'x86\leptonica-1.82.0.dll', 'x64\tesseract50.dll', 'x64\leptonica-1.82.0.dll', 'tessdata\chi_sim.traineddata', 'tessdata\eng.traineddata')) {
        $installedOcrPath = Join-Path $installRoot $relativePath
        $expectedOcrPath = Join-Path $repositoryRoot ('src\FileManagerTool\bin\Release\' + $relativePath)
        if (-not (Test-Path -LiteralPath $installedOcrPath) -or
            (Get-FileHash -LiteralPath $installedOcrPath -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $expectedOcrPath -Algorithm SHA256).Hash) { throw ('Installed OCR component missing or changed: ' + $relativePath) }
    }
    Write-Output 'PASS Install_OfflineOcr_BundlesMatchingNativeEnginesAndLanguageModels'
    if (Select-String -LiteralPath (Join-Path $checkRoot 'install.log') -Pattern 'Installing Microsoft windows6.1-kb4019990' -Quiet) { throw 'Installer still attempted to install the retired WPF system update.' }
    $expectedPath = if ($originalPath.Value -eq '') { $installRoot } else { $originalPath.Value + ';' + $installRoot }
    $actualPath = Read-UserPath
    if ($actualPath.Value -cne $expectedPath -or $actualPath.Kind -ne $originalPath.Kind) { throw 'User PATH content or registry value type was altered unexpectedly.' }
    Write-Output 'PASS Install_CustomDirectory_RecordsLocationAndPreservesUserPath'

    $applicationPath = Join-Path $installRoot 'FileManagerTool.exe'
    $stateSentinelPath = Join-Path $installRoot 'state\library.sqlite'
    if ($SkipApplicationLaunch) {
        New-Item -ItemType Directory -Force -Path (Join-Path $installRoot 'state'),(Join-Path $installRoot 'cache') | Out-Null
        $stateSentinelPath = Join-Path $installRoot 'state\verification-state.txt'
        Set-Content -LiteralPath $stateSentinelPath -Value 'isolated upgrade state sentinel'
        Write-Output 'SKIP InstalledApplication_StartupAndDatabaseInitialization (existing user application is preserved)'
    } else {
        $applicationProcess = Start-Process -FilePath $applicationPath -WindowStyle Hidden -PassThru
        try {
            Start-Sleep -Seconds 2
            $applicationProcess.Refresh()
            if ($applicationProcess.HasExited -or -not (Test-Path -LiteralPath $stateSentinelPath)) { throw 'Installed application did not start and initialize its database.' }
        } finally {
            $applicationProcess.Refresh()
            if (-not $applicationProcess.HasExited) { Stop-Process -Id $applicationProcess.Id }
        }
    }
    $managedFile = Join-Path $installRoot 'data\imported.txt'
    $screenshot = Join-Path $installRoot 'data\screenshot.png'
    Set-Content -LiteralPath $managedFile -Value 'managed copy'
    Set-Content -LiteralPath $screenshot -Value 'screenshot preservation sentinel'
    Set-Content -LiteralPath (Join-Path $installRoot 'cache\temporary.txt') -Value 'cache'
    Install-VerificationCopy -ReusePreviousDirectory
    $reinstalledLocation = Read-Location
    $reinstalledPath = Read-UserPath
    if ($reinstalledLocation -ne $installRoot -or $reinstalledPath.Value -cne $expectedPath) {
        $ownEntries = @($reinstalledPath.Value -split ';' | Where-Object { $_ -like "*$checkId*" })
        throw ('Reinstall mismatch. LocationMatches=' + ($reinstalledLocation -eq $installRoot) + '; ExpectedPathLength=' + $expectedPath.Length + '; ActualPathLength=' + $reinstalledPath.Value.Length + '; TestEntries=' + ($ownEntries -join '|'))
    }
    if (-not (Select-String -LiteralPath (Join-Path $checkRoot 'install.log') -Pattern 'Previous installation directory:' -Quiet)) { throw 'Previous-directory display was not initialized.' }
    if (-not (Test-Path -LiteralPath $managedFile) -or -not (Test-Path -LiteralPath $stateSentinelPath)) { throw 'Upgrade did not preserve user files and state.' }
    Write-Output 'PASS Reinstall_WithoutDirectoryArgument_ReusesLocationWithoutDuplicatePath'

    $firstInstallRoot = $installRoot
    $installRoot = Join-Path $checkRoot '更换后的安装目录\File Manager'
    $installedDirectories.Add($installRoot)
    Install-VerificationCopy
    $changedExpectedPath = if ($originalPath.Value -eq '') { $installRoot } else { $originalPath.Value + ';' + $installRoot }
    if ((Read-Location) -ne $installRoot -or (Read-UserPath).Value -cne $changedExpectedPath) { throw 'Changing the installation directory left an obsolete owned PATH entry.' }
    if (-not (Test-Path -LiteralPath $managedFile)) { throw 'Changing the installation directory removed original user data.' }
    Write-Output 'PASS ChangeDirectory_ReplacesOwnedPathEntryAndPreservesOldUserFiles'
    Uninstall-VerificationCopy $installRoot
    [void]$installedDirectories.Remove($installRoot)
    $installRoot = $firstInstallRoot
    Uninstall-VerificationCopy $installRoot
    [void]$installedDirectories.Remove($installRoot)
    if ((Read-UserPath).Value -cne $originalPath.Value -or (Read-Location)) { throw 'Uninstall did not clean the owned PATH entry and location record.' }
    if ((Test-Path -LiteralPath $applicationPath) -or (Test-Path -LiteralPath (Join-Path $installRoot 'state')) -or (Test-Path -LiteralPath (Join-Path $installRoot 'cache'))) { throw 'Application, state, or cache remains after uninstall.' }
    foreach ($preservedPath in @($externalFile, $managedFile, $screenshot)) {
        if (-not (Test-Path -LiteralPath $preservedPath)) { throw ('User file was removed ' + $preservedPath) }
    }
    Write-Output 'PASS Uninstall_CleansOwnedPathAndState_PreservesOtherPathsAndUserFiles'

    $installRoot = Join-Path $checkRoot '预先加入 PATH\File Manager'
    $installedDirectories.Add($installRoot)
    $preexistingEntry = '"' + $installRoot.ToLowerInvariant() + '\"'
    $preexistingPath = if ($originalPath.Value -eq '') { $preexistingEntry } else { $originalPath.Value + ';' + $preexistingEntry }
    $environmentKey = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Environment', $true)
    try { $environmentKey.SetValue('Path', $preexistingPath, $originalPath.Kind) } finally { $environmentKey.Dispose() }
    Install-VerificationCopy
    if ((Read-UserPath).Value -cne $preexistingPath) { throw 'Equivalent existing PATH entry was duplicated.' }
    Uninstall-VerificationCopy $installRoot
    [void]$installedDirectories.Remove($installRoot)
    if ((Read-UserPath).Value -cne $preexistingPath) { throw 'Uninstall removed a user-owned preexisting PATH entry.' }
    Write-Output 'PASS ExistingQuotedPath_WithTrailingSlash_IsDeduplicatedAndPreservedOnUninstall'
    Write-Output ('Verification logs and retained test files ' + $checkRoot)
} finally {
    foreach ($directory in $installedDirectories) {
        try { Uninstall-VerificationCopy $directory } catch { Write-Warning $_ }
    }
    $currentPath = Read-UserPath
    $entries = @($currentPath.Value -split ';' | Where-Object {
        $_ -notlike "*\install-check-$checkId\*"
    })
    $cleanPath = $entries -join ';'
    $environmentKey = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Environment', $true)
    try {
        if (-not $originalPath.Exists -and $cleanPath -eq '') { $environmentKey.DeleteValue('Path', $false) }
        else { $environmentKey.SetValue('Path', $cleanPath, $currentPath.Kind) }
    } finally { $environmentKey.Dispose() }
    if (-not ('InstallerSmokeEnvironment' -as [type])) {
        Add-Type 'using System; using System.Runtime.InteropServices; public static class InstallerSmokeEnvironment { [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr SendMessageTimeout(IntPtr window, uint message, UIntPtr wParam, string lParam, uint flags, uint timeout, out UIntPtr result); }'
    }
    $broadcastResult = [UIntPtr]::Zero
    [void][InstallerSmokeEnvironment]::SendMessageTimeout([IntPtr]0xffff, 0x1a, [UIntPtr]::Zero, 'Environment', 2, 1000, [ref]$broadcastResult)
}
