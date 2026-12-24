[CmdletBinding()]
param(
    [ValidateSet('Prepare','Package')]
    [string]$Mode = 'Prepare',
    [string]$NativeSource = 'C:\dev\VibeForge-SDL-dev076'
)

$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw 'This release workflow requires Windows.' }
$repo = Split-Path -Parent $PSScriptRoot
$version = '1.2.1'
$revision = 'SDL-3.5.0-a322fcfced-vibeforge-dev076'
$resources = Join-Path $repo 'PadForge.App\Resources\SDL3'
$patch = Join-Path $PSScriptRoot 'native-patches\dev076-sdl-ble-watcher.patch'
$project = Join-Path $repo 'PadForge.App\PadForge.App.csproj'
$testProject = Join-Path $repo 'PadForge.Tests\PadForge.Tests.csproj'
$versionFile = Join-Path $repo 'PadForge.App\Services\UpdateService.cs'
$versionTest = Join-Path $repo 'PadForge.Tests\Dev040OptimizationTests.cs'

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

function Install-Sdl([string]$From, [string]$Arch, [int]$Machine) {
    Assert-PatchedSdl $From $Machine
    $target = Join-Path $resources "$Arch\SDL3.dll"
    $backup = Join-Path $NativeSource "release-backups\$Arch\SDL3.dll"
    if (!(Test-Path -LiteralPath $target -PathType Leaf)) { throw "Missing original SDL DLL: $target" }
    if ((Get-Hash $From) -ne (Get-Hash $target)) {
        if (!(Test-Path -LiteralPath $backup)) {
            New-Item -ItemType Directory -Path (Split-Path -Parent $backup) -Force | Out-Null
            Copy-Item -LiteralPath $target -Destination $backup
        }
        Copy-Item -LiteralPath $From -Destination $target -Force
    }
    if ((Get-Hash $From) -ne (Get-Hash $target)) { throw "Copy verification failed: $target" }
    Write-Host "$Arch SDL SHA-256: $(Get-Hash $target)"
}

function Set-Utf8Text([string]$Path, [string]$Text) {
    $bytes = [IO.File]::ReadAllBytes($Path)
    $bom = $bytes.Length -ge 3 -and $bytes[0] -eq 239 -and $bytes[1] -eq 187 -and $bytes[2] -eq 191
    $encoding = [Text.UTF8Encoding]::new($bom)
    [IO.File]::WriteAllText($Path, $Text, $encoding)
}

function Get-VersionChange {
    $text = [IO.File]::ReadAllText($versionFile)
    $regex = [regex]'(internal\s+const\s+string\s+VibeForgeReleaseVersion\s*=\s*")(1\.2\.[01])(";)' 
    $matches = $regex.Matches($text)
    if ($matches.Count -ne 1) {
        throw 'Expected exactly one VibeForgeReleaseVersion of 1.2.0 or 1.2.1. Inspect UpdateService.cs.'
    }
    $new = $regex.Replace($text, '${1}1.2.1${3}')
    $test = [IO.File]::ReadAllText($versionTest)
    $testNew = $test -replace '(Assert\.Equal\(\s*")1\.2\.0("\s*,\s*BuildIdentity\.VibeForgeReleaseVersion\s*\))', '${1}1.2.1${2}'
    $testNew = $testNew -replace '(Assert\.StartsWith\(\s*")1\.2\.0("\s*,\s*BuildIdentity\.VibeForgeDisplay\s*\))', '${1}1.2.1${2}'
    return @{ OldVersion=$text; NewVersion=$new; OldTest=$test; NewTest=$testNew }
}

function Get-VsTools {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (!(Test-Path -LiteralPath $vswhere)) { throw 'Visual Studio Installer was not found.' }
    $vs = & $vswhere -latest -products '*' -version '[17.0,18.0)' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 Microsoft.VisualStudio.Component.VC.Tools.ARM64 -property installationPath | Select-Object -First 1
    if (!$vs) {
        throw 'Install MSVC v143 ARM64/ARM64EC build tools (Latest) in Visual Studio Installer > Build Tools 2022 > Modify > Individual components.'
    }
    $msvcRoot = Join-Path $vs 'VC\Tools\MSVC'
    $tool = Get-ChildItem -LiteralPath $msvcRoot -Directory | Sort-Object { [version]$_.Name } -Descending |
        Where-Object { (Test-Path (Join-Path $_.FullName 'bin\Hostx64\arm64\cl.exe')) -and
                       (Test-Path (Join-Path $_.FullName 'bin\Hostx64\x64\dumpbin.exe')) } |
        Select-Object -First 1
    if (!$tool) { throw 'No installed MSVC ARM64 cross compiler found.' }
    return @{Vs=$vs; Dumpbin=(Join-Path $tool.FullName 'bin\Hostx64\x64\dumpbin.exe'); Lib=(Join-Path $tool.FullName 'bin\Hostx64\x64\lib.exe')}
}

function Build-ArmSdl {
    $vs = Get-VsTools
    $cmakeCommand = Get-Command cmake.exe -ErrorAction SilentlyContinue
    $cmake = if ($cmakeCommand) { $cmakeCommand.Source } else { Join-Path $vs.Vs 'Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe' }
    if (!(Test-Path -LiteralPath $cmake)) { throw 'CMake is missing.' }

    $header = Join-Path $NativeSource 'deps\libusb\include\libusb.h'
    if (!(Test-Path -LiteralPath $header)) { throw "The libusb SDK header used for the x64 build is missing: $header" }
    $armUsb = Join-Path $resources 'arm64\libusb-1.0.dll'
    Assert-Image $armUsb 0xAA64

    # Use the exact libusb runtime already bundled for ARM64, rather than a
    # new runtime or an x64 import library. Generate its ARM64 import library
    # from its named exports. SDL loads this runtime dynamically.
    $work = Join-Path $NativeSource 'deps\libusb-arm64-import'
    New-Item -ItemType Directory -Path $work -Force | Out-Null
    $exportText = (& $vs.Dumpbin /nologo /exports $armUsb | Out-String)
    Assert-Exit 'Reading the bundled ARM64 libusb exports'
    $symbols = @([regex]::Matches($exportText, '(?m)^\s*\d+\s+[0-9A-Fa-f]+\s+[0-9A-Fa-f]+\s+(libusb_[A-Za-z0-9_]+)\b') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
    $libusbSource = Get-Content -LiteralPath (Join-Path $NativeSource 'src\misc\SDL_libusb.c') -Raw
    $required = @([regex]::Matches($libusbSource, '(?m)^\s*LOAD_LIBUSB_SYMBOL\([^\r\n]+,\s*([A-Za-z0-9_]+)\)\s*$') |
        ForEach-Object { 'libusb_' + $_.Groups[1].Value } | Sort-Object -Unique)
    $missing = @($required | Where-Object { $_ -notin $symbols })
    if ($required.Count -lt 20 -or $symbols.Count -lt 20 -or $missing.Count -gt 0) {
        throw "The existing ARM64 libusb DLL's exports do not match SDL's expected API. Missing: $($missing -join ', ')"
    }
    $def = Join-Path $work 'libusb-1.0.def'
    $import = Join-Path $work 'libusb-1.0.lib'
    (@('LIBRARY libusb-1.0.dll','EXPORTS') + @($symbols | ForEach-Object { "    $_" })) | Set-Content -LiteralPath $def -Encoding Ascii
    & $vs.Lib /NOLOGO "/DEF:$def" /MACHINE:ARM64 "/OUT:$import"
    Assert-Exit 'Creating ARM64 libusb import library'
    if (!(Test-Path -LiteralPath $import -PathType Leaf)) { throw "Missing generated import library: $import" }

    $build = Join-Path $NativeSource 'build-arm64-v121'
    $cmakeArgs = @(
        '-S', $NativeSource, '-B', $build, '-G', 'Visual Studio 17 2022', '-A', 'ARM64',
        "-DCMAKE_GENERATOR_INSTANCE=$($vs.Vs)", "-DCMAKE_DUMPBIN=$($vs.Dumpbin)",
        '-DSDL_SHARED=ON', '-DSDL_STATIC=OFF', '-DSDL_TESTS=OFF',
        '-DSDL_HIDAPI_LIBUSB=ON', '-DSDL_HIDAPI_LIBUSB_SHARED=ON', '-DSDL_XINPUT_PADDLES=ON',
        "-DLibUSB_INCLUDE_PATH=$(Split-Path -Parent $header)", "-DLibUSB_LIBRARY=$import",
        "-DSDL_REVISION=$revision"
    )
    & $cmake @cmakeArgs
    Assert-Exit 'ARM64 SDL configuration'
    $config = Get-Content -LiteralPath (Join-Path $build 'include-config-release\build_config\SDL_build_config.h') -Raw
    foreach ($pattern in @('#define\s+SDL_LIBUSB_DYNAMIC\s+"libusb-1\.0\.dll"', '#define\s+SDL_JOYSTICK_BLE\s+1', '#define\s+SDL_JOYSTICK_XINPUT_PADDLES\s+1', '#define\s+SDL_JOYSTICK_HIDAPI\s+1')) {
        if ($config -notmatch $pattern) { throw "Required controller support is missing in ARM64 configuration: $pattern" }
    }
    & $cmake --build $build --config Release --target SDL3-shared --parallel
    Assert-Exit 'ARM64 SDL build'
    $armSdl = Join-Path $build 'Release\SDL3.dll'
    Assert-PatchedSdl $armSdl 0xAA64
    Install-Sdl $armSdl 'arm64' 0xAA64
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
Get-Item -LiteralPath $project,$testProject,$patch | Out-Null

if ($Mode -eq 'Prepare') {
    # Verify the exact tested patch is already present in the native source.
    # This never reapplies it or updates to an unrelated SDL revision.
    $absolutePatch = (Get-Item -LiteralPath $patch).FullName
    Push-Location $NativeSource
    try {
        & git apply --reverse --check $absolutePatch
        Assert-Exit 'Checking that the tested DEV076 SDL patch is applied'
    }
    finally { Pop-Location }

    $changes = Get-VersionChange
    $x64 = Join-Path $NativeSource 'build-x64\Release\SDL3.dll'
    Assert-PatchedSdl $x64 0x8664
    Assert-Image (Join-Path $resources 'x64\libusb-1.0.dll') 0x8664

    # Build ARM64 first; do not change app version if native compilation fails.
    Build-ArmSdl
    Install-Sdl $x64 'x64' 0x8664
    if ($changes.NewVersion -ne $changes.OldVersion) { Set-Utf8Text $versionFile $changes.NewVersion }
    if ($changes.NewTest -ne $changes.OldTest) { Set-Utf8Text $versionTest $changes.NewTest }
    Write-Host 'Both native DLLs verified. VibeForge public version prepared as 1.2.1.' -ForegroundColor Green
    Write-Host 'Review git status, commit the intended changes, then run -Mode Package.'
    & git -C $repo status --short
    Assert-Exit 'Checking Git status'
    return
}

# Do not publish a version that contains unstamped or differently-versioned
# managed sources. Unrelated untracked local files are not included here.
Assert-PatchedSdl (Join-Path $resources 'x64\SDL3.dll') 0x8664
Assert-PatchedSdl (Join-Path $resources 'arm64\SDL3.dll') 0xAA64
$versionSource = [IO.File]::ReadAllText($versionFile)
if ($versionSource -notmatch 'VibeForgeReleaseVersion\s*=\s*"1\.2\.1"') { throw 'Run -Mode Prepare first.' }
$dirty = @(& git -C $repo status --porcelain --untracked-files=no)
Assert-Exit 'Checking release source provenance'
if ($dirty.Count -gt 0) { throw "Commit your intended tracked changes before packaging: $($dirty -join '; ')" }
foreach ($file in @('tools/build-vibeforge-v1.2.1.ps1','tools/native-patches/dev076-sdl-ble-watcher.patch','tools/native-patches/.gitattributes')) {
    & git -C $repo ls-files --error-unmatch $file | Out-Null
    Assert-Exit "Checking release provenance file $file"
}

$final = Join-Path $repo "publish_output\releases\v$version"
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
    $nativeResults = Join-Path $repo ('publish_output\validation\native-v121-' + [guid]::NewGuid().ToString('N'))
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
    # Promote the two ZIPs and checksums together, only after both succeeded.
    Move-Item -LiteralPath $stage -Destination $final
    Write-Host "Release packages verified: $final" -ForegroundColor Green
    Get-ChildItem -LiteralPath $final | Select-Object Name,Length
    Write-Host 'ARM64 binaries were cross-built and inspected; test on real ARM64 Windows before claiming hardware validation.'
}
catch {
    Write-Warning "Release packaging failed. No final release directory was created. Staging files, if any: $stage"
    throw
}
