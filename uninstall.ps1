[CmdletBinding()]
param(
    [switch]$RemoveUserData,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'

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

function Get-StartupCommandExecutable {
    param([string]$CommandLine)

    if ([string]::IsNullOrWhiteSpace($CommandLine)) {
        return $null
    }

    $trimmed = $CommandLine.Trim()
    if ($trimmed.StartsWith('"')) {
        $endQuote = $trimmed.IndexOf('"', 1)
        if ($endQuote -gt 1) {
            return $trimmed.Substring(1, $endQuote - 1)
        }

        return $null
    }

    return ($trimmed -split '\s+', 2)[0]
}

function Stop-InstalledNightTray {
    param([Parameter(Mandatory = $true)][string]$ExpectedExePath)

    $canonicalExpected = Get-CanonicalPath $ExpectedExePath
    $matching = @(
        Get-Process -Name 'NightTray' -ErrorAction SilentlyContinue | Where-Object {
            try {
                $procPath = $_.Path
                $procPath -and ([string]::Equals((Get-CanonicalPath $procPath), $canonicalExpected, [System.StringComparison]::OrdinalIgnoreCase))
            }
            catch {
                $false
            }
        }
    )

    if ($matching.Count -eq 0) {
        return
    }

    # Signal the single-instance exit event directly instead of launching any external executable.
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
        # Fallback below handles an unresponsive instance or missing named event.
    }

    $deadline = [DateTime]::UtcNow.AddMilliseconds(2500)
    while ([DateTime]::UtcNow -lt $deadline) {
        $alive = @($matching | Where-Object { -not $_.HasExited })
        if ($alive.Count -eq 0) {
            return
        }

        Start-Sleep -Milliseconds 100
    }

    foreach ($proc in $matching) {
        if (-not $proc.HasExited) {
            Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
        }
    }

    Start-Sleep -Milliseconds 300
}

function Remove-IfEmptyRelativeDirectory {
    param(
        [Parameter(Mandatory = $true)][string]$BaseDir,
        [Parameter(Mandatory = $true)][string]$RelativePath
    )

    if (Test-HasReparsePointInRelativePath -BaseDir $BaseDir -RelativePath $RelativePath) {
        return $false
    }

    $fullPath = Join-Path $BaseDir $RelativePath
    return Remove-IfEmptyDirectory -Path $fullPath
}

function Remove-IfEmptyDirectory {
    param([Parameter(Mandatory = $true)][string]$Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Container)) {
        return $true
    }

    if (Test-IsReparsePoint $Path) {
        return $false
    }

    $remaining = @(Get-ChildItem -LiteralPath $Path -Force -ErrorAction SilentlyContinue)
    if ($remaining.Count -gt 0) {
        return $false
    }

    try {
        Remove-Item -LiteralPath $Path -Force -ErrorAction Stop
        return $true
    }
    catch {
        return $false
    }
}

$installDir = Get-CanonicalPath $PSScriptRoot
$localExe = Join-Path $installDir 'NightTray.exe'
$uninstallKeyPath = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\NightTray'

$rootPath = [System.IO.Path]::GetPathRoot($installDir)
if ([string]::Equals($installDir, $rootPath, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Refusing to uninstall from a drive root: $installDir"
}

if (Test-IsReparsePoint $installDir) {
    throw "Refusing to uninstall from a symbolic link or junction: $installDir"
}

if (Test-Path -LiteralPath (Join-Path $installDir '.git')) {
    throw "Refusing to run uninstall.ps1 inside a Git repository: $installDir"
}

$registeredLocation = $null
if (Test-Path -LiteralPath $uninstallKeyPath) {
    try {
        $rawLocation = (Get-ItemProperty -LiteralPath $uninstallKeyPath -Name 'InstallLocation' -ErrorAction SilentlyContinue).InstallLocation
        if (-not [string]::IsNullOrWhiteSpace($rawLocation)) {
            $registeredLocation = Get-CanonicalPath $rawLocation
        }
    }
    catch {
        $registeredLocation = $null
    }
}

if ($null -ne $registeredLocation) {
    if (-not [string]::Equals($installDir, $registeredLocation, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to uninstall from '$installDir' because Night Tray is registered at '$registeredLocation'. Run the copy of uninstall.ps1 inside the installed folder."
    }
}
elseif (-not $Force) {
    throw "Refusing to uninstall from '$installDir' because no matching Night Tray installation registration was found. Pass -Force only if you are cleaning up a known Night Tray install folder."
}
elseif (-not (Test-Path -LiteralPath $localExe -PathType Leaf)) {
    throw "Refusing to uninstall from '$installDir' because NightTray.exe was not found there."
}

Stop-InstalledNightTray -ExpectedExePath $localExe

# Remove startup entry only when it explicitly points to this installed executable.
$runKeyPath = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
try {
    $runValue = (Get-ItemProperty -LiteralPath $runKeyPath -Name 'NightTray' -ErrorAction SilentlyContinue).NightTray
    $runExe = Get-StartupCommandExecutable $runValue
    if (-not [string]::IsNullOrWhiteSpace($runExe)) {
        $canonicalRunExe = Get-CanonicalPath $runExe
        if ([string]::Equals($canonicalRunExe, $localExe, [System.StringComparison]::OrdinalIgnoreCase)) {
            Remove-ItemProperty -LiteralPath $runKeyPath -Name 'NightTray' -ErrorAction SilentlyContinue
        }
    }
}
catch {
}

$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'Night Tray.lnk'
if (Test-Path -LiteralPath $shortcut -PathType Leaf) {
    Remove-Item -LiteralPath $shortcut -Force -ErrorAction SilentlyContinue
}

if (Test-Path -LiteralPath $uninstallKeyPath) {
    Remove-Item -LiteralPath $uninstallKeyPath -Recurse -Force -ErrorAction SilentlyContinue
}

if ($RemoveUserData) {
    $userDataDir = Join-Path $env:LOCALAPPDATA 'NightTray'
    if ((Test-Path -LiteralPath $userDataDir -PathType Container) -and -not (Test-IsReparsePoint $userDataDir)) {
        Remove-Item -LiteralPath $userDataDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}

# Explicitly remove only Night Tray's own installed files; never touch unexpected user files.
$ownedFiles = @(
    'NightTray.exe',
    'README.md',
    'LICENSE',
    'THIRD-PARTY-NOTICES.md',
    'docs\VERIFICATION.md',
    'docs\images\panel-on.png',
    'docs\images\panel-off.png'
)

foreach ($relativePath in $ownedFiles) {
    if (Test-HasReparsePointInRelativePath -BaseDir $installDir -RelativePath $relativePath) {
        continue
    }

    $fullPath = Join-Path $installDir $relativePath
    if (Test-Path -LiteralPath $fullPath -PathType Leaf) {
        Remove-Item -LiteralPath $fullPath -Force -ErrorAction SilentlyContinue
    }
}

# Remove this script last; PowerShell does not hold the running script file open.
$currentScript = Join-Path $installDir 'uninstall.ps1'
if ((Test-Path -LiteralPath $currentScript -PathType Leaf) -and -not (Test-IsReparsePoint $currentScript)) {
    Remove-Item -LiteralPath $currentScript -Force -ErrorAction SilentlyContinue
}

# Remove known directories only when completely empty and not traversing any reparse point.
[void](Remove-IfEmptyRelativeDirectory -BaseDir $installDir -RelativePath 'docs\images')
[void](Remove-IfEmptyRelativeDirectory -BaseDir $installDir -RelativePath 'docs')
$removedRoot = Remove-IfEmptyDirectory -Path $installDir

Write-Host 'Night Tray uninstalled. Your Windows Night light settings were left untouched.'
if (-not $removedRoot -and (Test-Path -LiteralPath $installDir -PathType Container)) {
    $leftover = @(Get-ChildItem -LiteralPath $installDir -Force -ErrorAction SilentlyContinue)
    if ($leftover.Count -gt 0) {
        Write-Host "Preserved unrelated or remaining files in $installDir."
    }
    else {
        Write-Host "If the empty installation folder could not remove itself while in use, delete it manually:"
        Write-Host "  $installDir"
    }
}
