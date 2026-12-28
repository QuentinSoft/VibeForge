[CmdletBinding()]
param(
    [switch]$NoBuild,
    [switch]$SkipBenchmark,
    [switch]$FocusedLocalization
)

$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') {
    throw 'VibeForge validation requires Windows and the .NET 10 SDK.'
}

if (Get-Process -Name VibeForge,PadForge -ErrorAction SilentlyContinue) {
    throw 'Exit VibeForge completely, including its tray process, before validation.'
}
$validationClock = [System.Diagnostics.Stopwatch]::StartNew()
$localeMode = $FocusedLocalization.IsPresent.ToString().ToLowerInvariant()
$repo = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repo 'PadForge.Tests\PadForge.Tests.csproj'
$stamp = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmssfff')
$suffix = [Guid]::NewGuid().ToString('N').Substring(0, 8)
$results = Join-Path $repo "publish_output\validation\$stamp-$suffix"
New-Item -ItemType Directory -Path $results -Force | Out-Null
$log = Join-Path $results 'validation.log'
$trx = Join-Path $results 'vibeforge.trx'
$summaryPath = Join-Path $results 'summary.txt'
$failurePath = Join-Path $results 'failures.txt'

# This deliberately excludes the unrelated upstream integration, hardware,
# web, workshop, automation and locale-coverage suites.
$classes = @(
    'StickOutputTransformTests',
    'StickOutputIntegrationTests',
    'StickPrecisionTuningTests',
    'StickCleanupStateTests',
    'StickSmoothingStateTests',
    'CompiledGamepadTuningTests',
    'PreparedStickOutputTests',
    'RadialResponseCurveTests',
    'StickBoundaryTests',
    'AntiDeadZoneMigrationTests',
    'AntiDeadZoneRadialTests',
    'AntiDeadZoneRestTests',
    'CurveRangeShapingTests',
    'PollingRateLevelsTests',
    'Dev023TuningAccuracyTests',
    'Dev024DeadzoneGeometryTests',
    'Dev025TemporaryEdgeTests',
    'Dev026StickMonitorTests',
    'Dev027ControllerFeatureTests',
    'Dev028BrandingAssetsTests',
    'Dev029RocketLeagueProfileTests',
    'Dev030RocketLeagueGuideTests',
    'Dev031AboutPageTests',
    'Dev032ReleaseRegressionTests',
    'Dev034BuildGraphTests',
    'Dev035OuterEdgeModeTests',
    'Dev036InnerArmCurveTests',
    'Dev037DiagonalStabilityTests',
    'Dev038CenterDeadzoneSmoothingTests',
    'Dev040OptimizationTests',
    'Dev041TuningTabsTests',
    'Dev042CurveEditingTests',
    'Dev043TuningTabHelpTests',
    'Dev044StickCalculationAuditTests',
    'Dev045StickMonitorDiagnosticTests',
    'Dev048OuterEdgeContactTests',
    'Dev049TemporaryEdgeMonitorTests',
    'Dev050CombinedEdgeContactTests',
    'AutomaticHidHideTests',
    'Dev052HidHideOwnershipTests',
    'Dev053LatencyCaptureTests',
    'Dev054PerformanceDashboardTests',
    'Dev055ControllerDiagnosticsTests',
    'Dev056DisplayCadenceTests',
    'Dev056CompiledTuningPublicationTests',
    'Dev058PreparedArmCurveTests',
    'Dev059SchedulingTests',
    'Dev060StickDiagnosticsTests',
    'Dev061StickReplayTests',
    'Dev072DirectionalCalibrationTests',
    'Dev072AdaptiveSmoothingTests',
    'Dev073CleanupTests',
    'Dev072GameProfilePolicyTests',
    'Dev072MechanicsAndPresentationTests',
    'VibeForgeLocalOnlyTests',
    'StickTuningWorkspaceTests',
    'PercentEditTests',
    'VibingBrandingTests',
    'VibeForgeBlueThemeTests',
    'VibeForgePaletteTests',
    'SettingsControllerLightTests',
    'VibeFlameGeometryTests',
    'SettingsViewModelProfilesTests',
    'ProfileRuntimeSwitchTests',
    'CurveEditorPointEditTests'
)
$cases = @(
    'FixedLayoutStickKeyTests.XboxSubmitEncodesExactNeutralYOnBothSticks',
    'AuditRound36FixTests.LegacyDriverStatus_IsDemandGatedBeforeTheRailIsBuilt',
    'AuditRound36FixTests.MidiEndpointJanitor_SchedulesOnlyForLegacyMidiOutput',
    'AboutPageTests.ThePageReadsTopToBottomAsItsBoard',
    'AboutPageTests.VibeForgeCardShowsVersionAndUpstreamSourceWithoutUpdateControls',
    'AboutInvitationTests.FocusedAboutPage_OmitsInvitationAndPreservesUpstreamAttribution',
    'AboutPageTests.ThePageReadsInOneColumn_WhateverTheCreditsShow',
    'AboutPageTests.TheCreditsFoldAndTheFieldFindsACredit',
    'SettingsPageTests.EverySearchableRowIsAnItem',
    'PageOrderContractTests.Settings_CardsRunInTheDecidedOrder',
    'SearchLocatorTests.ASettingOfAnotherSettingsGroup_IsFound_AndItsGroupOpens'
)
$filter = (($classes + $cases) | ForEach-Object { "FullyQualifiedName~$_" }) -join '|'

$testArgs = @(
    'test', $project, '-c', 'Release',
    "-p:VibeForgeFocusedLocales=$localeMode",
    '--filter', $filter,
    '--results-directory', $results,
    '--logger', 'trx;LogFileName=vibeforge.trx',
    '--logger', 'console;verbosity=detailed',
    '--blame-hang', '--blame-hang-timeout', '10m', '--blame-hang-dump-type', 'none'
)
if ($NoBuild) {
    $testArgs += '--no-build'
}

$oldBench = [Environment]::GetEnvironmentVariable('VIBEFORGE_BENCH', 'Process')
$oldEap = $ErrorActionPreference
$oldLocaleMode = [Environment]::GetEnvironmentVariable('VIBEFORGE_EXPECT_FOCUSED_LOCALES', 'Process')
$exitCode = 1

try {
    $env:VIBEFORGE_EXPECT_FOCUSED_LOCALES = $localeMode
    if ($SkipBenchmark) {
        $env:VIBEFORGE_BENCH = '0'
    } else {
        $env:VIBEFORGE_BENCH = '1'
    }

    Write-Host "Results folder: $results"
    Write-Host 'Running focused Release tests. The first run also builds all project references.'

    # Preserve stderr in the log in Windows PowerShell as well as PowerShell 7.
    # A nonzero dotnet exit code is checked explicitly below.
    $ErrorActionPreference = 'Continue'
    & dotnet @testArgs 2>&1 | Tee-Object -FilePath $log
    $exitCode = $LASTEXITCODE
}
finally {
    $ErrorActionPreference = $oldEap
    [Environment]::SetEnvironmentVariable('VIBEFORGE_BENCH', $oldBench, 'Process')
    [Environment]::SetEnvironmentVariable('VIBEFORGE_EXPECT_FOCUSED_LOCALES', $oldLocaleMode, 'Process')
}

# Validate the read-only inspector's math and exact-axis checks using
# synthetic samples; no XInput DLL, virtual device, or game is required.
$dotnetExitCode = $exitCode
$diagnosticStatus = 'passed'
try {
    & (Join-Path $PSScriptRoot 'inspect-vibeforge-xinput.ps1') -SelfTest
}
catch {
    $diagnosticStatus = "failed: $($_.Exception.Message)"
    $exitCode = 1
}
# The portable latency tool's synthetic self-test does not access a device.
# A real native-vs-virtual capture still requires a connected controller.
$probeStatus = 'not run'
if (-not $NoBuild) {
    $oldEap = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        $probeProject = Join-Path $PSScriptRoot 'VibeForgeLatencyProbe\VibeForgeLatencyProbe.csproj'
        & dotnet run --project $probeProject -c Release -- --self-test 2>&1 |
            Tee-Object -FilePath (Join-Path $results 'latency-probe.log')
        if ($LASTEXITCODE -eq 0) { $probeStatus = 'passed' }
        else { $probeStatus = "failed (exit $LASTEXITCODE)"; $exitCode = 1 }
    }
    catch {
        $probeStatus = "failed: $($_.Exception.Message)"
        $exitCode = 1
    }
    finally { $ErrorActionPreference = $oldEap }
}
$failures = [System.Collections.Generic.List[string]]::new()
$summary = @(
    'VibeForge - release validation'
    "Latency probe synthetic self-test: $probeStatus"
    "XInput diagnostic self-test: $diagnosticStatus"
    "dotnet exit code: $dotnetExitCode"
    "Benchmark requested: $(-not $SkipBenchmark)"
    "Build requested: $(-not $NoBuild)"
    "Focused localization: $localeMode"
)
if (Test-Path -LiteralPath $trx -PathType Leaf) {
    try {
        [xml]$result = Get-Content -LiteralPath $trx -Raw
        $counters = $result.SelectSingleNode("//*[local-name()='ResultSummary']/*[local-name()='Counters']")
        if ($null -eq $counters) { throw "No test counters in $trx" }
        $total = [int]$counters.GetAttribute('total')
        $executed = [int]$counters.GetAttribute('executed')
        $passed = [int]$counters.GetAttribute('passed')
        $failed = [int]$counters.GetAttribute('failed')
        $skipped = [int]$counters.GetAttribute('notExecuted')
        $summary += "Discovered: $total; executed: $executed; passed: $passed; failed: $failed; not executed: $skipped"
        if ($executed -eq 0 -or $passed -ne $executed -or $failed -ne 0 -or $skipped -ne 0 -or $total -ne $executed) { $exitCode = 1 }

        # Check that every requested class AND individual case actually ran.
        # This catches a stale --no-build binary, typo or dropped test group,
        # even when dotnet test reports success for the remaining tests.
        $passedIds = @{}
        foreach ($row in $result.SelectNodes("//*[local-name()='UnitTestResult']")) {
            if ($row.GetAttribute('outcome') -eq 'Passed') {
                $passedIds[$row.GetAttribute('testId')] = $true
            } else {
                $exitCode = 1
                $failures.Add("[$($row.GetAttribute('outcome'))] $($row.GetAttribute('testName'))")
                $message = $row.SelectSingleNode("*[local-name()='Output']/*[local-name()='ErrorInfo']/*[local-name()='Message']")
                $stdout = $row.SelectSingleNode("*[local-name()='Output']/*[local-name()='StdOut']")
                if ($null -ne $message) { $failures.Add($message.InnerText) }
                if ($null -ne $stdout -and $stdout.InnerText.Trim()) { $failures.Add($stdout.InnerText.Trim()) }
                if ($null -eq $message -and $null -eq $stdout) { $failures.Add('No assertion details were emitted; check validation.log and the TRX.') }
                $failures.Add('')
            }
        }
        $ranClasses = @{}
        $ranCases = @{}
        foreach ($unit in $result.SelectNodes("//*[local-name()='UnitTest']")) {
            if (-not $passedIds.ContainsKey($unit.GetAttribute('id'))) { continue }
            $method = $unit.SelectSingleNode("*[local-name()='TestMethod']")
            if ($null -eq $method) { continue }
            $class = (($method.GetAttribute('className') -split ',')[0] -split '\.')[-1]
            $name = ($method.GetAttribute('name') -split '\.')[-1]
            $ranClasses[$class] = $true
            $ranCases["$class.$name"] = $true
        }
        $missingClasses = @($classes | Where-Object { -not $ranClasses.ContainsKey($_) })
        $missingCases = @($cases | Where-Object { -not $ranCases.ContainsKey($_) })
        $summary += "Required groups: $($classes.Count - $missingClasses.Count)/$($classes.Count); individual cases: $($cases.Count - $missingCases.Count)/$($cases.Count)"
        if ($missingClasses.Count -gt 0 -or $missingCases.Count -gt 0) {
            $summary += "Missing or unsuccessful checks: $(($missingClasses + $missingCases) -join ', ')"
            $failures.Add("Required groups/cases missing or unsuccessful: $(($missingClasses + $missingCases) -join ', ')")
            $exitCode = 1
        }

        if (-not $SkipBenchmark) {
            # Locale-invariant output, with one required result per scenario.
            # Timing is measured, not compared against fixed machine-specific
            # thresholds. Dedicated allocation tests enforce zero allocations.
            $expectedBenchmarks = @(
                'DEV009 geometry (one stick)',
                'DEV010 prepared geometry (one stick)',
                'Full floor path, clamped to zero (one stick)',
                'DEV010 zero-floor fast path (one stick)',
                'Default cached pipeline (two sticks + triggers)',
                'Explicit linear cached pipeline (two sticks + triggers)',
                'Hybrid cached pipeline (two sticks + triggers)',
                'Hybrid cached pipeline + cleanup (two sticks + triggers)',
                'Hybrid cached pipeline + temporary edges (two sticks + triggers)',
                'Hybrid cached pipeline + cleanup + temporary edges (two sticks + triggers)',
                'Hybrid + advanced inner tuning + diagonal + center smoothing (two sticks + triggers)',
                'Hybrid + advanced spatial tuning + cleanup + temporary edges (two sticks + triggers)',
                'One-sided cleanup + cached calibration (two sticks + triggers)',
                'V1.2 directional + adaptive smoothing (two sticks + triggers)'
            )
            $benchLines = @(
                $result.SelectNodes("//*[local-name()='StdOut']") |
                ForEach-Object { $_.InnerText -split '\r?\n' }
                if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log }
            )
            $summary += ''
            $summary += 'Managed tuning benchmark (not controller-to-game latency):'
            foreach ($label in $expectedBenchmarks) {
                $pattern = [regex]::Escape($label) + ': median (\d+(?:\.\d+)?) ns/sample; min window bytes=(\d+) \(\d+ samples\)'
                $matchesForLabel = @($benchLines | ForEach-Object {
                    $match = [regex]::Match($_, $pattern)
                    if ($match.Success) { $match.Value }
                } | Select-Object -Unique)
                if ($matchesForLabel.Count -ne 1) {
                    $summary += "Missing or inconsistent benchmark: $label"
                    $failures.Add("Missing or inconsistent benchmark: $label")
                    $exitCode = 1
                } else {
                    $summary += $matchesForLabel[0]
                }
            }
        }
    }
    catch {
        $summary += "Unable to validate TRX results: $($_.Exception.Message)"
        $failures.Add("Unable to validate TRX: $($_.Exception.Message)")
        $exitCode = 1
    }
} else {
    $summary += 'No TRX produced; build or test startup did not complete.'
    $failures.Add('No TRX produced. Build/test startup did not complete; see validation.log.')
    if (Test-Path -LiteralPath $log) {
        Get-Content -LiteralPath $log | Where-Object { $_ -match '(?i)error [A-Z]+[0-9]+|test run aborted|testhost.*exited|hang detected' } |
            Select-Object -Unique -First 40 | ForEach-Object { $failures.Add([string]$_) }
    }
    $exitCode = 1
}
if ($diagnosticStatus -ne 'passed') { $failures.Add("XInput diagnostic self-test: $diagnosticStatus") }
if ($probeStatus.StartsWith('failed')) { $failures.Add("Latency probe: $probeStatus (see latency-probe.log)") }
if ($exitCode -ne 0 -and $failures.Count -eq 0) { $failures.Add("Validation failed with dotnet exit $dotnetExitCode. Review validation.log and vibeforge.trx.") }
if ($failures.Count -eq 0) { $failures.Add('No automated failures reported. Real controller latency and in-game behavior require manual testing.') }
$failures | Set-Content -LiteralPath $failurePath -Encoding UTF8
$summary += "Readable failure report: $failurePath"
$summary += ''
$validationClock.Stop()
$summary += ("Validation elapsed: {0:F2} s" -f $validationClock.Elapsed.TotalSeconds)
$summary += "Validation exit code: $exitCode"
$summary | Set-Content -LiteralPath $summaryPath -Encoding UTF8
$summary | ForEach-Object { Write-Host $_ }
Write-Host "Summary: $summaryPath"
Write-Host "Full log: $log"
if ($exitCode -ne 0) {
    throw 'VibeForge validation did not pass. Review the saved results before packaging.'
}
