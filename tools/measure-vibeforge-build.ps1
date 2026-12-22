[CmdletBinding()]
param(
    [ValidateRange(1,5)][int]$Runs = 2,
    [switch]$FocusedLocalization,
    [switch]$BinaryLog
)

$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw 'Windows and the .NET 10 SDK are required.' }
if (Get-Process -Name VibeForge,PadForge -ErrorAction SilentlyContinue) {
    throw 'Exit VibeForge completely, including its tray process, before building.'
}
$repo = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repo 'PadForge.App\PadForge.App.csproj'
$stamp = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmssfff')
$folder = Join-Path $repo "publish_output\validation\build-$stamp-$([Guid]::NewGuid().ToString('N').Substring(0,8))"
New-Item -ItemType Directory -Path $folder | Out-Null
$localeMode = $FocusedLocalization.IsPresent.ToString().ToLowerInvariant()
$rows = @()
for ($i = 1; $i -le $Runs; $i++) {
    $buildArgs = @('build', $project, '-c', 'Release', "-p:VibeForgeFocusedLocales=$localeMode")
    if ($i -gt 1) { $buildArgs += '--no-restore' }
    if ($BinaryLog) {
        $binlog = Join-Path $folder "build-$i.binlog"
        $buildArgs += "-bl:$binlog"
    }
    Write-Host "Build $i/$Runs (focused localization: $localeMode). Existing caches are retained."
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    & dotnet @buildArgs
    $code = $LASTEXITCODE
    $clock.Stop()
    $rows += [pscustomobject]@{
        Run = $i
        Mode = if ($FocusedLocalization) { 'Focused' } else { 'Full' }
        RestoreRequested = ($i -eq 1)
        Seconds = [Math]::Round($clock.Elapsed.TotalSeconds, 3)
        ExitCode = $code
    }
    $rows | Export-Csv -LiteralPath (Join-Path $folder 'build-times.csv') -NoTypeInformation -Encoding UTF8
    if ($code -ne 0) { throw "Build $i failed ($code); results: $folder" }
}
$rows | Format-Table -AutoSize
Write-Host "Build timing results: $folder"
Write-Host 'Run 1 may include restore and compilation; later runs reuse caches. These are incremental, not controlled clean-build comparisons.'
