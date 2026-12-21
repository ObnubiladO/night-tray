[CmdletBinding()]
param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\NightTray'),
    [switch]$NoStartup,
    [switch]$EnableStartup,
    [switch]$NoLaunch
)

$ErrorActionPreference = 'Stop'

if ($NoStartup -and $EnableStartup) {
    throw 'Cannot specify both -NoStartup and -EnableStartup.'
}

function Get-CanonicalPath {
    param([Parameter(Mandatory = $true)][string]$Path)

    if ([string]::IsNullOrWhiteSpace($Path)) {
        throw 'Path cannot be empty.'
    }

    $providerPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
    $full = [System.IO.Path]::GetFullPath($providerPath)
    $rootPath = [System.IO.Path]::GetPathRoot($full)
    if ([string]::Equals($full, $rootPath, [System.StringComparison]::OrdinalIgnoreCase)) {
        return $full
    }

    return $full.TrimEnd('\', '/')
}

function Test-IsReparsePoint {
    param([Parameter(Mandatory = $true)][string]$Path)
    if (-not (Test-Path -LiteralPath $Path)) {
        return $false
    }

    $item = Get-Item -LiteralPath $Path -Force
    return (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0)
}

function Test-HasReparsePointInRelativePath {
    param(
        [Parameter(Mandatory = $true)][string]$BaseDir,
        [Parameter(Mandatory = $true)][string]$RelativePath
    )

    $current = $BaseDir
    foreach ($segment in ($RelativePath -split '[\\/]+')) {
        if ([string]::IsNullOrWhiteSpace($segment)) {
            continue
        }

        $current = Join-Path $current $segment
        if (Test-IsReparsePoint $current) {
            return $true
        }
    }

    return $false
}

function Assert-SafeInstallDirectory {
    param([Parameter(Mandatory = $true)][string]$Path)

    $canonical = Get-CanonicalPath $Path
    $rootPath = [System.IO.Path]::GetPathRoot($canonical)
    if ([string]::Equals($canonical, $rootPath, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to install directly to a drive root: $canonical"
    }

    $blockedCandidates = @(
        $env:USERPROFILE,
        [Environment]::GetFolderPath('MyDocuments'),
        [Environment]::GetFolderPath('DesktopDirectory'),
        (Join-Path $env:USERPROFILE 'Documents'),
        (Join-Path $env:USERPROFILE 'Downloads'),
        (Join-Path $env:USERPROFILE 'Desktop'),
        $env:LOCALAPPDATA,
        (Join-Path $env:LOCALAPPDATA 'Programs'),
        $env:APPDATA,
        $env:ProgramFiles,
        ${env:ProgramFiles(x86)},
        $env:CommonProgramFiles,
        $env:TEMP,
        $env:WINDIR
    )

    $blocked = @(
        $blockedCandidates |
            Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
            ForEach-Object { Get-CanonicalPath $_ } |
            Select-Object -Unique
    )

    foreach ($dir in $blocked) {
        if ([string]::Equals($canonical, $dir, [System.StringComparison]::OrdinalIgnoreCase)) {
            throw "Refusing to install directly into a shared system/user folder: $canonical. Use a dedicated subfolder such as '$canonical\NightTray'."
        }
    }

    if (Test-IsReparsePoint $canonical) {
        throw "Refusing to install into a symbolic link or junction: $canonical"
    }

    if (Test-Path -LiteralPath (Join-Path $canonical '.git')) {
        throw "Refusing to install into a Git repository: $canonical"
    }

    return $canonical
}

function Assert-SafeInstallDestinations {
    param(
        [Parameter(Mandatory = $true)][string]$BaseDir,
        [Parameter(Mandatory = $true)][string[]]$RelativeDestinations,
        [Parameter(Mandatory = $true)][bool]$IsUpgradeIntoTarget
    )

    foreach ($relativePath in $RelativeDestinations) {
        if (Test-HasReparsePointInRelativePath -BaseDir $BaseDir -RelativePath $relativePath) {
            throw "Refusing to write through a symbolic link or junction: $(Join-Path $BaseDir $relativePath)"
        }

        if (-not $IsUpgradeIntoTarget) {
            $destPath = Join-Path $BaseDir $relativePath
            if (Test-Path -LiteralPath $destPath) {
                throw "Refusing fresh installation into '$BaseDir' because '$relativePath' already exists there. Choose an empty or dedicated subfolder."
            }
        }
    }
}

function Stop-VerifiedNightTrayInstances {
    param([Parameter(Mandatory = $true)][string[]]$ExpectedExePaths)

    $canonicalTargets = @(
        $ExpectedExePaths |
            Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
            ForEach-Object { Get-CanonicalPath $_ } |
            Select-Object -Unique
    )

    if ($canonicalTargets.Count -eq 0) {
        return
    }

    $matching = @(
        Get-Process -Name 'NightTray' -ErrorAction SilentlyContinue | Where-Object {
            try {
                $procPath = $_.Path
                if (-not $procPath) {
                    return $false
                }

                $canonicalProc = Get-CanonicalPath $procPath
                foreach ($target in $canonicalTargets) {
                    if ([string]::Equals($canonicalProc, $target, [System.StringComparison]::OrdinalIgnoreCase)) {
                        return $true
                    }
                }

                $false
            }
            catch {
                $false
            }
        }
    )

    if ($matching.Count -eq 0) {
        return
    }

    Write-Host 'Asking the running installed Night Tray instance to exit...'
    try {
        $exitEvent = [System.Threading.EventWaitHandle]::OpenExisting('Local\NightTray.Exit')
        try {
            [void]$exitEvent.Set()
        }
        finally {
            $exitEvent.Dispose()
        }
    }
    catch {
        # Fallback below handles an unresponsive instance.
    }

    $deadline = [DateTime]::UtcNow.AddMilliseconds(2500)
    while ([DateTime]::UtcNow -lt $deadline) {
        $alive = @($matching | Where-Object { -not $_.HasExited })
        if ($alive.Count -eq 0) {
            return
        }

        Start-Sleep -Milliseconds 100
    }

    $stillAlive = @($matching | Where-Object { -not $_.HasExited })
    if ($stillAlive.Count -gt 0) {
        Write-Host 'The running installed instance did not exit in time; stopping it...'
        foreach ($proc in $stillAlive) {
            Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
        }

        Start-Sleep -Milliseconds 500
    }
}

function Invoke-ShellIconRefresh {
    param([string[]]$Paths)

    try {
        if (-not ('NightTrayShellNotify' -as [type])) {
            Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class NightTrayShellNotify
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern void SHChangeNotify(int wEventId, uint uFlags, string dwItem1, string dwItem2);

    [DllImport("shell32.dll")]
    public static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);
}
'@ -ErrorAction Stop
        }

        # SHCNE_UPDATEITEM (0x00002000) | SHCNF_PATHW (0x0005)
        foreach ($path in $Paths) {
            if (-not [string]::IsNullOrWhiteSpace($path) -and (Test-Path -LiteralPath $path)) {
                [NightTrayShellNotify]::SHChangeNotify(0x00002000, 0x0005, $path, $null)
            }
        }

        # SHCNE_ASSOCCHANGED (0x08000000) | SHCNF_IDLIST (0x0000)
        [NightTrayShellNotify]::SHChangeNotify(0x08000000, 0x0000, [IntPtr]::Zero, [IntPtr]::Zero)
    }
    catch {
        # Best-effort shell icon cache notification; never fail installation if restricted.
    }
}

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$distExe = Join-Path $root 'dist\publish\NightTray.exe'
$localExe = Join-Path $root 'NightTray.exe'
if (Test-Path -LiteralPath $distExe -PathType Leaf) {
    $sourceExe = $distExe
}
elseif (Test-Path -LiteralPath $localExe -PathType Leaf) {
    $sourceExe = $localExe
}
else {
    throw "Missing $distExe. Run .\publish.ps1 first."
}

$sourceUninstaller = Join-Path $root 'uninstall.ps1'
if (-not (Test-Path -LiteralPath $sourceUninstaller -PathType Leaf)) {
    throw "Missing $sourceUninstaller. Run install.ps1 from the Night Tray source directory."
}

$InstallDir = Assert-SafeInstallDirectory $InstallDir
$targetExe = Join-Path $InstallDir 'NightTray.exe'
$uninstallKeyPath = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\NightTray'

$previousInstallLocation = $null
if (Test-Path -LiteralPath $uninstallKeyPath) {
    try {
        $rawPrevious = (Get-ItemProperty -LiteralPath $uninstallKeyPath -Name 'InstallLocation' -ErrorAction SilentlyContinue).InstallLocation
        if (-not [string]::IsNullOrWhiteSpace($rawPrevious)) {
            $previousInstallLocation = Get-CanonicalPath $rawPrevious
        }
    }
    catch {
        $previousInstallLocation = $null
    }
}

$isExistingRegistration = $null -ne $previousInstallLocation
# Only treat $InstallDir as an in-place upgrade target when it matches the registered installation.
# An unregistered directory containing a NightTray.exe plus unrelated files must still fail fresh-install preflight.
$isUpgradeIntoTarget = $isExistingRegistration -and [string]::Equals($InstallDir, $previousInstallLocation, [System.StringComparison]::OrdinalIgnoreCase)
$isUpgrade = $isExistingRegistration

$ownedRelativePaths = @(
    'NightTray.exe',
    'uninstall.ps1',
    'README.md',
    'LICENSE',
    'THIRD-PARTY-NOTICES.md',
    'docs\VERIFICATION.md',
    'docs\images\panel-on.png',
    'docs\images\panel-off.png'
)

$filesToInstall = @(
    @{ Source = $sourceExe; Relative = 'NightTray.exe' },
    @{ Source = $sourceUninstaller; Relative = 'uninstall.ps1' }
)

foreach ($relativeFile in @(
    'README.md',
    'LICENSE',
    'THIRD-PARTY-NOTICES.md',
    'docs\VERIFICATION.md',
    'docs\images\panel-on.png',
    'docs\images\panel-off.png'
)) {
    $sourcePath = Join-Path $root $relativeFile
    if (Test-Path -LiteralPath $sourcePath -PathType Leaf) {
        $filesToInstall += @{ Source = $sourcePath; Relative = $relativeFile }
    }
}

# Preflight every path uninstall.ps1 considers owned so an unrelated pre-existing file can never be claimed later.
Assert-SafeInstallDestinations `
    -BaseDir $InstallDir `
    -RelativeDestinations $ownedRelativePaths `
    -IsUpgradeIntoTarget $isUpgradeIntoTarget

$exePathsToStop = @($targetExe)
if ($null -ne $previousInstallLocation) {
    $exePathsToStop += (Join-Path $previousInstallLocation 'NightTray.exe')
}
Stop-VerifiedNightTrayInstances -ExpectedExePaths $exePathsToStop

New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
foreach ($entry in $filesToInstall) {
    $destPath = Join-Path $InstallDir $entry.Relative
    $destParent = Split-Path -Parent $destPath
    New-Item -ItemType Directory -Path $destParent -Force | Out-Null
    Copy-Item -LiteralPath $entry.Source -Destination $destPath -Force
}

# Start Menu shortcut.
$programsFolder = [Environment]::GetFolderPath('Programs')
$shortcutPath = Join-Path $programsFolder 'Night Tray.lnk'
$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut($shortcutPath)
$shortcut.TargetPath = $targetExe
$shortcut.WorkingDirectory = $InstallDir
$shortcut.IconLocation = "$targetExe,0"
$shortcut.Description = 'Control Windows Night light from the system tray'
$shortcut.Save()

Invoke-ShellIconRefresh -Paths @($targetExe, $shortcutPath)

# Per-user startup entry: enabled on fresh installs (unless -NoStartup); preserved on upgrades unless overridden.
$runKeyPath = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if (-not (Test-Path -LiteralPath $runKeyPath)) {
    New-Item -Path $runKeyPath -Force | Out-Null
}

$existingRunValue = $null
try {
    $existingRunValue = (Get-ItemProperty -LiteralPath $runKeyPath -Name 'NightTray' -ErrorAction SilentlyContinue).NightTray
}
catch {
    $existingRunValue = $null
}

$hasExistingStartup = -not [string]::IsNullOrWhiteSpace($existingRunValue)
$startupEnabled = $false
$startupPreservedDisabled = $false

if ($NoStartup) {
    Remove-ItemProperty -LiteralPath $runKeyPath -Name 'NightTray' -ErrorAction SilentlyContinue
    $startupEnabled = $false
}
elseif ($EnableStartup -or (-not $isUpgrade) -or $hasExistingStartup) {
    Set-ItemProperty -LiteralPath $runKeyPath -Name 'NightTray' -Value ('"' + $targetExe + '" --startup') -Type String
    $startupEnabled = $true
}
else {
    $startupEnabled = $false
    $startupPreservedDisabled = $true
}

# Apps & Features entry.
$displayVersion = '1.1.1'
try {
    $versionInfo = (Get-Item -LiteralPath $targetExe).VersionInfo.ProductVersion
    if (-not [string]::IsNullOrWhiteSpace($versionInfo)) {
        $displayVersion = ($versionInfo -split '\+')[0]
    }
}
catch {
}

New-Item -Path $uninstallKeyPath -Force | Out-Null
$uninstaller = Join-Path $InstallDir 'uninstall.ps1'
Set-ItemProperty -LiteralPath $uninstallKeyPath -Name 'DisplayName' -Value 'Night Tray'
Set-ItemProperty -LiteralPath $uninstallKeyPath -Name 'DisplayVersion' -Value $displayVersion
Set-ItemProperty -LiteralPath $uninstallKeyPath -Name 'Publisher' -Value 'Night Tray'
Set-ItemProperty -LiteralPath $uninstallKeyPath -Name 'InstallLocation' -Value $InstallDir
Set-ItemProperty -LiteralPath $uninstallKeyPath -Name 'DisplayIcon' -Value "$targetExe,0"
Set-ItemProperty -LiteralPath $uninstallKeyPath -Name 'UninstallString' -Value ('powershell.exe -NoProfile -ExecutionPolicy Bypass -File "' + $uninstaller + '"')
Set-ItemProperty -LiteralPath $uninstallKeyPath -Name 'NoModify' -Value 1 -Type DWord
Set-ItemProperty -LiteralPath $uninstallKeyPath -Name 'NoRepair' -Value 1 -Type DWord
try {
    $sizeKb = [int]((Get-Item -LiteralPath $targetExe).Length / 1KB)
    Set-ItemProperty -LiteralPath $uninstallKeyPath -Name 'EstimatedSize' -Value $sizeKb -Type DWord
}
catch {
}

if (-not $NoLaunch) {
    Start-Process -FilePath $targetExe
}

Write-Host ''
Write-Host "Night Tray installed to $InstallDir"
Write-Host "Start Menu shortcut: $shortcutPath"
if ($startupEnabled) {
    Write-Host 'Start with Windows: enabled (toggle it from the tray icon menu)'
}
elseif ($startupPreservedDisabled) {
    Write-Host 'Start with Windows: disabled (preserved existing preference; pass -EnableStartup or toggle from the tray menu to enable)'
}
else {
    Write-Host 'Start with Windows: disabled'
}

if (-not $NoLaunch) {
    Write-Host ''
    Write-Host 'Night Tray is running. If its lamp icon is not visible next to the clock, open the'
    Write-Host 'hidden-icons (^) menu and drag it onto the taskbar, or enable it under'
    Write-Host 'Settings > Personalization > Taskbar > Other system tray icons.'
}
