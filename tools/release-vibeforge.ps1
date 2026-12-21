[CmdletBinding()]
param(
    [ValidateSet('win-x64', 'win-arm64')]
    [string]$Runtime = 'win-x64'
)

$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') {
    throw 'VibeForge release validation requires Windows and the .NET 10 SDK.'
}
$validate = Join-Path $PSScriptRoot 'validate-vibeforge.ps1'
$package = Join-Path $PSScriptRoot 'package-vibeforge.ps1'

# Run the complete targeted suite against current sources before publishing.
# The validator throws on any failed/missing test or incomplete benchmark.
Write-Host 'DEV032: validating the release candidate (including benchmarks).'
& $validate

Write-Host "DEV032: validation passed; publishing $Runtime."
& $package -Runtime $Runtime
