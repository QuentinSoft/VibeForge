<#
.SYNOPSIS
Read exact signed stick values exposed by Windows XInput. Read-only;
does not start a controller, change settings, or generate input.
.EXAMPLE
.\tools\inspect-vibeforge-xinput.ps1 -List
.EXAMPLE
.\tools\inspect-vibeforge-xinput.ps1 -Slot 0 -Seconds 8 |
    Format-Table -AutoSize | Out-String -Width 180 | Set-Clipboard
.NOTES
For Xbox virtual output only. Native PlayStation virtual HID needs a
separate reader. Identify the virtual controller's XInput index before
capturing; another connected XInput controller may occupy that index.
#>
[CmdletBinding()]
param(
    [ValidateRange(0,3)][int]$Slot = 0,
    [ValidateRange(1,60)][int]$Seconds = 8,
    [ValidateRange(20,250)][int]$IntervalMs = 50,
    [switch]$List
)

$ErrorActionPreference = 'Stop'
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

Write-Host "Capturing XInput slot $Slot in two seconds. Hold the intended direction during capture."
Start-Sleep -Seconds 2
$clock = [System.Diagnostics.Stopwatch]::StartNew()
while ($clock.ElapsedMilliseconds -lt ($Seconds * 1000)) {
    Read-XInput $Slot $clock.ElapsedMilliseconds
    Start-Sleep -Milliseconds $IntervalMs
}
Write-Host 'Capture complete. Values are signed 16-bit integers; exact neutral on an axis is 0.'
