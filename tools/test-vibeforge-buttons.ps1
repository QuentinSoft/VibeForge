[CmdletBinding(DefaultParameterSetName='Capture')]
param(
    [Parameter(ParameterSetName='List', Mandatory=$true)]
    [switch]$List,
    [Parameter(ParameterSetName='SelfTest', Mandatory=$true)]
    [switch]$SelfTest,
    [Parameter(ParameterSetName='Capture')]
    [ValidateRange(0,3)][int]$VirtualSlot = 0,
    [Parameter(ParameterSetName='Capture')]
    [ValidateRange(0,255)][int]$Sony = 0,
    [Parameter(ParameterSetName='Capture')]
    [ValidateRange(0,3)][int]$PhysicalSlot,
    [Parameter(ParameterSetName='Capture')]
    [ValidateRange(5,120)][int]$Seconds = 30,
    [Parameter(ParameterSetName='Capture')]
    [ValidateRange(5,100)][int]$MatchWindowMs = 35,
    [Parameter(ParameterSetName='Capture')]
    [Parameter(ParameterSetName='List')]
    [switch]$CopyReport
)

$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT' -and -not $SelfTest) {
    throw 'Live capture requires Windows.'
}
if ($PSBoundParameters.ContainsKey('Sony') -and $PSBoundParameters.ContainsKey('PhysicalSlot')) {
    throw 'Choose either a USB Sony index or a physical XInput slot.'
}
$project = Join-Path $PSScriptRoot 'VibeForgeButtonProbe\VibeForgeButtonProbe.csproj'
if (-not (Test-Path -LiteralPath $project)) {
    throw "Missing probe project: $project. Extract the complete ZIP into the VibeForge root."
}
$command = @('run', '--project', $project, '-c', 'Release', '--')
if ($List) {
    $command += '--list'
} elseif ($SelfTest) {
    $command += '--self-test'
} else {
    $repo = Split-Path -Parent $PSScriptRoot
    $stamp = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmssfff')
    $suffix = [Guid]::NewGuid().ToString('N').Substring(0,8)
    $output = Join-Path $repo "publish_output\button_reliability\$stamp-$suffix"
    $command += @('--virtual', "$VirtualSlot", '--seconds', "$Seconds", '--window-ms', "$MatchWindowMs", '--output', $output)
    if ($PSBoundParameters.ContainsKey('PhysicalSlot')) {
        $command += @('--physical', "$PhysicalSlot")
    } elseif ($PSBoundParameters.ContainsKey('Sony')) {
        $command += @('--sony', "$Sony")
    }
}

# Preserve the dotnet exit code, including Windows PowerShell native stderr.
$oldEap = $ErrorActionPreference
try {
    $ErrorActionPreference = 'Continue'
    if ($List -and $CopyReport) {
        & dotnet @command | Tee-Object -Variable listing
        $code = $LASTEXITCODE
        try {
            $listing | Out-String -Width 300 | Set-Clipboard -ErrorAction Stop
            Write-Host 'Device discovery copied to clipboard.'
        } catch {
            Write-Warning 'Could not copy device discovery. Copy the console output manually.'
        }
    } else {
        & dotnet @command
        $code = $LASTEXITCODE
    }
} finally {
    $ErrorActionPreference = $oldEap
}

if (-not ($List -or $SelfTest)) {
    $report = Join-Path $output 'summary.txt'
    if (Test-Path -LiteralPath $report -PathType Leaf) {
        Write-Host "Report: $report"
        if ($CopyReport) {
            try {
                Get-Content -LiteralPath $report -Raw | Set-Clipboard -ErrorAction Stop
                Write-Host 'Report copied to clipboard.'
            } catch {
                Write-Warning "Could not copy report. Open $report."
            }
        }
    }
}
if ($code -ne 0) {
    throw "Button probe exited with code $code. Review the diagnostic message."
}
