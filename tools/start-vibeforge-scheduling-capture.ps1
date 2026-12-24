[CmdletBinding()]
param(
    [ValidateSet('Default','Games')]
    [string]$Mode = 'Default',
    [ValidateRange(5,60)]
    [int]$Seconds = 30,
    [string]$Executable = ''
)
$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw 'Windows is required.' }
if (Get-Process -Name VibeForge,PadForge -ErrorAction SilentlyContinue) {
    throw 'Close VibeForge including its tray process before starting a scheduling capture.'
}
$root = Split-Path -Parent $PSScriptRoot
if (-not $Executable) {
    $Executable = Join-Path $root 'PadForge.App\bin\Release\net10.0-windows10.0.26100.0\win-x64\PadForge.exe'
}
$exe = Get-Item -LiteralPath $Executable -ErrorAction Stop
$directory = Join-Path $root ('publish_output\latency\scheduling-' + $Mode.ToLowerInvariant() + '-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff'))
New-Item -ItemType Directory -Path $directory -Force | Out-Null
$names = @('VIBEFORGE_POLL_MMCSS','VIBEFORGE_LATENCY_CAPTURE_DIR','VIBEFORGE_LATENCY_CAPTURE_SECONDS')
$old = @{}
foreach ($name in $names) { $old[$name] = [Environment]::GetEnvironmentVariable($name, 'Process') }
try {
    [Environment]::SetEnvironmentVariable('VIBEFORGE_POLL_MMCSS', $(if ($Mode -eq 'Games') { 'games' } else { $null }), 'Process')
    [Environment]::SetEnvironmentVariable('VIBEFORGE_LATENCY_CAPTURE_DIR', $directory, 'Process')
    [Environment]::SetEnvironmentVariable('VIBEFORGE_LATENCY_CAPTURE_SECONDS', [string]$Seconds, 'Process')
    Start-Process -FilePath $exe.FullName -WorkingDirectory $exe.DirectoryName
} finally {
    foreach ($name in $names) { [Environment]::SetEnvironmentVariable($name, $old[$name], 'Process') }
}
Write-Host "Scheduling experiment: $Mode. Start Vibing, use the same controller/profile/rate and workload for at least $($Seconds + 8) seconds."
Write-Host "Report folder: $directory"
Write-Host 'Compare repeated runs in both modes. Keep the existing default unless tail latency and game performance improve.'
