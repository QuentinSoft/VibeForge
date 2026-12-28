<p align="center">
  <img src="PadForge.App/Resources/VibeForge-icon.png" alt="VibeForge" width="100">
</p>

<h1 align="center">VibeForge</h1>
<p align="center"><strong>Precision controller tuning for Windows.</strong></p>
<p align="center">Free for non-commercial use · No account required · Local profiles</p>

VibeForge is an independent, controller-focused fork of [PadForge](https://github.com/hifihedgehog/PadForge). It gives you control over how your physical controller's analog input is processed before it reaches a virtual controller, with a particular focus on Rocket League.

## Features

- Independent left- and right-stick tuning with a live raw-input and processed-output monitor and a local diagnostic sample exporter.
- Inner deadzones, outer boundaries, axis-specific tuning, and circle, square, and vertical hybrid output shapes.
- Six response curve presets, editable custom curves, axis sensitivity, inversion, and anti-deadzone.
- Optional axis smoothing, spatial center-deadzone smoothing, jitter filtering, and anti-snapback.
- Advanced three-point inner deadzone arm shaping and configurable diagonal stability.
- Independent permanent outer-edge settings and timed button overrides, which lock qualifying full-travel inputs to exact cardinal directions without changing interior inputs. Both modes use the same inward-fading monitor guides.
- Local profiles for switching between different tuning configurations, plus built-in Rocket League starting profiles.
- Xbox and PlayStation virtual controller output with HIDMaestro, and optional automatic physical-controller hiding through HidHide to help prevent double input.
- A built-in offline Rocket League setup and tuning guide.
- Custom primary, secondary, and tertiary colors for the app and stick monitor, plus a static lightbar color picker for assigned DualShock 4, DualSense, and DualSense Edge controllers.

Full precision tuning is designed for Xbox and PlayStation virtual outputs. Actual controller, driver and game compatibility may vary.

Outer-edge correction uses the calibrated input rim before inner-deadzone and response-curve processing. A qualifying contact overrides subsequent directional shaping; the configured maximum output still limits magnitude. Calibrate the physical stick boundary if it does not reach the full-travel rim.

## Download and setup

1. Open the **Releases** section of this GitHub repository and download the latest Windows x64 VibeForge ZIP and its matching SHA-256 checksum.
2. Extract the entire ZIP into a folder, then run `VibeForge.exe`.
3. Connect your controller, create an Xbox or PlayStation virtual controller, assign the physical controller, and follow any required driver installation prompts.
4. Start the engine and open the **Stick tuning** page to compare raw and processed input.
5. If you have duplicate input, open **Settings → Drivers** and configure HidHide. Use the automatic hiding option to hide the assigned physical controller while its virtual output is active. Disable automatic hiding or stop output to make the physical controller available again.

The Windows x64 package targets 64-bit Windows 10/11 and includes the .NET runtime. Driver installation can require administrator approval and a restart. Keep your existing controller software and driver settings in mind; avoid processing the same device through multiple remappers.

### Verify your download

In PowerShell, from the folder containing the downloaded ZIP and its checksum:

```powershell
$zip = Get-ChildItem -File 'VibeForge-win-x64-*.zip' | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
(Get-FileHash -LiteralPath $zip.FullName -Algorithm SHA256).Hash
Get-Content -LiteralPath "$($zip.FullName).sha256"
```

Compare the two hash values before running the application. The executable may be unsigned; the checksum helps check that the download matches the published archive, but does not replace code signing.

## Rocket League

VibeForge includes **Balanced**, **Hybrid**, and **Drift-resistant** starting profiles. Start with Balanced, keep your current in-game Controller Deadzone, Dodge Deadzone, Steering Sensitivity, Aerial Sensitivity and Free Look Deadzone (Controller), and compare the results in Free Play before changing either layer.

Open **Settings → Rocket League guide** for a step-by-step explanation of the two deadzone layers, sensitivity, profile selection, stick cleanup, and troubleshooting.

The monitor reports VibeForge processing, not the game's internal response. The current Rocket League transformations for all controller and camera settings have not been independently verified, so VibeForge does not offer a simulated game-response tab. The [Rocket Science deadzone visualizer](https://dz.rocketscience.fyi/) is a useful independent reference, not proof of the current game's complete input path.

### Verify Xbox virtual output

The portable ZIP contains a read-only XInput inspector. Open PowerShell in the extracted folder (in a source checkout, use the same filename under `tools\`):

```powershell
.\inspect-vibeforge-xinput.ps1 -List
.\inspect-vibeforge-xinput.ps1 -Slot 0 -Stick Left -ExpectedDirection Left -Summary
```

Choose the actual virtual controller's XInput slot from the list; 0 is an example. Hold the selected direction after the countdown. An exact left/right sample has the correct horizontal sign and a perpendicular raw axis of exactly 0. For up/down the corresponding horizontal axis must be exactly 0. A 1-degree diagonal tolerance is a diagnostic default only; it is not an in-game threshold. The optional `-MinMagnitude` can enforce a user-chosen minimum deflection, and `-CsvPath .\capture.csv` saves local raw samples and diagnostic criteria without overwriting an existing file.

These are sampled Windows reports, not a game simulation or a measurement of hardware polling rate or end-to-end delay. Native PlayStation virtual output is not available through XInput. Record the current game version and your settings, then compare actual behavior manually in Free Play.

VibeForge does not guarantee game compatibility, competitive eligibility or lower end-to-end input latency. If a game rejects virtual controllers or reports an anti-cheat issue, stop using the remapper and return to a supported setup.

## Build from source

On Windows, install the .NET 10 SDK (see [global.json](global.json)) and use PowerShell from the repository root:

```powershell
.\tools\release-vibeforge.ps1 -Runtime win-x64
```

The script runs the focused VibeForge validation suite and managed tuning benchmarks before packaging the release. Successful packages and SHA-256 files are written to `publish_output/`. The managed microbenchmarks measure the tuning pipeline, not controller-to-game latency.

The About page shows the VibeForge public version (1.2.3 for this release); inherited assembly identity is retained for compatibility.

The default release retains the inherited language set. For the optional smaller build with US/UK English and Dutch only, use:

```powershell
.\tools\release-vibeforge.ps1 -Runtime win-x64 -FocusedLocalization
```

Validation and publishing use the same language mode. The full source translations remain available, and the focused language picker shows only the bundled choices. Unsupported saved language selections fall back to English without overwriting the saved preference; a full build can use the original language again. For a faster local development build use `dotnet build .\PadForge.App\PadForge.App.csproj -c Release -p:VibeForgeFocusedLocales=true`.

The package script reports publish, archive, verification durations and size. The executable is already compressed, so the outer ZIP uses a faster compression level; pass `-OptimalZipCompression` to the release or package script for the size-first alternative. No validation is skipped. To measure existing-cache build times separately:

```powershell
.\tools\measure-vibeforge-build.ps1 -Runs 2
```

Add `-FocusedLocalization` to measure the smaller build or `-BinaryLog` for MSBuild diagnostics. Run times depend on cache state and hardware; a proper before/after comparison uses matching separate checkouts and build settings. Do not share binary logs without reviewing them for private information.

The code uses WPF and .NET 10, retaining the upstream `PadForge.App` and `PadForge.Engine` project names. [BUILD.md](BUILD.md) contains inherited upstream technical reference material; some of its features and instructions may not apply to VibeForge.

## Feedback

Report reproducible problems or feature requests in this repository's **Issues** tab. Include the VibeForge release tag, Windows version, controller model, connection type, virtual output type, and steps to reproduce. Review any logs or images for private information before sharing them.

## License and credits

VibeForge is a modified, non-commercial fork of [PadForge by hifihedgehog and contributors](https://github.com/hifihedgehog/PadForge), which was originally based on [x360ce](https://github.com/x360ce/x360ce).

Modifications include the precision stick-processing pipeline, deadzone monitor, controller-focused user interface, blue VibeForge branding, automatic HidHide integration, local profile management, Rocket League presets and guide, and portable release tooling.

The fork is distributed under [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/). Original copyright and applicable third-party license notices are preserved in [LICENSE](LICENSE), also provided in the portable release. Individual bundled components retain their respective licenses.

VibeForge is not affiliated with or endorsed by PadForge, Rocket League, Psyonix, Epic Games, or controller manufacturers.
