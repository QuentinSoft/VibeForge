<#
.SYNOPSIS
Read exact signed stick values exposed by Windows XInput. Read-only;
does not start a controller, change settings, or generate input.
.EXAMPLE
.\tools\inspect-vibeforge-xinput.ps1 -List
.EXAMPLE
.\tools\inspect-vibeforge-xinput.ps1 -Slot 0 -Seconds 8 |
    Format-Table -AutoSize | Out-String -Width 180 | Set-Clipboard
.EXAMPLE
.\tools\inspect-vibeforge-xinput.ps1 -Slot 0 -Stick Left -ExpectedDirection Left -Seconds 5 -Summary
.EXAMPLE
.\tools\inspect-vibeforge-xinput.ps1 -Slot 0 -Stick Left -ExpectedDirection UpRight -AngleToleranceDegrees 1 -Summary -CsvPath .\diagonal.csv
.EXAMPLE
.\tools\inspect-vibeforge-xinput.ps1 -SelfTest
.NOTES
Xbox/XInput output only. Native PlayStation virtual HID needs a separate
reader. Identify the intended virtual controller's XInput index before
capturing; another connected XInput controller may occupy that index.
This measures sampled Windows controller reports, NOT Rocket League
input, dodge eligibility, physical polling rate or controller-to-game
latency. Direction tolerances and minimum magnitude are diagnostic
criteria only, not game settings. Normalized magnitude can exceed 1
at square diagonals. The optional CSV is written locally, never uploaded.
#>
[CmdletBinding(DefaultParameterSetName='Capture')]
param(
    [Parameter(ParameterSetName='Capture')]
    [ValidateRange(0,3)][int]$Slot = 0,
    [Parameter(ParameterSetName='Capture')]
    [ValidateRange(1,60)][int]$Seconds = 8,
    [Parameter(ParameterSetName='Capture')]
    [ValidateRange(20,250)][int]$IntervalMs = 50,
    [Parameter(ParameterSetName='Capture')]
    [ValidateSet('Left','Right')][string]$Stick = 'Left',
    [Parameter(ParameterSetName='Capture')]
    [ValidateSet('Any','Neutral','Left','Right','Up','Down','UpRight','UpLeft','DownLeft','DownRight')]
    [string]$ExpectedDirection = 'Any',
    [Parameter(ParameterSetName='Capture')]
    [ValidateRange(0.0,45.0)][double]$AngleToleranceDegrees = 1.0,
    [Parameter(ParameterSetName='Capture')]
    [ValidateRange(0.0,1.0)][double]$MinMagnitude = 0.0,
    [Parameter(ParameterSetName='Capture')][switch]$Summary,
    [Parameter(ParameterSetName='Capture')][string]$CsvPath,
    [Parameter(ParameterSetName='Capture')][string]$Label = '',
    [Parameter(ParameterSetName='List',Mandatory=$true)][switch]$List,
    [Parameter(ParameterSetName='SelfTest',Mandatory=$true)][switch]$SelfTest
)

$ErrorActionPreference = 'Stop'
if ([double]::IsNaN($AngleToleranceDegrees) -or [double]::IsNaN($MinMagnitude)) {
    throw 'Diagnostic thresholds must be finite numbers.'
}

# The negative XInput endpoint has one extra integer; normalize each half
# separately. Direction and neutral checks below always use exact raw integers.
function Convert-XInputAxis([int]$Value) {
    if ($Value -lt 0) { return ([double]$Value / 32768.0) }
    return ([double]$Value / 32767.0)
}

function Get-XInputAssessment($Sample, [string]$SelectedStick, [string]$Expected,
    [double]$Tolerance, [double]$Minimum) {
    $axes = $null
    if ($Sample.Connected) {
        if ($SelectedStick -eq 'Left') { $axes = @($Sample.LX, $Sample.LY) }
        else { $axes = @($Sample.RX, $Sample.RY) }
    }
    # Never cast unavailable/null axes to zero (which would fake neutral).
    $valid = $null -ne $axes -and $null -ne $axes[0] -and $null -ne $axes[1]
    $x = $null; $y = $null; $angle = $null; $mag = $null; $errorDeg = $null
    $nx = $null; $ny = $null; $neutral = $null; $cardinal = $null
    $directionMatch = $null
    if ($valid) {
        $x = [int]$axes[0]
        $y = [int]$axes[1]
        $nx = Convert-XInputAxis $x
        $ny = Convert-XInputAxis $y
        $mag = [Math]::Sqrt($nx * $nx + $ny * $ny)
        $neutral = $x -eq 0 -and $y -eq 0
        $cardinal = ($x -eq 0 -and $y -ne 0) -or ($y -eq 0 -and $x -ne 0)
        if (-not $neutral) {
            $angle = [Math]::Atan2($ny, $nx) * 180.0 / [Math]::PI
            if ($angle -lt 0) { $angle += 360.0 }
        }
        $target = switch ($Expected) {
            'Right'     { 0.0 }
            'UpRight'   { 45.0 }
            'Up'        { 90.0 }
            'UpLeft'    { 135.0 }
            'Left'      { 180.0 }
            'DownLeft'  { 225.0 }
            'Down'      { 270.0 }
            'DownRight' { 315.0 }
        }
        if ($null -ne $target -and $null -ne $angle) {
            # Shortest circular distance, including wraparound at 0 degrees.
            $errorDeg = [Math]::Abs((($angle - $target + 540.0) % 360.0) - 180.0)
        }
        # A rounded angle near 180 degrees is NOT exact left. Cardinal
        # validation requires the perpendicular raw axis to be exactly zero.
        if ($Expected -ne 'Any') {
            $directionMatch = switch ($Expected) {
                'Neutral' { $neutral }
                'Left' { $x -lt 0 -and $y -eq 0 -and $mag -ge $Minimum }
                'Right' { $x -gt 0 -and $y -eq 0 -and $mag -ge $Minimum }
                'Up' { $x -eq 0 -and $y -gt 0 -and $mag -ge $Minimum }
                'Down' { $x -eq 0 -and $y -lt 0 -and $mag -ge $Minimum }
                default { $null -ne $errorDeg -and $errorDeg -le $Tolerance -and $mag -ge $Minimum }
            }
        }
    }

    [pscustomobject]@{
        Available = $valid
        X = $x
        Y = $y
        NormalizedX = $nx
        NormalizedY = $ny
        Magnitude = $mag
        DirectionDegrees = $angle
        ExpectedAngleErrorDegrees = $errorDeg
        ExactNeutral = $neutral
        ExactCardinal = $cardinal
        MatchesExpected = $directionMatch
    }
}

function Measure-XInputCapture([object[]]$Rows, [string]$SelectedStick, [string]$Expected,
    [double]$Tolerance, [double]$Minimum) {
    $valid = @($Rows | Where-Object { $_.Available })
    $matched = @($valid | Where-Object { $_.MatchesExpected -eq $true }).Count
    $axisX = $null; $axisY = $null; $magnitude = $null
    if ($valid.Count -gt 0) {
        $axisX = $valid | Measure-Object -Property X -Minimum -Maximum
        $axisY = $valid | Measure-Object -Property Y -Minimum -Maximum
        $magnitude = $valid | Measure-Object -Property Magnitude -Minimum -Maximum
    }
    $errors = @($valid | Where-Object { $null -ne $_.ExpectedAngleErrorDegrees })
    $maxPerpendicular = $null
    if ($valid.Count -gt 0) {
        if ($Expected -in @('Left','Right')) {
            $maxPerpendicular = [Math]::Max([Math]::Abs($axisY.Minimum), [Math]::Abs($axisY.Maximum))
        } elseif ($Expected -in @('Up','Down')) {
            $maxPerpendicular = [Math]::Max([Math]::Abs($axisX.Minimum), [Math]::Abs($axisX.Maximum))
        }
    }
    [pscustomobject]@{
        Measurement = 'Sampled Windows XInput reports (not game input)'
        Stick = $SelectedStick
        ExpectedDirection = $Expected
        AngleConvention = '0=right, 90=up, 180=left, 270=down'
        DiagonalToleranceDegrees = $Tolerance
        MinimumMagnitude = $Minimum
        TotalSamples = $Rows.Count
        AvailableSamples = $valid.Count
        UnavailableSamples = $Rows.Count - $valid.Count
        ExactNeutralSamples = @($valid | Where-Object { $_.ExactNeutral }).Count
        ExactCardinalSamples = @($valid | Where-Object { $_.ExactCardinal }).Count
        MatchedSamples = if ($Expected -eq 'Any') { $null } else { $matched }
        AllSamplesMatch = if ($Expected -ne 'Any') {
            $Rows.Count -gt 0 -and $matched -eq $Rows.Count
        } else { $null }
        XMin = $axisX.Minimum
        XMax = $axisX.Maximum
        YMin = $axisY.Minimum
        YMax = $axisY.Maximum
        MaxPerpendicularRaw = $maxPerpendicular
        MagnitudeMin = $magnitude.Minimum
        MagnitudeMax = $magnitude.Maximum
        MaxAngleErrorDegrees = if ($errors.Count -gt 0) {
            ($errors | Measure-Object -Property ExpectedAngleErrorDegrees -Maximum).Maximum
        } else { $null }
    }
}

# Pure synthetic tests do not load XInput, require a controller, or use a game.
if ($SelfTest) {
    function Assert-Diagnostic([bool]$Condition, [string]$Name) {
        if (-not $Condition) { throw "XInput diagnostic self-test failed: $Name" }
    }
    $left = [pscustomobject]@{ Connected = $true; LX = -32768; LY = 0; RX = 32767; RY = 32767 }
    $exact = Get-XInputAssessment $left 'Left' 'Left' 1 1
    Assert-Diagnostic ($exact.MatchesExpected -and $exact.ExactCardinal -and $exact.NormalizedX -eq -1 -and $exact.DirectionDegrees -eq 180) 'negative endpoint'
    $right = Get-XInputAssessment $left 'Right' 'UpRight' 0.01 1
    Assert-Diagnostic ($right.MatchesExpected -and $right.NormalizedX -eq 1 -and $right.NormalizedY -eq 1 -and [Math]::Abs($right.Magnitude - [Math]::Sqrt(2)) -lt 1e-12) 'right stick diagonal'
    $left.LY = -1
    $off = Get-XInputAssessment $left 'Left' 'Left' 1 0
    Assert-Diagnostic (-not $off.MatchesExpected -and -not $off.ExactCardinal) 'one raw unit off horizontal'
    $left.LX = 0; $left.LY = 32767
    Assert-Diagnostic ((Get-XInputAssessment $left 'Left' 'Up' 1 1).MatchesExpected) 'positive Y endpoint'
    $left.LY = -32768
    Assert-Diagnostic ((Get-XInputAssessment $left 'Left' 'Down' 1 1).MatchesExpected) 'negative Y endpoint'
    $left.LX = 100; $left.LY = 0
    Assert-Diagnostic (-not (Get-XInputAssessment $left 'Left' 'Right' 1 0.5).MatchesExpected) 'minimum magnitude'
    $left.LX = 0
    $zero = Get-XInputAssessment $left 'Left' 'Neutral' 1 1
    Assert-Diagnostic ($zero.MatchesExpected -and $zero.ExactNeutral -and $null -eq $zero.DirectionDegrees) 'neutral has no angle'
    $left.LX = 32767; $left.LY = -1
    $wrap = Get-XInputAssessment $left 'Left' 'Right' 1 0
    Assert-Diagnostic ($wrap.ExpectedAngleErrorDegrees -lt 0.01 -and -not $wrap.MatchesExpected) 'angle wrap and exact cardinal guard'
    $left.Connected = $false
    $lost = Get-XInputAssessment $left 'Left' 'Neutral' 1 0
    Assert-Diagnostic (-not $lost.Available -and $null -eq $lost.ExactNeutral) 'unavailable is not neutral'
    $missingAxis = [pscustomobject]@{ Connected = $true; LX = $null; LY = 0 }
    Assert-Diagnostic (-not (Get-XInputAssessment $missingAxis 'Left' 'Neutral' 1 0).Available) 'missing axis is not neutral'
    $mixed = Measure-XInputCapture @($exact, $off, $lost) 'Left' 'Left' 1 0
    Assert-Diagnostic ($mixed.TotalSamples -eq 3 -and $mixed.AvailableSamples -eq 2 -and $mixed.MatchedSamples -eq 1 -and -not $mixed.AllSamplesMatch -and $mixed.MaxPerpendicularRaw -eq 1) 'summary exact counts'
    $empty = Measure-XInputCapture @($lost) 'Left' 'Neutral' 1 0
    Assert-Diagnostic ($empty.AvailableSamples -eq 0 -and $empty.ExactNeutralSamples -eq 0 -and -not $empty.AllSamplesMatch) 'disconnected capture cannot pass'
    $all = Measure-XInputCapture @($exact, $exact) 'Left' 'Left' 1 1
    Assert-Diagnostic ($all.AllSamplesMatch -and $all.MaxPerpendicularRaw -eq 0) 'exact capture passes'
    Write-Host 'XInput diagnostic self-test passed (synthetic data only).'
    return
}

if ($env:OS -ne 'Windows_NT') {
    throw 'XInput inspection requires Windows.'
}

if (-not ('VibeForge.Diagnostics.XInputReader' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

namespace VibeForge.Diagnostics
{
    [StructLayout(LayoutKind.Sequential)]
    public struct XInputGamepad
    {
        public ushort Buttons;
        public byte LeftTrigger, RightTrigger;
        public short LX, LY, RX, RY;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct XInputState
    {
        public uint Packet;
        public XInputGamepad Gamepad;
    }

    public static class XInputReader
    {
        [DllImport("xinput1_4.dll", ExactSpelling = true)]
        public static extern uint XInputGetState(uint index, out XInputState state);
    }
}
'@
}

function Read-XInput([int]$Index, [long]$ElapsedMs) {
    $state = New-Object VibeForge.Diagnostics.XInputState
    $code = [VibeForge.Diagnostics.XInputReader]::XInputGetState([uint32]$Index, [ref]$state)
    $ok = $code -eq 0
    [pscustomobject]@{
        Ms = $ElapsedMs
        Slot = $Index
        Connected = $ok
        Code = $code
        Packet = if ($ok) { $state.Packet } else { $null }
        LX = if ($ok) { $state.Gamepad.LX } else { $null }
        LY = if ($ok) { $state.Gamepad.LY } else { $null }
        RX = if ($ok) { $state.Gamepad.RX } else { $null }
        RY = if ($ok) { $state.Gamepad.RY } else { $null }
    }
}

if ($List) {
    foreach ($index in 0..3) { Read-XInput $index 0 }
    return
}

$initial = Read-XInput $Slot 0
if (-not $initial.Connected) {
    throw "XInput slot $Slot is not connected (code $($initial.Code)). Use -List to identify an active slot."
}
if ($CsvPath -and (Test-Path -LiteralPath $CsvPath)) {
    throw "CSV already exists: $CsvPath. Choose a new filename."
}

$wantSummary = $Summary -or $ExpectedDirection -ne 'Any'
$collect = $wantSummary -or $CsvPath
$rows = [System.Collections.Generic.List[object]]::new()
$csvRows = [System.Collections.Generic.List[object]]::new()
Write-Host "Capturing XInput slot $Slot in two seconds. Hold the intended direction during capture."
Start-Sleep -Seconds 2
$captureUtc = [DateTime]::UtcNow.ToString('o')
$clock = [System.Diagnostics.Stopwatch]::StartNew()
while ($clock.ElapsedMilliseconds -lt ($Seconds * 1000)) {
    $sample = Read-XInput $Slot $clock.ElapsedMilliseconds
    if (-not $wantSummary) { $sample } # preserve the original raw-stream behavior
    if ($collect) {
        $row = Get-XInputAssessment $sample $Stick $ExpectedDirection $AngleToleranceDegrees $MinMagnitude
        if ($wantSummary) { $rows.Add($row) }
        if ($CsvPath) {
            $csvRows.Add([pscustomobject]@{
                CaptureUtc = $captureUtc; Label = $Label; Ms = $sample.Ms; Slot = $sample.Slot
                Connected = $sample.Connected; Code = $sample.Code; Packet = $sample.Packet
                LX = $sample.LX; LY = $sample.LY; RX = $sample.RX; RY = $sample.RY
                Stick = $Stick; ExpectedDirection = $ExpectedDirection; MinMagnitude = $MinMagnitude
                DiagonalToleranceDegrees = $AngleToleranceDegrees
                NormalizedX = $row.NormalizedX; NormalizedY = $row.NormalizedY; Magnitude = $row.Magnitude
                DirectionDegrees = $row.DirectionDegrees; ExpectedAngleErrorDegrees = $row.ExpectedAngleErrorDegrees
                ExactNeutral = $row.ExactNeutral; ExactCardinal = $row.ExactCardinal; MatchesExpected = $row.MatchesExpected
            })
        }
    }
    Start-Sleep -Milliseconds $IntervalMs
}
if ($CsvPath) {
    $csvRows | Export-Csv -LiteralPath $CsvPath -NoTypeInformation -Encoding UTF8 -NoClobber
    Write-Host "Saved raw samples and diagnostic criteria locally: $CsvPath"
}
if ($wantSummary) {
    $report = Measure-XInputCapture ($rows.ToArray()) $Stick $ExpectedDirection $AngleToleranceDegrees $MinMagnitude
    $report | Add-Member -NotePropertyName Slot -NotePropertyValue $Slot
    $report | Add-Member -NotePropertyName CaptureUtc -NotePropertyValue $captureUtc
    $report | Add-Member -NotePropertyName Label -NotePropertyValue $Label
    $report
}
Write-Host 'Capture complete. Values are signed 16-bit integers; exact neutral on an axis is 0. This is not a game-input or latency measurement.'
