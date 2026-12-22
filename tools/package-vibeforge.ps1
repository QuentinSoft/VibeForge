[CmdletBinding()]
param(
    [ValidateSet('win-x64', 'win-arm64')]
    [string]$Runtime = 'win-x64',
    [switch]$FocusedLocalization,
    [switch]$OptimalZipCompression
)

$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw 'VibeForge packaging requires Windows.' }
if (Get-Process -Name VibeForge,PadForge -ErrorAction SilentlyContinue) {
    throw 'Exit VibeForge completely, including its tray process, before publishing.'
}
$localeProperty = '-p:VibeForgeFocusedLocales=' + $FocusedLocalization.IsPresent.ToString().ToLowerInvariant()
$totalClock = [System.Diagnostics.Stopwatch]::StartNew()
$repo = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repo 'PadForge.App\PadForge.App.csproj'
$output = Join-Path $repo 'publish_output'
$stage = Join-Path ([System.IO.Path]::GetTempPath()) ('VibeForge-publish-' + [Guid]::NewGuid().ToString('N'))
$publish = Join-Path $stage 'publish'
$archive = $null
$archiveOwned = $false
$checksumPath = $null
$checksumOwned = $false

# Refuse to label a package for an architecture different from its launcher.
# The PE machine value is read without launching the application or drivers.
function Assert-LauncherArchitecture {
    param([string]$Path, [string]$ExpectedRuntime)
    $stream = [System.IO.File]::OpenRead($Path)
    try {
        $reader = [System.IO.BinaryReader]::new($stream)
        try {
            if ($stream.Length -lt 64 -or $reader.ReadUInt16() -ne 0x5A4D) {
                throw 'Published launcher is not a valid Windows executable.'
            }
            $stream.Position = 0x3C
            $peOffset = $reader.ReadInt32()
            if ($peOffset -lt 64 -or [long]$peOffset + 6 -gt $stream.Length) {
                throw 'Published launcher has an invalid PE header.'
            }
            $stream.Position = $peOffset
            if ($reader.ReadUInt32() -ne 0x00004550) { throw 'Invalid PE signature.' }
            $machine = [int]$reader.ReadUInt16()
            $expected = if ($ExpectedRuntime -eq 'win-arm64') { 0xAA64 } else { 0x8664 }
            if ($machine -ne $expected) {
                throw ('Published launcher architecture mismatch: expected {0}, PE machine 0x{1:X4}.' -f $ExpectedRuntime, $machine)
            }
        }
        finally { $reader.Dispose() }
    }
    finally { $stream.Dispose() }
}

function Get-ZipEntryHash {
    param($Entry)
    $stream = $Entry.Open()
    try { (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
    finally { $stream.Dispose() }
}

try {
    New-Item -ItemType Directory -Path $publish -Force | Out-Null
    # Keep the existing assembly name so WPF pack URIs, native drivers,
    # serializers and the development/test projects stay compatible.
    $publishClock = [System.Diagnostics.Stopwatch]::StartNew()
    & dotnet publish $project -c Release -r $Runtime -o $publish $localeProperty
    $publishClock.Stop()
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)." }

    $source = Join-Path $publish 'PadForge.exe'
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
        throw 'Publish did not produce PadForge.exe.'
    }

    # Rename only the bundled launcher, not the managed assembly or any
    # native file. Keep all other publish output beside it.
    Assert-LauncherArchitecture -Path $source -ExpectedRuntime $Runtime
    Rename-Item -LiteralPath $source -NewName 'VibeForge.exe'
    Copy-Item -LiteralPath (Join-Path $repo 'LICENSE') -Destination (Join-Path $publish 'LICENSE.txt')
    # Optional, read-only Windows controller-report diagnostics; no extra binaries.
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'inspect-vibeforge-xinput.ps1') -Destination (Join-Path $publish 'inspect-vibeforge-xinput.ps1')

    New-Item -ItemType Directory -Path $output -Force | Out-Null
    $stamp = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmssfff')
    $suffix = [Guid]::NewGuid().ToString("N").Substring(0, 8)
    $archive = Join-Path $output "VibeForge-$Runtime-$stamp-$suffix.zip"
    if (Test-Path -LiteralPath $archive) { throw "Output already exists: $archive" }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archiveOwned = $true
    # The executable bundle already uses compression. Default to the fast
    # outer ZIP pass; retain an explicit size-first option for comparison.
    $compression = if ($OptimalZipCompression) {
        [System.IO.Compression.CompressionLevel]::Optimal
    } else {
        [System.IO.Compression.CompressionLevel]::Fastest
    }
    $zipClock = [System.Diagnostics.Stopwatch]::StartNew()
    [System.IO.Compression.ZipFile]::CreateFromDirectory($publish, $archive, $compression, $false)
    $zipClock.Stop()
    $verifyClock = [System.Diagnostics.Stopwatch]::StartNew()
    $zip = [System.IO.Compression.ZipFile]::OpenRead($archive)
    try {
        $launcher = $zip.GetEntry('VibeForge.exe')
        $license = $zip.GetEntry('LICENSE.txt')
        if ($null -eq $launcher -or $null -eq $license -or $null -ne $zip.GetEntry('PadForge.exe')) {
            throw 'Package validation failed: missing launcher or license, or unexpected upstream launcher.'
        }
        foreach ($file in @('VibeForge.exe', 'LICENSE.txt', 'inspect-vibeforge-xinput.ps1')) {
            $entry = $zip.GetEntry($file)
            if ($null -eq $entry) { throw "Package validation failed: missing $file." }
            $staged = Join-Path $publish $file
            if ($entry.Length -le 0 -or $entry.Length -ne (Get-Item -LiteralPath $staged).Length -or
                (Get-ZipEntryHash $entry) -ne (Get-FileHash -LiteralPath $staged -Algorithm SHA256).Hash) {
                throw "Package validation failed: $file did not match the published bytes."
            }
        }
    }
    finally {
        $zip.Dispose()
    }

    $checksumPath = "$archive.sha256"
    if (Test-Path -LiteralPath $checksumPath) { throw "Output already exists: $checksumPath" }
    $checksumOwned = $true
    $checksum = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
    "$checksum  $([System.IO.Path]::GetFileName($archive))" | Set-Content -LiteralPath $checksumPath -Encoding Ascii
    Write-Host "Portable release: $archive"
    $verifyClock.Stop()
    $totalClock.Stop()
    Write-Host "SHA-256: $checksumPath"
    Write-Host ('Publish: {0:F2} s; ZIP ({1}): {2:F2} s; validation/hash: {3:F2} s; total: {4:F2} s' -f
        $publishClock.Elapsed.TotalSeconds, $compression, $zipClock.Elapsed.TotalSeconds,
        $verifyClock.Elapsed.TotalSeconds, $totalClock.Elapsed.TotalSeconds)
    Write-Host ('Package: {0:F2} MiB ({1} bytes); focused localization: {2}' -f
        ((Get-Item -LiteralPath $archive).Length / 1MB), (Get-Item -LiteralPath $archive).Length, $FocusedLocalization.IsPresent)
}
catch {
    # Never leave a partial package or checksum that could be mistaken for a release.
    if ($checksumOwned -and (Test-Path -LiteralPath $checksumPath)) {
        Remove-Item -LiteralPath $checksumPath -Force
    }
    if ($archiveOwned -and (Test-Path -LiteralPath $archive)) {
        Remove-Item -LiteralPath $archive -Force
    }
    throw
}
finally {
    if (Test-Path -LiteralPath $stage) {
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
}
