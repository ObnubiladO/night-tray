[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [string]$Runtime = 'win-x64',
    [string]$RuntimeFrameworkVersion = '',
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

$project = Join-Path $root 'src\NightTray\NightTray.csproj'
$version = '1.1.1'
try {
    [xml]$csprojXml = Get-Content -LiteralPath $project -Raw
    $csprojVersion = $csprojXml.Project.PropertyGroup.Version | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -First 1
    if (-not [string]::IsNullOrWhiteSpace($csprojVersion)) {
        $version = $csprojVersion.Trim()
    }
}
catch {
}

# Clear prior publish output and same-version archive up front so a failed test or publish
# never leaves a stale release artifact behind.
$output = Join-Path $root 'dist\publish'
$zip = Join-Path $root ("dist\NightTray-v$version-$Runtime.zip")
if (Test-Path -LiteralPath $output) {
    Remove-Item -LiteralPath $output -Recurse -Force
}

if (Test-Path -LiteralPath $zip) {
    Remove-Item -LiteralPath $zip -Force
}

$requiredPackageFiles = @(
    'README.md',
    'LICENSE',
    'THIRD-PARTY-NOTICES.md',
    'docs\VERIFICATION.md',
    'docs\images\panel-on.png',
    'docs\images\panel-off.png'
)

foreach ($relativeFile in $requiredPackageFiles) {
    $fullSource = Join-Path $root $relativeFile
    if (-not (Test-Path -LiteralPath $fullSource -PathType Leaf)) {
        throw "Missing required release file: $fullSource"
    }
}

if (-not $SkipTests) {
    Write-Host 'Running tests...'
    dotnet run --project (Join-Path $root 'tests\NightTray.Tests\NightTray.Tests.csproj') -c $Configuration
    if ($LASTEXITCODE -ne 0) {
        throw "Tests failed (exit code $LASTEXITCODE)."
    }
}

$restoreArgs = @(
    'restore', $project,
    '-r', $Runtime,
    '-p:SelfContained=true',
    '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:EnableCompressionInSingleFile=true'
)

$publishArgs = @(
    'publish', $project,
    '-c', $Configuration,
    '-r', $Runtime,
    '--self-contained', 'true',
    '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:EnableCompressionInSingleFile=true',
    '--no-restore',
    '-o', $output
)

if (-not [string]::IsNullOrWhiteSpace($RuntimeFrameworkVersion)) {
    $restoreArgs += "-p:RuntimeFrameworkVersion=$RuntimeFrameworkVersion"
    $publishArgs += "-p:RuntimeFrameworkVersion=$RuntimeFrameworkVersion"
}

Write-Host 'Restoring self-contained publish assets...'
& dotnet @restoreArgs
if ($LASTEXITCODE -ne 0) {
    throw "Restore failed (exit code $LASTEXITCODE)."
}

Write-Host 'Publishing single-file NightTray.exe...'
& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) {
    throw "Publish failed (exit code $LASTEXITCODE)."
}

$exe = Join-Path $output 'NightTray.exe'
$exeItem = Get-Item -LiteralPath $exe
$sizeMb = [Math]::Round($exeItem.Length / 1MB, 1)
$exeHash = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash
$exeVersion = $exeItem.VersionInfo.ProductVersion
$normalizedExeVersion = ($exeVersion -split '\+')[0].Trim()
if (-not [string]::Equals($normalizedExeVersion, $version, [System.StringComparison]::Ordinal)) {
    throw "Published executable version '$normalizedExeVersion' did not match expected release version '$version'."
}
Write-Host "Published $exe ($sizeMb MB, version $exeVersion)"
Write-Host "  SHA-256: $exeHash"

# Build a genuinely portable archive (executable + documentation + notices only; no install/uninstall scripts).
$zipStaging = Join-Path $root 'dist\zip-staging'
if (Test-Path -LiteralPath $zipStaging) {
    Remove-Item -LiteralPath $zipStaging -Recurse -Force
}

New-Item -ItemType Directory -Path $zipStaging -Force | Out-Null
try {
    Copy-Item -LiteralPath $exe -Destination $zipStaging
    foreach ($relativeFile in $requiredPackageFiles) {
        $sourceFile = Join-Path $root $relativeFile
        $targetFile = Join-Path $zipStaging $relativeFile
        New-Item -ItemType Directory -Path (Split-Path -Parent $targetFile) -Force | Out-Null
        Copy-Item -LiteralPath $sourceFile -Destination $targetFile -Force
    }

    Compress-Archive -Path (Join-Path $zipStaging '*') -DestinationPath $zip -Force
}
finally {
    if (Test-Path -LiteralPath $zipStaging) {
        Remove-Item -LiteralPath $zipStaging -Recurse -Force
    }
}

$expectedEntries = @(
    (@('NightTray.exe') + $requiredPackageFiles) |
        ForEach-Object { $_.Replace('\', '/') } |
        Sort-Object
)

Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [System.IO.Compression.ZipFile]::OpenRead($zip)
try {
    $actualEntries = @(
        $archive.Entries |
            Where-Object { -not $_.FullName.EndsWith('/') } |
            ForEach-Object { $_.FullName.Replace('\', '/') } |
            Sort-Object
    )

    if ((Compare-Object -ReferenceObject $expectedEntries -DifferenceObject $actualEntries -CaseSensitive)) {
        throw "Portable archive contents did not match expected manifest. Expected: $($expectedEntries -join ', '). Actual: $($actualEntries -join ', ')."
    }

    $zipItem = Get-Item -LiteralPath $zip
    $zipMb = [Math]::Round($zipItem.Length / 1MB, 1)
    $zipHash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
    Write-Host "Portable archive: $zip ($zipMb MB)"
    Write-Host "  SHA-256: $zipHash"
    Write-Host 'Archive contents:'
    foreach ($entry in ($archive.Entries | Where-Object { -not $_.FullName.EndsWith('/') } | Sort-Object FullName)) {
        Write-Host ("  {0} ({1} bytes)" -f $entry.FullName.Replace('\', '/'), $entry.Length)
    }
}
finally {
    $archive.Dispose()
}
