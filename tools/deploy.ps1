[CmdletBinding()]
param(
    [ValidateSet('win-x64', 'win-arm64')]
    [string]$Runtime = 'win-x64'
)

# The fork ships as a portable package. This intentionally does not write
# to C:\PadForge, terminate an engine, or change any driver registrations.
& (Join-Path $PSScriptRoot 'package-vibeforge.ps1') -Runtime $Runtime
