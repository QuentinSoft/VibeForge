[CmdletBinding()]
param(
    [ValidateSet('Prepare','Package','Publish')]
    [string]$Mode = 'Prepare'
)

$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw 'This release workflow requires Windows.' }
$repo = Split-Path -Parent $PSScriptRoot
$version = '1.2.2'
$tag = "v$version"
$githubRepo = 'QuentinSoft/VibeForge'
$revision = 'SDL-3.5.0-a322fcfced-vibeforge-dev076'
$resources = Join-Path $repo 'PadForge.App\Resources\SDL3'
$project = Join-Path $repo 'PadForge.App\PadForge.App.csproj'
$testProject = Join-Path $repo 'PadForge.Tests\PadForge.Tests.csproj'
$versionFile = Join-Path $repo 'PadForge.App\Services\UpdateService.cs'
$versionTest = Join-Path $repo 'PadForge.Tests\Dev040OptimizationTests.cs'
$final = Join-Path $repo "publish_output\releases\$tag"

function Assert-Closed {
    if (Get-Process -Name VibeForge,PadForge -ErrorAction SilentlyContinue) {
        throw 'Close VibeForge completely, including its tray process.'
    }
}

function Assert-Exit([string]$Step) {
    if ($LASTEXITCODE -ne 0) { throw "$Step failed (exit $LASTEXITCODE)." }
}

function Get-Machine([string]$Path) {
    $stream = [IO.File]::OpenRead((Get-Item -LiteralPath $Path).FullName)
    $reader = [IO.BinaryReader]::new($stream)
    try {
        if ($stream.Length -lt 64 -or $reader.ReadUInt16() -ne 0x5A4D) {
            throw "Not a PE image: $Path"
        }
        $stream.Position = 0x3C
        $pos = $reader.ReadInt32()
        if ($pos -lt 64 -or [long]$pos + 6 -gt $stream.Length) {
            throw "Invalid PE offset: $Path"
        }
        $stream.Position = $pos
        if ($reader.ReadUInt32() -ne 0x00004550) { throw "Invalid PE signature: $Path" }
        return $reader.ReadUInt16()
    }
    finally { $reader.Dispose() }
}

function Assert-Image([string]$Path, [int]$Machine) {
    $actual = Get-Machine $Path
    if ($actual -ne $Machine) {
        throw ('Architecture mismatch for {0}: expected 0x{1:X4}, got 0x{2:X4}' -f $Path,$Machine,$actual)
    }
}

function Assert-PatchedSdl([string]$Path, [int]$Machine) {
    Assert-Image $Path $Machine
    $image = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($Path))
    if (!$image.Contains($revision) -or !$image.Contains('SDL_GetGamepadSnapshot') -or
        !$image.Contains('libusb-1.0.dll')) {
        throw "SDL revision, snapshot API, or libusb support not found in $Path"
    }
}

function Get-Hash([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash }

function Set-Utf8Text([string]$Path, [string]$Text) {
    $bytes = [IO.File]::ReadAllBytes($Path)
    $bom = $bytes.Length -ge 3 -and $bytes[0] -eq 239 -and $bytes[1] -eq 187 -and $bytes[2] -eq 191
    $encoding = [Text.UTF8Encoding]::new($bom)
    [IO.File]::WriteAllText($Path, $Text, $encoding)
}

function Get-VersionChange {
    $text = [IO.File]::ReadAllText($versionFile)
    $versionRegex = [regex]'(internal\s+const\s+string\s+VibeForgeReleaseVersion\s*=\s*")(1\.2\.[12])(";)'
    if ($versionRegex.Matches($text).Count -ne 1) {
        throw 'Expected exactly one public version of 1.2.1 or 1.2.2 in UpdateService.cs.'
    }
    $new = $versionRegex.Replace($text, '${1}1.2.2${3}')
    $test = [IO.File]::ReadAllText($versionTest)
    $eq = [regex]'(Assert\.Equal\(\s*")1\.2\.[12]("\s*,\s*BuildIdentity\.VibeForgeReleaseVersion\s*\))'
    $display = [regex]'(Assert\.StartsWith\(\s*")1\.2\.[12]("\s*,\s*BuildIdentity\.VibeForgeDisplay\s*\))'
    if ($eq.Matches($test).Count -ne 1 -or $display.Matches($test).Count -ne 1) {
        throw 'The expected 1.2.1/1.2.2 version assertions were not found in Dev040OptimizationTests.cs.'
    }
    $testNew = $display.Replace($eq.Replace($test, '${1}1.2.2${2}'), '${1}1.2.2${2}')
    return @{ OldVersion=$text; NewVersion=$new; OldTest=$test; NewTest=$testNew }
}

function Assert-Dev077 {
    $pad = Join-Path $repo 'PadForge.App\Views\PadPage.xaml'
    $guard = Join-Path $repo 'PadForge.Tests\Dev073CleanupTests.cs'
    [xml]$page = [IO.File]::ReadAllText($pad)
    $plot = $page.SelectSingleNode("//*[@AutomationProperties.AutomationId='StickMonitorPlot']")
    if (!$plot -or $plot.OuterXml -match '<(?:[\w.-]+:)?BitmapCache\b|<[^>\s]+\.CacheMode(?:\s|>)|\bCacheMode\s*=' -or
        !([IO.File]::ReadAllText($guard).Contains('StickMonitorGuidesDoNotReuseRasterCacheAcrossStickSelection'))) {
        throw 'DEV077 stick monitor fix or its regression guard is missing. Install DEV077 first.'
    }
}

function Assert-Version {
    $changes = Get-VersionChange
    if ($changes.NewVersion -ne $changes.OldVersion -or $changes.NewTest -ne $changes.OldTest) {
        throw 'Run -Mode Prepare and commit the version update first.'
    }
}

function Assert-NativeBinaries {
    # Reuse the two previously built DEV076 SDL binaries. No native recompilation.
    foreach ($arch in @('x64','arm64')) {
        $machine = if ($arch -eq 'x64') { 0x8664 } else { 0xAA64 }
        $sdl = Join-Path $resources "$arch\SDL3.dll"
        Assert-PatchedSdl $sdl $machine
        Assert-Image (Join-Path $resources "$arch\libusb-1.0.dll") $machine
        Assert-Image (Join-Path $repo "PadForge.App\Resources\OpenXInput\$arch\xinput1_4.dll") $machine
        Write-Host "$arch SDL SHA-256: $(Get-Hash $sdl)"
    }
}

function Get-Head {
    $head = (& git -C $repo rev-parse HEAD)
    Assert-Exit 'Reading the Git commit'
    return ([string]$head).Trim()
}

function Assert-CleanReleaseSource {
    $dirty = @(& git -C $repo status --porcelain --untracked-files=no)
    Assert-Exit 'Checking Git status'
    if ($dirty.Count -gt 0) { throw "Commit your intended tracked changes before releasing: $($dirty -join '; ')" }
    foreach ($file in @('tools/build-vibeforge-v1.2.2.ps1','PadForge.App/Services/UpdateService.cs',
                        'PadForge.Tests/Dev040OptimizationTests.cs','PadForge.App/Views/PadPage.xaml',
                        'PadForge.Tests/Dev073CleanupTests.cs','tools/validate-vibeforge.ps1','tools/package-vibeforge.ps1')) {
        & git -C $repo ls-files --error-unmatch $file | Out-Null
        Assert-Exit "Checking release provenance file $file"
    }
}

function Assert-PackageChecksum([string]$Zip) {
    $name = [IO.Path]::GetFileName($Zip)
    $line = (Get-Content -LiteralPath "$Zip.sha256" -Raw).Trim()
    $expected = "$((Get-Hash $Zip).ToLowerInvariant())  $name"
    if ($line -cne $expected) { throw "SHA-256 mismatch: $name" }
}

function Publish-VersionedPackage([string]$Runtime, [string]$Stage) {
    $rootOutput = Join-Path $repo 'publish_output'
    $before = @{}
    Get-ChildItem -LiteralPath $rootOutput -Filter "VibeForge-$Runtime-*.zip" -File -ErrorAction SilentlyContinue |
        ForEach-Object { $before[$_.FullName] = $true }
    & (Join-Path $PSScriptRoot 'package-vibeforge.ps1') -Runtime $Runtime
    $new = @(Get-ChildItem -LiteralPath $rootOutput -Filter "VibeForge-$Runtime-*.zip" -File |
        Where-Object { !$before.ContainsKey($_.FullName) })
    if ($new.Count -ne 1) { throw "Expected one new $Runtime ZIP but found $($new.Count)." }
    $zip = $new[0]
    $oldChecksum = Get-Item -LiteralPath ($zip.FullName + '.sha256')
    $expected = ((Get-Content -LiteralPath $oldChecksum.FullName -Raw).Trim() -split '\s+')[0]
    if ((Get-Hash $zip.FullName) -ne $expected) { throw "Packager checksum mismatch: $($zip.Name)" }
    $dest = Join-Path $Stage "VibeForge-v$version-$Runtime.zip"
    Move-Item -LiteralPath $zip.FullName -Destination $dest
    if ((Get-Hash $dest) -ne $expected) { throw "Release ZIP did not match $($zip.Name)" }
    "$((Get-Hash $dest).ToLowerInvariant())  $([IO.Path]::GetFileName($dest))" | Set-Content -LiteralPath "$dest.sha256" -Encoding Ascii
    Remove-Item -LiteralPath $oldChecksum.FullName
}

Assert-Closed
Get-Item -LiteralPath $project,$testProject,$versionFile,$versionTest | Out-Null
Assert-Dev077
Assert-NativeBinaries

if ($Mode -eq 'Prepare') {
    $changes = Get-VersionChange
    if ($changes.NewVersion -ne $changes.OldVersion) { Set-Utf8Text $versionFile $changes.NewVersion }
    if ($changes.NewTest -ne $changes.OldTest) { Set-Utf8Text $versionTest $changes.NewTest }
    Write-Host 'Both original patched native DLLs verified. VibeForge version prepared as 1.2.2.' -ForegroundColor Green
    & git -C $repo status --short
    Assert-Exit 'Checking Git status'
    return
}

Assert-Version
Assert-CleanReleaseSource
$commit = Get-Head

if ($Mode -eq 'Publish') {
    $builtCommit = (Get-Content -LiteralPath (Join-Path $final 'release-commit.txt') -Raw).Trim()
    if ($builtCommit -ne $commit) { throw 'The release packages were built from a different commit. Do not tag this commit.' }
    $assets = @()
    foreach ($runtime in @('win-x64','win-arm64')) {
        $zip = Join-Path $final "VibeForge-$tag-$runtime.zip"
        Assert-PackageChecksum $zip
        $assets += @($zip, "$zip.sha256")
    }

    $remote = (& git -C $repo remote get-url --push origin)
    Assert-Exit 'Checking origin'
    if ($remote -notmatch '^(?:https://github\.com/|git@github\.com:|ssh://git@github\.com/)QuentinSoft/VibeForge(?:\.git)?/?$') {
        throw "Unexpected origin push URL: $remote"
    }
    & gh auth status --hostname github.com
    Assert-Exit 'Checking GitHub authentication'

    # Never force-push main or replace an existing release tag.
    & git -C $repo push origin 'HEAD:refs/heads/main'
    Assert-Exit 'Pushing release commit to main'
    $existingTag = @(& git -C $repo tag --list $tag)
    Assert-Exit 'Checking local tag'
    if ($existingTag.Count -eq 0) {
        & git -C $repo tag -a $tag -m "VibeForge $tag" $commit
        Assert-Exit 'Creating release tag'
    } else {
        $tagCommit = (& git -C $repo rev-list -n 1 $tag)
        Assert-Exit 'Checking existing tag commit'
        if ($tagCommit -ne $commit) { throw "$tag already points to a different commit." }
    }
    & git -C $repo push origin "refs/tags/$tag"
    Assert-Exit 'Pushing release tag'

    $notes = @'
## Bugfix

- Fixed stale deadzone and tuning-guide geometry when switching between the left and right stick. The monitor no longer requires stick movement to clear the previous stick's guides.
- Retained v1.2.1's patched SDL input pipeline and performance improvements.

## Downloads

- Windows x64: Intel and AMD PCs.
- Windows ARM64: ARM-based Windows PCs (cross-built; hardware validation pending).

SHA-256 checksums are included for both downloads.
'@
    # Use an explicit repository; no gh default-remote configuration needed.
    # Upload to a draft before making the public release visible.
    & gh release create $tag @assets --repo $githubRepo --title "VibeForge $tag - Visualizer Fix" --notes $notes --verify-tag --draft
    Assert-Exit 'Creating draft release and uploading assets'
    $json = & gh release view $tag --repo $githubRepo --json assets,isDraft,tagName
    Assert-Exit 'Verifying release assets'
    $draft = ($json | Out-String) | ConvertFrom-Json
    if (!$draft.isDraft -or $draft.tagName -ne $tag -or @($draft.assets).Count -ne 4) {
        throw 'Draft is not in the expected state. Review the GitHub release before publishing.'
    }
    foreach ($path in $assets) {
        $file = Get-Item -LiteralPath $path
        $matches = @($draft.assets | Where-Object { $_.name -ceq $file.Name -and [long]$_.size -eq $file.Length })
        if ($matches.Count -ne 1) { throw "Missing or incomplete release asset: $($file.Name)" }
    }
    & gh release edit $tag --repo $githubRepo --draft=false --latest
    Assert-Exit 'Making the verified draft release public'
    Write-Host "Published: https://github.com/$githubRepo/releases/tag/$tag" -ForegroundColor Green
    return
}

if (Test-Path -LiteralPath $final) { throw "Release directory already exists: $final. Move it aside before another release build." }
$parent = Split-Path -Parent $final
New-Item -ItemType Directory -Path $parent -Force | Out-Null
$stage = Join-Path $parent ('.v' + $version + '-staging-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null

try {
    Write-Host 'Running full targeted release validation and benchmark.' -ForegroundColor Cyan
    & (Join-Path $PSScriptRoot 'validate-vibeforge.ps1')
    Write-Host 'Running native binary architecture, libusb, CRT and XInput regression checks.' -ForegroundColor Cyan
    $nativeClasses = @('NativeBinaryArchitectureTests','BundledSdlLibusbNameTests','BundledSdlRuntimeImportsTests','SdlXInputHintNameTests')
    $filter = ($nativeClasses | ForEach-Object { "FullyQualifiedName~$_" }) -join '|'
    $nativeResults = Join-Path $repo ('publish_output\validation\native-v122-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $nativeResults -Force | Out-Null
    $oldEap = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        & dotnet test $testProject -c Release --no-build --filter $filter --results-directory $nativeResults --logger 'trx;LogFileName=native.trx' --logger 'console;verbosity=normal'
        Assert-Exit 'Native binary regression tests'
    }
    finally { $ErrorActionPreference = $oldEap }
    [xml]$trx = Get-Content -LiteralPath (Join-Path $nativeResults 'native.trx') -Raw
    $passed = @($trx.SelectNodes("//*[local-name()='UnitTestResult']") | Where-Object { $_.outcome -eq 'Passed' } | ForEach-Object { $_.testName })
    foreach ($class in $nativeClasses) {
        if (@($passed | Where-Object { $_ -like "*$class.*" }).Count -eq 0) { throw "Missing passing native test group: $class" }
    }

    Publish-VersionedPackage 'win-x64' $stage
    Publish-VersionedPackage 'win-arm64' $stage
    # Hash both final names and make sure the stamped source did not change.
    foreach ($runtime in @('win-x64','win-arm64')) {
        Assert-PackageChecksum (Join-Path $stage "VibeForge-$tag-$runtime.zip")
    }
    Assert-CleanReleaseSource
    if ((Get-Head) -ne $commit) { throw 'Git HEAD changed while packaging.' }
    $commit | Set-Content -LiteralPath (Join-Path $stage 'release-commit.txt') -Encoding Ascii
    # Promote both ZIPs, both checksums and the local provenance marker together.
    Move-Item -LiteralPath $stage -Destination $final
    Write-Host "Release packages verified: $final" -ForegroundColor Green
    Get-ChildItem -LiteralPath $final | Select-Object Name,Length
    Write-Host 'ARM64 binaries were cross-built and inspected; test on real ARM64 Windows before claiming hardware validation.'
}
catch {
    Write-Warning "Release packaging failed. No final release directory was created. Staging files, if any: $stage"
    throw
}
