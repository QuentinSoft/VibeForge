<p align="center">
  <img src="PadForge.App/Resources/VibeForge-icon.png" alt="VibeForge" width="100">
</p>

<h1 align="center">VibeForge</h1>
<p align="center"><strong>Precision controller tuning for Windows.</strong></p>
<p align="center">Free for non-commercial use · No account required · Local profiles</p>

VibeForge is an independent, controller-focused fork of [PadForge](https://github.com/hifihedgehog/PadForge). It gives you control over how your physical controller's analog input is processed before it reaches a virtual controller, with a particular focus on Rocket League.

## Features

- Independent left- and right-stick tuning with a live raw-input and processed-output monitor.
- Inner deadzones, outer boundaries, axis-specific tuning, and circle, square, and vertical hybrid output shapes.
- Linear and custom response curves, axis sensitivity, inversion, and anti-deadzone.
- Optional axis smoothing, jitter filtering, and anti-snapback.
- Temporary outer-edge settings activated by a selected controller button, with configurable duration and a preview in the monitor.
- Local profiles for switching between different tuning configurations, plus built-in Rocket League starting profiles.
- Xbox and PlayStation virtual controller output with HIDMaestro, and optional automatic physical-controller hiding through HidHide to help prevent double input.
- A built-in offline Rocket League setup and tuning guide.

Full precision tuning is designed for Xbox and PlayStation virtual outputs. Actual controller, driver and game compatibility may vary.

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

VibeForge includes **Balanced**, **Hybrid**, and **Drift-resistant** starting profiles. Start with Balanced, keep your current in-game Controller Deadzone, Dodge Deadzone, Steering Sensitivity and Aerial Sensitivity, and compare the results in Free Play before changing either layer.

Open **Settings → Rocket League guide** for a step-by-step explanation of the two deadzone layers, sensitivity, profile selection, stick cleanup, and troubleshooting.

VibeForge does not guarantee game compatibility, competitive eligibility or lower end-to-end input latency. If a game rejects virtual controllers or reports an anti-cheat issue, stop using the remapper and return to a supported setup.

## Build from source

On Windows, install the .NET 10 SDK (see [global.json](global.json)) and use PowerShell from the repository root:

```powershell
.\tools\release-vibeforge.ps1 -Runtime win-x64
```

The script runs the focused VibeForge validation suite and managed tuning benchmarks before packaging the release. Successful packages and SHA-256 files are written to `publish_output/`. The managed microbenchmarks measure the tuning pipeline, not controller-to-game latency.

The public release tag identifies the VibeForge release; inherited assembly version metadata may differ. The code uses WPF and .NET 10, retaining the upstream `PadForge.App` and `PadForge.Engine` project names. [BUILD.md](BUILD.md) contains inherited upstream technical reference material; some of its features and instructions may not apply to VibeForge.

## Feedback

Report reproducible problems or feature requests in this repository's **Issues** tab. Include the VibeForge release tag, Windows version, controller model, connection type, virtual output type, and steps to reproduce. Review any logs or images for private information before sharing them.

## License and credits

VibeForge is a modified, non-commercial fork of [PadForge by hifihedgehog and contributors](https://github.com/hifihedgehog/PadForge), which was originally based on [x360ce](https://github.com/x360ce/x360ce).

Modifications include the precision stick-processing pipeline, deadzone monitor, controller-focused user interface, blue VibeForge branding, automatic HidHide integration, local profile management, Rocket League presets and guide, and portable release tooling.

The fork is distributed under [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/). Original copyright and applicable third-party license notices are preserved in [LICENSE](LICENSE), also provided in the portable release. Individual bundled components retain their respective licenses.

VibeForge is not affiliated with or endorsed by PadForge, Rocket League, Psyonix, Epic Games, or controller manufacturers.
