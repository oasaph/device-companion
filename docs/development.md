# Development

Build, verify and investigate Hrebos Companion from source. For application usage, start with the [project README](../README.md). The [documentation index](README.md) links the other guides; [architecture](architecture.md) explains the code boundaries and [verification](verification.md) distinguishes recorded results from unverified behavior.

All command blocks below assume the **repository root** is the working directory. They are instructions, not a claim that the commands have been run on your machine.

## Prepare the toolchain

- Install the .NET SDK selected by [`global.json`](../global.json): **10.0.404**, with `latestPatch` roll-forward and prerelease SDKs disabled.
- Use an x64 Windows or Linux environment. The application uses Avalonia **12.2.1**. Windows targets `net10.0-windows`; Linux targets `net10.0`.
- Allow NuGet access for package restoration. [`NuGet.Config`](../NuGet.Config) defines the package source. App/verifier dependencies use `packages.Windows.lock.json` and `packages.Linux.lock.json` to prevent cross-platform restore races; Windows-only capture projects retain `packages.lock.json`. Commit intentional lockfile changes with dependency updates.
- Use a .NET 10-capable IDE if opening [`HrebosCompanion.sln`](../HrebosCompanion.sln). On Linux, use the project-specific scripts rather than building the solution's Windows-only capture tools.

Windows wrappers resolve `%USERPROFILE%\.dotnet\dotnet.exe` first, then `dotnet` on `PATH`, through [`tools/build/sdk.ps1`](../tools/build/sdk.ps1). When the local executable is selected, the resolver also sets `DOTNET_ROOT`. Linux wrappers use the executable in `HREBOS_DOTNET`, or `dotnet` on `PATH` when unset. The wrappers disable .NET CLI telemetry and ASP.NET certificate generation; they do not install the SDK or change the machine-wide `PATH`.

Self-contained publishing includes the .NET runtime, not every operating-system library. Linux needs the distribution's [.NET runtime dependencies](https://learn.microsoft.com/en-us/dotnet/core/install/linux-rhel) and [Avalonia desktop dependencies](https://docs.avaloniaui.net/docs/deployment/linux), including libX11, libICE, libSM and fontconfig. Device discovery loads `libudev.so.1`; opening folders uses `xdg-open`. Bash, `readlink`, GNU tar and gzip are needed by the Linux build/package workflow. Python 3 is needed only for the offline analyzers.

**Linux validation boundary:** the Linux application and verifier have been cross-compiled on Windows. Native RHEL/WSLg execution and physical Linux HID/evdev behavior remain unverified. Building an ELF executable or exercising the installer under Git Bash does not establish Linux runtime or hardware support. See [verification](verification.md) before planning device tests.

## Build on Windows

```powershell
# Build Release, publish self-contained win-x64 outputs and deploy to bin/.
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1

# Build without publishing or replacing deployed files.
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -NoDeploy

# Build Debug without deployment.
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Configuration Debug -NoDeploy
```

[`build.ps1`](../build.ps1) explicitly selects `HrebosPlatform=Windows`. Without `-NoDeploy`, it publishes `HrebosCompanion`, `BatteryCapture`, `OnlineCapture` and `PassiveCapture`, then copies their complete outputs into `bin/`. Exit the deployed companion through its tray **Exit** action before deployment; the script refuses to replace the running deployed app. Closing its window alone can leave it running.

For a reproducible Windows dependency restore with the selected SDK on `PATH`:

```powershell
dotnet restore HrebosCompanion.sln -p:HrebosPlatform=Windows --locked-mode
```

A locked restore is separate from the wrappers' normal implicit restore. Do not treat an ordinary build as proof that dependency resolution was locked.

## Build the Windows installer

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/windows/package.ps1 -Version 1.0.0
```

The script downloads WiX **5.0.2** and its matching UI extension into `artifacts/tools/` if absent (no global tool/PATH changes). It performs a locked, fresh, self-contained Release publish of the app only, then creates `artifacts/packages/HrebosCompanion-1.0.0-win-x64.msi`, a SHA-256 file and a payload manifest. Build on Windows with the SDK selected by `global.json` and NuGet access. Native WiX MSI validation remains enabled. No signing certificate is generated or trusted automatically.

The MSI is per-user, x64, with a fixed installation directory and Start menu shortcut. User data, startup preferences, drivers, protocol queries and capture utilities are outside the MSI payload. Setup uses standard WiX dialogs without a fabricated project license/EULA. Exit the app before install, repair, upgrade or uninstall; automatic Restart Manager shutdown is disabled to avoid interrupting a hardware operation. Turn off app-managed startup before uninstalling.

Release versions use MSI's three numeric fields: `major.minor.build` (major/minor ≤255, build ≤65535). Increment a field for every changed release. The upgrade-family GUID is permanent; ProductCode is stable for one version and changes across versions. Higher versions replace older ones within the install transaction, with rollback; downgrades are blocked. Do not distribute different payloads under the same release version. The package is unsigned until signed with an authorized publisher certificate using your release signing process.

In a clean Windows test account (the script refuses an existing install directory or shortcut):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/windows/verify-package.ps1 -Msi artifacts/packages/HrebosCompanion-1.0.0-win-x64.msi
# Optional upgrade/downgrade checks: also pass -PreviousMsi <older-version.msi>.
```

This installs, hashes every payload file, checks the Start menu target, deletes an installed DLL to prove repair, then uninstalls and verifies user-data preservation. It never launches the app or performs device I/O. It preserves app-managed startup and writes verbose MSI logs under `artifacts/installer-smoke/`. CI builds the MSI and runs this lifecycle check on Windows. Native app launch and interactive setup UI are separate manual checks.

## Build and package on Linux

```bash
# If needed, select an installed SDK executable for this shell.
# export HREBOS_DOTNET="$HOME/.local/share/hrebos-build/dotnet/dotnet"
# export DOTNET_ROOT="$HOME/.local/share/hrebos-build/dotnet"

bash build-linux.sh
bash tools/linux/package.sh
```

[`build-linux.sh`](../build-linux.sh) builds the verifier project and its application reference in Release, then publishes the app as self-contained `linux-x64`, with trimming and single-file publishing disabled. It does not build the capture projects or overwrite Windows `bin/`.

[`tools/linux/package.sh`](../tools/linux/package.sh) packages an existing publish directory; it does not rebuild. The archive includes the app folder, desktop/icon assets, user installer and narrowly scoped device-access installer/rules. Keep the complete app folder together when distributing either platform. Installation and permissions belong in [getting started](getting-started.md), not in build automation: do not run the GUI as root or silently grant device access during a build.

For locked restoration of the Linux verifier and its project reference, with the selected SDK on `PATH`:

```bash
dotnet restore tests/HrebosVerify/HrebosVerify.csproj -p:HrebosPlatform=Linux --locked-mode
```

## Find build outputs

[`Directory.Build.props`](../Directory.Build.props) separates platform outputs so Windows and Linux builds can share a checkout without sharing intermediate assets. Each app/verifier project selects a singular `RuntimeIdentifier` (`win-x64` or `linux-x64`); capture projects select `win-x64`. Ordinary builds now copy only that target's native dependencies rather than every package runtime. Builds remain framework-dependent; publish scripts explicitly produce self-contained deployments.

| Output | Location relative to the repository root |
| --- | --- |
| Build outputs | `artifacts/bin/<Windows-or-Linux>/<project>/<configuration>/<framework>/<runtime>/` |
| Intermediate outputs | `artifacts/obj/<Windows-or-Linux>/<project>/` |
| Windows published app | `artifacts/publish/HrebosCompanion/` |
| Windows published capture utilities | `artifacts/publish/BatteryCapture/`, `OnlineCapture/`, `PassiveCapture/` |
| Windows deployed app | `bin/HrebosCompanion.exe` |
| Windows Release verifier | `artifacts/bin/Windows/HrebosVerify/Release/net10.0-windows/win-x64/HrebosVerify.exe` |
| Linux published executable | `artifacts/publish/linux-x64/HrebosCompanion/HrebosCompanion` |
| Linux Release verifier | `artifacts/bin/Linux/HrebosVerify/Release/net10.0/linux-x64/HrebosVerify.dll` |
| Linux tar bundle | `artifacts/packages/HrebosCompanion-linux-x64.tar.gz` |

`artifacts/` and `bin/` are generated outputs, not durable documentation assets. The shared application lives in `src/HrebosCompanion`, and its verifier in `tests/HrebosVerify`. Device-specific implementations belong under `src/HrebosCompanion/Devices/<model>/`; shared UI and platform services do not. Code uses the `Hrebos` namespace and localization resources use `Hrebos.Localization.*`. The Osiris device name and legacy installation/data migration identifiers remain unchanged.

The directory cleanup updated solution/project references, build and verification scripts, CI and maintained documentation together. Windows solution build (including capture utilities) and Linux app/verifier cross-build passed with zero warnings/errors. The relocated Windows verifier passed 230 results; its production line coverage was 92.52%, above the 90% gate. All 159 local documentation link targets resolved. This cleanup did not deploy binaries, change device protocols or remove legacy installation/data migration support.

The subsequent namespace cutover renamed application/test declarations, capture-tool imports, PowerShell type references and localization resource logical names to `Hrebos`, without compatibility aliases. Windows solution and Linux cross-build passed with zero warnings/errors; 230 regression results passed and the Windows line-coverage gate remained above 90% (92.88%). Existing JSON data, Osiris device naming, legacy data-directory migration and startup ownership identifiers were retained. The four root build/verify wrappers remain the supported entry points; republish the complete application/capture binaries before using the updated discovery script with a deployed build.

### Remove regenerable build outputs

When no build, verifier or executable under `artifacts/` is running, these directories can be removed and regenerated:

```powershell
Remove-Item artifacts/bin, artifacts/obj, artifacts/publish -Recurse -Force
```

Keep the root `bin/` folder if you want the deployed app to remain runnable. Keep `artifacts/packages/` for release archives and the remaining `artifacts/` files/directories for screenshots and test evidence. Never use a blanket cleanup of `research/`, `captures/` or application user-data directories. The next build restores intermediates; publishing is required to recreate publish outputs. Old smoke-project output directories are not part of the current build.

The target-runtime cleanup removed old unscoped/Osiris builds, temporary smoke-project leftovers and all regenerable build/intermediate/publish trees. With fresh Windows solution and Linux app/verifier builds retained, the workspace measured **1.04 GB**, down from **14.16 GB** (decimal file sizes; about **13.12 GB reclaimed**). The existing deployed `bin/`, package archive, screenshots, test reports and research/captures were preserved. Both locked restores/builds passed with zero warnings/errors; 231 Windows results passed with 92.88% line coverage. Generated dependency manifests select only `win-x64` or `linux-x64`, with no multi-runtime asset trees. Future self-contained publishes will recreate their publish staging folders.

## Run regressions without a mouse

`HrebosVerify` is an **executable regression runner**, not a `dotnet test` adapter. Its friend-assembly access lets tests use production internals without recompiling production source or making those internals public.

```powershell
# Build and run the Windows verifier without device reads or settings writes.
powershell -NoProfile -ExecutionPolicy Bypass -File .\verify.ps1

# Use a verifier already built in the same configuration.
powershell -NoProfile -ExecutionPolicy Bypass -File .\verify.ps1 -NoBuild
```

```bash
# Build and run the Linux verifier without device reads or settings writes.
bash verify-linux.sh
```

Windows `verify.ps1` accepts `-Configuration Debug` or `Release` and `-NoBuild`. Linux `verify-linux.sh` always builds Release; it has no `--no-build` option. The default suites cover protocol/state logic, scripted transports, localization, history and platform-specific cases without requiring a physical mouse. They can exercise local filesystem and platform services; “nonhardware” does not mean “no operating-system effects.”

Add regression cases under [`tests/HrebosVerify/`](../tests/HrebosVerify/) and register new suites in [`Verify.cs`](../tests/HrebosVerify/Verify.cs). Keep portable parser/state cases available to both targets. Use [`ScriptedHidTransport.cs`](../tests/HrebosVerify/ScriptedHidTransport.cs) to exercise the real device driver with explicit report sequences; distinguish captured packets from synthesized fault cases. A passing scripted exchange is not a physical hardware result.

### Structured results and managed coverage

Each wrapper writes JSON and JUnit results under `artifacts/test-results/Windows/` or `artifacts/test-results/Linux/`. Named independent scenarios continue after a failure; suite setup/cleanup failures are reported separately. Any failure prevents optional hardware verification. Legacy suites remain aggregate results, so result counts are not assertion counts.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\verify.ps1 -Coverage
```

```bash
bash verify-linux.sh --coverage
```

Coverage restores the repository-pinned local `dotnet-coverage` tool and produces `coverage.cobertura.xml`. Only the production `HrebosCompanion` assembly is included; tests and third-party assemblies are excluded. Neither UI code nor difficult native wrappers are excluded to inflate the result. Coverage cannot be combined with live-read/hardware-write options. Override the result directory with `-ResultsDirectory` on Windows or `--results` on Linux.

The [CI workflow](../.github/workflows/verify.yml) restores locked dependencies, runs separate Windows and Ubuntu jobs, checks reports, and retains artifacts even on failure. Windows requires **90% production line coverage**; branch coverage is reported separately. Linux reports coverage without a percentage floor until a native run establishes its distinct platform baseline. Ubuntu verification is not RHEL/WSLg certification. A configured workflow is not evidence of a successful remote run.

Add independent cases with `TestCases.Run("area.behavior", action)`. Prefer captured packets or clearly labeled synthesized faults, explicit clocks, synchronization barriers, temporary storage and injected native boundaries. Headless Avalonia tests use real controls without registering the user's devices. A scripted syscall result proves application handling, not kernel behavior, physical HID access, cancellation, power-loss durability or screen-reader narration.

Validate the Windows target locally after collection:

```console
python tools/testing/check-results.py artifacts/test-results/Windows --minimum-line 90
```

The validator rejects failed/empty/inconsistent results even at full coverage. Its own isolated contract tests run with `python tools/testing/test_check_results.py`. The denominator remains the complete production assembly for the selected platform; native adapters and UI are not excluded.

## Keep hardware checks explicit

Close the companion or pause its live reader and close competing device tools before investigation. Linux additionally requires correctly scoped device permissions. Do not use elevated GUI execution as a workaround.

The read-only mode queries the actual device; it is not part of the default run:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\verify.ps1 -LiveRead
```

```bash
bash verify-linux.sh --live-read
```

The write mode is a separate, supervised operation:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\verify.ps1 -HardwareRoundtrip
```

```bash
bash verify-linux.sh --hardware-roundtrip
```

Both wrappers require the exact response `APPLY` before enabling the hardware roundtrip. It reads the current profile, changes to an adjacent DPI stage, verifies readback, then attempts restoration **only after the temporary change succeeds**. It compares the restored settings body with the original. The operation uses the production firmware, snapshot and backup guards. It does not test every DPI/polling value or power-cycle persistence.

Do not invoke the verifier binary's `--hardware-roundtrip` argument directly as a routine check: the consent prompt lives in the wrappers. If a write is uncertain, the runner stops rather than blindly retrying or restoring. Review the readable device state and saved backup before any further action. Keep this mode out of unattended CI. Current physical evidence and remaining gates are recorded in [verification](verification.md).

## Capture device evidence deliberately

The standalone capture executables are **Windows-only** and receiver-only. Build/deploy them with `build.ps1` before use, then launch the appropriate executable from `bin/` and follow its physical-action prompts. They write timestamped TSV sessions into `captures/` beside `bin/`.

Pause **Live updates** in Preferences (or exit the companion) before starting a capture, then restore your chosen state after the capture exits. The former `battery-ui-session.ps1` wrapper has been removed: maintained capture commands do not automate clicks or silently change persisted preferences. The SDK build/verify wrappers, capture utilities, offline analyzers, Linux installers and icon generator remain supported tools.

| Tool and source | Scope |
| --- | --- |
| `bin/PassiveCapture.exe` — [`PassiveCapture.cs`](../tools/capture/PassiveCapture.cs) | Read-only vendor-channel capture plus receiver-filtered Windows Raw Input. No output reports or injected input; physical clicks still affect applications. |
| `bin/BatteryCapture.exe` — [`BatteryCapture.cs`](../tools/capture/BatteryCapture.cs) | Battery-query replies and notifications during prompted charging transitions. Sends fixed read queries, not settings commands. |
| `bin/OnlineCapture.exe` — [`OnlineCapture.cs`](../tools/capture/OnlineCapture.cs) | Fixed ED online and battery queries during prompted power-off/on phases. A timeout is not proof that the mouse is offline. |
| [`discovery-read.ps1`](../tools/capture/discovery-read.ps1) | Five fixed firmware/settings/battery/identifier/button-table queries; no command scanning or configuration writes. |

The discovery script requires **PowerShell Core 7.6 or later running on .NET 10 or later**, not Windows PowerShell, because it loads `bin/HrebosCompanion.dll`:

```powershell
pwsh -NoProfile -File .\tools\capture\discovery-read.ps1
```

**Preserve existing evidence before running discovery:** this script overwrites `research/discovery-reads.json`; it does not choose a new timestamped filename. Its responses use 64-byte payloads. The capture TSV `report_rx` rows retain a 65-byte, zero-prefixed representation for historical analyzer compatibility. Do not confuse this serialized Windows-style framing with native Linux input framing.

[`If603CaptureSession`](../src/HrebosCompanion/Devices/If603/If603CaptureSession.cs) exposes only named read queries through the same backend/ownership path as the driver. Use that surface rather than reflection into private device members or adding arbitrary command bytes. Fixed read requests still transmit USB output reports; “read-only” here means no configuration mutation, not passive traffic.

## Analyze saved evidence offline

The Python analyzers do not open devices. These examples use existing capture filenames; substitute a newly completed capture when analyzing a new experiment:

```powershell
python tools/analysis/analyze-capture.py captures/passive-20261202-125647.tsv
python tools/analysis/analyze-battery.py captures/battery-20261202-131651.tsv
python tools/analysis/analyze-online.py captures/online-20261202-140318.tsv
python tools/analysis/analyze-undecoded.py
```

The first three scripts write or replace a `.summary.json` beside the input TSV. Preserve archived summaries when you need an unchanged historical result. [`analyze-undecoded.py`](../tools/analysis/analyze-undecoded.py) reads `captures/`, discovery/vendor evidence in `research/` and local Windows backups under `%LOCALAPPDATA%/HrebosCompanion/backups`; it writes or replaces `research/undecoded-byte-evidence.json`. It currently requires `LOCALAPPDATA` and is not an XDG-aware Linux backup analyzer. Review outputs for local device/backup details before sharing them.

Keep raw evidence in `research/` and `captures/`; link it from documentation rather than moving or relabeling it. Candidate fields and related-model vendor source are not verified IF-603 behavior. See the [capability ledger](CAPABILITIES.md) and [verification record](verification.md).

## Contribute localized messages

The embedded resources in [`src/HrebosCompanion/Localization/`](../src/HrebosCompanion/Localization/) are grouped by module: Core, Device, Shell, Views, Framework and the Desktop/HID/Input platform messages. Each module has `.en.json` and `.pt-BR.json` counterparts.

For a new or changed message:

1. Add the complete message under the same key in both languages. Keep keys unique across modules; empty or duplicate messages fail resource loading.
2. Preserve composite-format argument identities, such as `{0}` and `{1}`, in each translation. Translate whole messages instead of concatenating fragments that assume English word order.
3. Include accessible names, errors and confirmations, not only visible labels. Keep model IDs, USB bytes, persisted enum values and machine-readable report/CSV fields invariant.
4. Extend [`LocalizationTests.cs`](../tests/HrebosVerify/LocalizationTests.cs) when changing locale resolution or formatting behavior. The suite checks key parity, format parsing and placeholder identity as well as fallback behavior.
5. Check the affected real UI in both languages, including narrow layouts and accessibility names; automated resource parity does not establish visual fit or screen-reader behavior.

Adding another language also requires updating loading/selection in [`L.cs`](../src/HrebosCompanion/Localization/L.cs), persisted-language validation in [`InputProfiles.cs`](../src/HrebosCompanion/InputProfiles.cs), Preferences options in [`MainWindow.Preferences.cs`](../src/HrebosCompanion/MainWindow.Preferences.cs), and corresponding tests. Supplying another JSON file alone does not expose a new language. Preserve System language's display-language fallback and operating-system number/date formatting; explicit choices apply their own formatting culture at restart.

## Change application assets intentionally

The tracked icon is [`assets/osiris.ico`](../assets/osiris.ico). Regenerate it only when changing the artwork, using the existing Windows asset tool:

```powershell
powershell -NoProfile -File .\tools\assets\create-icon.ps1
```

For architectural changes, consult [architecture](architecture.md) before changing model selection, report framing or platform composition. For claims in user-facing documentation, consult [verification](verification.md) rather than inferring support from a successful build.
