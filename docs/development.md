# Development

Build, verify and investigate Device Companion from source. For application usage, start with the [project README](../README.md). The [documentation index](README.md) links the other guides; [architecture](architecture.md) explains the code boundaries and [verification](verification.md) distinguishes recorded results from unverified behavior.

All command blocks below assume the **repository root** is the working directory. They are instructions, not a claim that the commands have been run on your machine.

## Prepare the toolchain

- Install the .NET SDK selected by [`global.json`](../global.json): **10.0.404**, with `latestPatch` roll-forward and prerelease SDKs disabled.
- Use an x64 Windows or Linux environment. The application uses Avalonia **12.2.1**. Windows targets `net10.0-windows`; Linux targets `net10.0`.
- Allow NuGet access for package restoration. [`NuGet.Config`](../NuGet.Config) defines the package source. App/verifier dependencies use `packages.Windows.lock.json` and `packages.Linux.lock.json` to prevent cross-platform restore races; Windows-only capture projects retain `packages.lock.json`. Commit intentional lockfile changes with dependency updates.
- Use a .NET 10-capable IDE if opening [`DeviceCompanion.sln`](../DeviceCompanion.sln). On Linux, use the project-specific scripts rather than building the solution's Windows-only capture tools.

Windows wrappers resolve `%USERPROFILE%\.dotnet\dotnet.exe` first, then `dotnet` on `PATH`, through [`tools/build/sdk.ps1`](../tools/build/sdk.ps1). When the local executable is selected, the resolver also sets `DOTNET_ROOT`. Linux wrappers use the executable in `DEVICE_DOTNET`, or `dotnet` on `PATH` when unset. The wrappers disable .NET CLI telemetry and ASP.NET certificate generation; they do not install the SDK or change the machine-wide `PATH`.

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

[`build.ps1`](../build.ps1) explicitly selects `DevicePlatform=Windows`. Without `-NoDeploy`, it publishes `DeviceCompanion`, `BatteryCapture`, `OnlineCapture` and `PassiveCapture`, then copies their complete outputs into `bin/`. Exit the deployed companion through its tray **Exit** action before deployment; the script refuses to replace the running deployed app. Closing its window alone can leave it running.

For a reproducible Windows dependency restore with the selected SDK on `PATH`:

```powershell
dotnet restore DeviceCompanion.sln -p:DevicePlatform=Windows --locked-mode
```

A locked restore is separate from the wrappers' normal implicit restore. Do not treat an ordinary build as proof that dependency resolution was locked.

## Build the Windows installer

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/windows/package.ps1 -Version 2.0.0
```

The script downloads WiX **5.0.2** and its matching UI extension into `artifacts/tools/` if absent (no global tool/PATH changes). It performs a locked, fresh, self-contained Release publish of the app only, then creates `artifacts/packages/DeviceCompanion-2.0.0-win-x64.msi`, a SHA-256 file and a payload manifest. `LICENSE`, `THIRD-PARTY-NOTICES.md` and `SOURCE.md` are copied into the payload before the file list is built, so they install with the application. The same run writes the corresponding-source archive `artifacts/packages/DeviceCompanion-2.0.0-source.zip` through [`tools/package/source-archive.ps1`](../tools/package/source-archive.ps1). Build on Windows with the SDK selected by `global.json` and NuGet access. Native WiX MSI validation remains enabled. No signing certificate is generated or trusted automatically.

The MSI is per-user, x64, with a fixed installation directory and Start menu shortcut. User data, startup preferences, drivers, protocol queries and capture utilities are outside the MSI payload. Setup uses standard WiX dialogs: the AGPL text, third-party notices and source offer install as files, so there is no click-through EULA and no fabricated license agreement. Every binary release must ship the matching `DeviceCompanion-<version>-source.zip` or `DeviceCompanion-<version>-source.tar.gz`; see [SOURCE.md](../SOURCE.md). Exit the app before install, repair, upgrade or uninstall; automatic Restart Manager shutdown is disabled to avoid interrupting a hardware operation. Turn off app-managed startup before uninstalling.

Release versions use MSI's three numeric fields: `major.minor.build` (major/minor ≤255, build ≤65535). Increment a field for every changed release. The upgrade-family GUID is permanent; ProductCode is stable for one version and changes across versions. Higher versions replace older ones within the install transaction, with rollback; downgrades are blocked. Do not distribute different payloads under the same release version. The package is unsigned until signed with an authorized publisher certificate using your release signing process.

In a clean Windows test account (the script refuses an existing install directory or shortcut):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/windows/verify-package.ps1 -Msi artifacts/packages/DeviceCompanion-2.0.0-win-x64.msi
# Optional upgrade/downgrade checks: also pass -PreviousMsi <older-version.msi>.
```

This installs, hashes every payload file, checks the Start menu target, deletes an installed DLL to prove repair, then uninstalls and verifies user-data preservation. It never launches the app or performs device I/O. It preserves app-managed startup and writes verbose MSI logs under `artifacts/installer-smoke/`. CI builds the MSI and runs this lifecycle check on Windows. Native app launch and interactive setup UI are separate manual checks.

## Build and package on Linux

```bash
# If needed, select an installed SDK executable for this shell.
# export DEVICE_DOTNET="$HOME/.local/share/device-build/dotnet/dotnet"
# export DOTNET_ROOT="$HOME/.local/share/device-build/dotnet"

bash build-linux.sh
bash tools/linux/package.sh 2.0.0
```

[`build-linux.sh`](../build-linux.sh) builds the verifier project and its application reference in Release, then publishes the app as self-contained `linux-x64`, with trimming and single-file publishing disabled. It does not build the capture projects or overwrite Windows `bin/`.

[`tools/linux/package.sh`](../tools/linux/package.sh) requires a version argument and packages an existing publish directory; it does not rebuild. The archive includes the app folder, desktop/icon assets, user installer, narrowly scoped device-access installer/rules and the installed `LICENSE`, `THIRD-PARTY-NOTICES.md` and `SOURCE.md`; it then writes the corresponding-source archive `artifacts/packages/DeviceCompanion-<version>-source.tar.gz` through [`tools/package/source-archive.sh`](../tools/package/source-archive.sh). Keep the complete app folder together when distributing either platform. Installation and permissions belong in [getting started](getting-started.md), not in build automation: do not run the GUI as root or silently grant device access during a build.

[`tools/linux/package-native.sh`](../tools/linux/package-native.sh) builds `.deb` and `.rpm` installers from the same publish directory with `dpkg-deb` and `rpmbuild`; it does not rebuild the app or write the source archive. [`tools/linux/verify-package.sh`](../tools/linux/verify-package.sh) checks their metadata, required paths, desktop entry, device rules and that both payloads are byte-identical. The release workflow runs both on its `ubuntu-24.04` job after installing `rpm` and `cpio`; no container or extra runtime is involved. Both packages install `/opt/device-companion`, `/usr/bin/device-companion`, the desktop entry, the icon and the scoped udev rule.

Package-manager channels beyond these release assets are planned in [Linux distribution](linux-distribution.md); none is implemented or tested on a pristine distribution.

For locked restoration of the Linux verifier and its project reference, with the selected SDK on `PATH`:

```bash
dotnet restore tests/DeviceCompanionVerify/DeviceCompanionVerify.csproj -p:DevicePlatform=Linux --locked-mode
```

## Find build outputs

[`Directory.Build.props`](../Directory.Build.props) separates platform outputs so Windows and Linux builds can share a checkout without sharing intermediate assets. Each app/verifier project selects a singular `RuntimeIdentifier` (`win-x64` or `linux-x64`); capture projects select `win-x64`. Ordinary builds now copy only that target's native dependencies rather than every package runtime. Builds remain framework-dependent; publish scripts explicitly produce self-contained deployments.

| Output | Location relative to the repository root |
| --- | --- |
| Build outputs | `artifacts/bin/<Windows-or-Linux>/<project>/<configuration>/<framework>/<runtime>/` |
| Intermediate outputs | `artifacts/obj/<Windows-or-Linux>/<project>/` |
| Windows published app | `artifacts/publish/DeviceCompanion/` |
| Windows published capture utilities | `artifacts/publish/BatteryCapture/`, `OnlineCapture/`, `PassiveCapture/` |
| Windows deployed app | `bin/DeviceCompanion.exe` |
| Windows Release verifier | `artifacts/bin/Windows/DeviceCompanionVerify/Release/net10.0-windows/win-x64/DeviceCompanionVerify.exe` |
| Linux published executable | `artifacts/publish/linux-x64/DeviceCompanion/DeviceCompanion` |
| Linux Release verifier | `artifacts/bin/Linux/DeviceCompanionVerify/Release/net10.0/linux-x64/DeviceCompanionVerify.dll` |
| Linux tar bundle | `artifacts/packages/DeviceCompanion-<version>-linux-x64.tar.gz` |
| Corresponding source | `artifacts/packages/DeviceCompanion-<version>-source.zip` or `.tar.gz` |

`artifacts/` and `bin/` are generated outputs, not durable documentation assets. The shared application lives in `src/DeviceCompanion`, and its verifier in `tests/DeviceCompanionVerify`. Device-specific implementations belong under `src/DeviceCompanion/Devices/<model>/`; shared UI and platform services do not. Code uses the `DeviceCompanion` namespace and localization resources use `DeviceCompanion.Localization.*`. Only the physical device identity (`If603Definition.Id` persisted in battery history, `Manufacturer`), the OS-level data/startup migration identifiers and the previous `HrebosCompanion` install paths keep that name; they are compatibility facts, not the project identity.

Historical note before the 2.0.0 rename: the directory cleanup updated solution/project references, build and verification scripts, CI and maintained documentation together. Windows solution build (including capture utilities) and Linux app/verifier cross-build passed with zero warnings/errors. The relocated Windows verifier passed 230 results; its production line coverage was 92.52%, above the 90% gate. All 159 local documentation link targets resolved. This cleanup did not deploy binaries, change device protocols or remove legacy installation/data migration support.

Historical note: the earlier namespace cutover renamed application/test declarations, capture-tool imports, PowerShell type references and localization resource logical names to the then-current product namespace without compatibility aliases. Windows solution and Linux cross-build passed with zero warnings/errors; 230 regression results passed and the Windows line-coverage gate remained above 90% (92.88%). Persisted JSON data, the device's vendor naming, data-directory migration and startup ownership identifiers were retained. The 2.0.0 rename superseded that namespace and product identity; see [verification](verification.md). The four root build/verify wrappers remain the supported entry points; republish the complete application/capture binaries before using the updated discovery script with a deployed build.

### Remove regenerable build outputs

When no build, verifier or executable under `artifacts/` is running, these directories can be removed and regenerated:

```powershell
Remove-Item artifacts/bin, artifacts/obj, artifacts/publish -Recurse -Force
```

Keep the root `bin/` folder if you want the deployed app to remain runnable. Keep `artifacts/packages/` for release archives and the remaining `artifacts/` files/directories for screenshots and test evidence. Never use a blanket cleanup of `research/`, `captures/` or application user-data directories. The next build restores intermediates; publishing is required to recreate publish outputs. Old smoke-project output directories are not part of the current build.

The target-runtime cleanup removed old unscoped/Osiris builds, temporary smoke-project leftovers and all regenerable build/intermediate/publish trees. With fresh Windows solution and Linux app/verifier builds retained, the workspace measured **1.04 GB**, down from **14.16 GB** (decimal file sizes; about **13.12 GB reclaimed**). The existing deployed `bin/`, package archive, screenshots, test reports and research/captures were preserved. Both locked restores/builds passed with zero warnings/errors; 231 Windows results passed with 92.88% line coverage. Generated dependency manifests select only `win-x64` or `linux-x64`, with no multi-runtime asset trees. Future self-contained publishes will recreate their publish staging folders.

## Run regressions without a mouse

`DeviceCompanionVerify` is an **executable regression runner**, not a `dotnet test` adapter. Its friend-assembly access lets tests use production internals without recompiling production source or making those internals public.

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

Add regression cases under [`tests/DeviceCompanionVerify/`](../tests/DeviceCompanionVerify/) and register new suites in [`Verify.cs`](../tests/DeviceCompanionVerify/Verify.cs). Keep portable parser/state cases available to both targets. Use [`ScriptedHidTransport.cs`](../tests/DeviceCompanionVerify/ScriptedHidTransport.cs) to exercise the real device driver with explicit report sequences; distinguish captured packets from synthesized fault cases. A passing scripted exchange is not a physical hardware result.

## Work on device profiles

Two contribution paths share one validator, `DeviceConfigLoader.Parse`, used by startup, the regression suite and the CI gate.

**Built-in profile.** Add or edit `devices/<name>.json` and, when the protocol changes, its compiled codec under `Devices/`. The config is embedded by [`DeviceCompanion.csproj`](../src/DeviceCompanion/DeviceCompanion.csproj) and loaded by `DeviceConfigCatalog`; a broken resource fails startup with the resource name and reason. Protocol values are exactly `builtin.if603` and `builtin.g535`. Built-ins keep their persisted IDs, so a rename would orphan history.

**Read-only descriptor.** Add a `descriptor.v1` file to the data directory (or a temporary directory in tests). It declares USB identity, one query and one reply layout; it cannot write settings, observe input or execute code. See [device plugins](device-plugins.md) for the schema and limits.

Validate the repository configs without HID or Avalonia:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\verify.ps1 -ValidateConfigs
```

```bash
bash verify-linux.sh --validate-configs
```

Both commands build the verifier and run `--validate-device-configs devices`, which parses every top-level JSON file with `allowBuiltIn: true` and exits non-zero on the first failure. CI runs the same commands. A `device-config.repo` regression also validates the repository copy before CI.

Tests for descriptors need no hardware: `ConfigTests` covers schema rejections and loader limits, `PluginProtocolTests` drives `DescriptorSession` with a scripted `IHidBackend` (exact payloads, one write per poll, timeout/offline/recovery, admission, shadowing), and the shell tests compose a pointer, an audio device and a keyboard descriptor through `TestHosts`. Preserve those three properties in a plugin change: read-only, exactly one declared write per poll, and no path from descriptor content to a file, process or assembly.

Screenshots for the documentation use real application states:

```powershell
powershell -NoProfile -File .\tools\assets\capture-window.ps1 -Title 'Device Companion' -Output docs/images/overview-dark.png
powershell -NoProfile -File .\tools\assets\capture-window.ps1 -Title 'Device Companion' -Output docs/images/overview-light.png
powershell -NoProfile -File .\tools\assets\capture-window.ps1 -Title 'Device Companion' -Output docs/images/input-tester.png
powershell -NoProfile -File .\tools\assets\capture-window.ps1 -Title 'Device Companion' -Output docs/images/device-support.png
```

The tray strip is rendered from the application's own control (`--render-tray-strip` on the verifier), and the social card is composed from a real screenshot:

```powershell
powershell -NoProfile -File .\tools\assets\create-social-preview.ps1 -Screenshot docs/images/overview-dark.png -Output docs/images/social-preview.png
```

### Structured results and managed coverage

Each wrapper writes JSON and JUnit results under `artifacts/test-results/Windows/` or `artifacts/test-results/Linux/`. Named independent scenarios continue after a failure; suite setup/cleanup failures are reported separately. Any failure prevents optional hardware verification. Legacy suites remain aggregate results, so result counts are not assertion counts.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\verify.ps1 -Coverage
```

```bash
bash verify-linux.sh --coverage
```

Coverage restores the repository-pinned local `dotnet-coverage` tool and produces `coverage.cobertura.xml`. Only the production `DeviceCompanion` assembly is included; tests and third-party assemblies are excluded. Neither UI code nor difficult native wrappers are excluded to inflate the result. Coverage cannot be combined with live-read/hardware-write options. Override the result directory with `-ResultsDirectory` on Windows or `--results` on Linux.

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

The discovery script requires **PowerShell Core 7.6 or later running on .NET 10 or later**, not Windows PowerShell, because it loads `bin/DeviceCompanion.dll`:

```powershell
pwsh -NoProfile -File .\tools\capture\discovery-read.ps1
```

**Preserve existing evidence before running discovery:** this script overwrites `research/discovery-reads.json`; it does not choose a new timestamped filename. Its responses use 64-byte payloads. The capture TSV `report_rx` rows retain a 65-byte, zero-prefixed representation for historical analyzer compatibility. Do not confuse this serialized Windows-style framing with native Linux input framing.

[`If603CaptureSession`](../src/DeviceCompanion/Devices/If603/If603CaptureSession.cs) exposes only named read queries through the same backend/ownership path as the driver. Use that surface rather than reflection into private device members or adding arbitrary command bytes. Fixed read requests still transmit USB output reports; “read-only” here means no configuration mutation, not passive traffic.

## Analyze saved evidence offline

The Python analyzers do not open devices. These examples use existing capture filenames; substitute a newly completed capture when analyzing a new experiment:

```powershell
python tools/analysis/analyze-capture.py captures/passive-20261202-125647.tsv
python tools/analysis/analyze-battery.py captures/battery-20261202-131651.tsv
python tools/analysis/analyze-online.py captures/online-20261202-140318.tsv
python tools/analysis/analyze-undecoded.py
```

The first three scripts write or replace a `.summary.json` beside the input TSV. Preserve archived summaries when you need an unchanged historical result. [`analyze-undecoded.py`](../tools/analysis/analyze-undecoded.py) reads `captures/`, discovery/vendor evidence in `research/` and local Windows backups under `%LOCALAPPDATA%/DeviceCompanion/backups`, falling back to the predecessor `%LOCALAPPDATA%/HrebosCompanion/backups` when the new folder does not exist; it writes or replaces `research/undecoded-byte-evidence.json`. It currently requires `LOCALAPPDATA` and is not an XDG-aware Linux backup analyzer. Review outputs for local device/backup details before sharing them.

Keep raw evidence in `research/` and `captures/`; link it from documentation rather than moving or relabeling it. Candidate fields and related-model vendor source are not verified IF-603 behavior. See the [capability ledger](CAPABILITIES.md) and [verification record](verification.md).

## Contribute localized messages

The embedded resources in [`src/DeviceCompanion/Localization/`](../src/DeviceCompanion/Localization/) are grouped by module: Core, Device, Shell, Views, Framework and the Desktop/HID/Input platform messages. Each module has `.en.json` and `.pt-BR.json` counterparts.

For a new or changed message:

1. Add the complete message under the same key in both languages. Keep keys unique across modules; empty or duplicate messages fail resource loading.
2. Preserve composite-format argument identities, such as `{0}` and `{1}`, in each translation. Translate whole messages instead of concatenating fragments that assume English word order.
3. Include accessible names, errors and confirmations, not only visible labels. Keep model IDs, USB bytes, persisted enum values and machine-readable report/CSV fields invariant.
4. Extend [`LocalizationTests.cs`](../tests/DeviceCompanionVerify/LocalizationTests.cs) when changing locale resolution or formatting behavior. The suite checks key parity, format parsing and placeholder identity as well as fallback behavior.
5. Check the affected real UI in both languages, including narrow layouts and accessibility names; automated resource parity does not establish visual fit or screen-reader behavior.

Adding another language also requires updating loading/selection in [`L.cs`](../src/DeviceCompanion/Localization/L.cs), persisted-language validation in [`InputProfiles.cs`](../src/DeviceCompanion/InputProfiles.cs), Preferences options in [`MainWindow.Preferences.cs`](../src/DeviceCompanion/MainWindow.Preferences.cs), and corresponding tests. Supplying another JSON file alone does not expose a new language. Preserve System language's display-language fallback and operating-system number/date formatting; explicit choices apply their own formatting culture at restart.

## Contribute a change

Read [`CONTRIBUTING.md`](../CONTRIBUTING.md) first. Contributions are accepted under
**AGPL-3.0-only** on an inbound=outbound basis; contributors keep their copyright and there is no CLA
or copyright assignment.

Every commit needs a Developer Certificate of Origin sign-off, so commit with `git commit -s` and a
real name and address in `user.name`/`user.email`. CI runs
[`tools/testing/check-dco.py`](../tools/testing/check-dco.py) with `--base` on pull requests and on
pushes that are not the initial branch creation; merge commits and commits authored by
`dependabot[bot]` are exempt. Dependency updates are configured in
[`.github/dependabot.yml`](../.github/dependabot.yml) and still need the platform lock files
regenerated in the same pull request. Reproduce the gate locally with:

```bash
python tools/testing/test_check_dco.py
python tools/testing/check-dco.py --base <base-commit>
```

Every first-party `.cs` file under `src/`, `tests/` and `tools/capture/` begins with
`// SPDX-License-Identifier: AGPL-3.0-only`; keep it when you edit or add a file, and do not add it to
generated, JSON, research or third-party files. Changing dependencies means updating
[`THIRD-PARTY-NOTICES.md`](../THIRD-PARTY-NOTICES.md) in the same commit.

Before sending a change, run the wrapper for your platform ([`verify.ps1`](../verify.ps1) or
[`verify-linux.sh`](../verify-linux.sh)) and keep hardware modes out of automated runs.

## Software development lifecycle

`main` is the trunk and the only long-lived branch. Branch from `main` as `<type>/<slug>`
(`feat/`, `fix/`, `docs/`, `ci/`, `chore/`, `deps/`), open a pull request and squash-merge it.
Branch protection requires the checks below, forbids direct and force pushes and branch deletion, and
applies to administrators. The repository is public, so these settings are available on the free plan.

A pull request title is its squash commit subject and must read `type(scope): summary`, with type one
of `build`, `chore`, `ci`, `deps`, `docs`, `feat`, `fix`, `perf`, `refactor`, `revert`, `test`; the
scope is optional. The `pull-request-title` check enforces the convention, so the title is what
`git log` and generated release notes show.

Required checks, all from [`verify.yml`](../.github/workflows/verify.yml):

- `regression (windows-latest, Windows, 90)` — Windows build, regressions, the 90% line-coverage gate,
  MSI build and installer lifecycle.
- `regression (ubuntu-24.04, Linux, 0)` — Linux build, regressions and coverage report.
- `pull-request-title` — the title convention above.

Both platform jobs also run on every push to `main`, so a merged trunk stays verified. The MSI built
there uses a synthetic `2.0.0` version and is never released; a release takes its version from the tag.

Dependency automation lives in [`dependabot-triage.yml`](../.github/workflows/dependabot-triage.yml):
it labels each bot pull request `semver-patch`, `semver-minor` or `semver-major`, then enables native
auto-merge for patch and minor updates. Auto-merge still waits for every required check. Major updates
are left for review. Lock files must be regenerated in the same pull request because CI restores with
`--locked-mode`.

### Cut a release

Releases come from trunk tags on `main`:

```bash
git switch main
git pull --ff-only
git tag -a v2.1.0 -m "Device Companion 2.1.0"
git push origin v2.1.0
```

[`release.yml`](../.github/workflows/release.yml) validates the tag (three numeric fields within MSI
limits, on `main`, not already released), builds and verifies the Windows MSI, packages the Linux
tarball, creates both corresponding-source archives, writes `SHA256SUMS` and publishes a GitHub
Release with generated notes. [`.github/release.yml`](../.github/release.yml) groups notes by label;
apply `enhancement`, `bug` or `documentation`, and the automatic `dependencies` label does the rest.

Every release attaches `DeviceCompanion-<version>-win-x64.msi` with its `.sha256`,
`DeviceCompanion-<version>-linux-x64.tar.gz` and `DeviceCompanion-<version>-source.zip` /
`-source.tar.gz`, satisfying the source offer in [SOURCE.md](../SOURCE.md). Fix a release defect with
a normal pull request to `main` and a new tag; never move or reuse a tag. The MSI accepts
`major.minor.build` with major/minor at most 255 and build at most 65535.

WinGet submission runs when a release is published; the same workflow re-runs one version on
demand, and the maintainer still answers the repository's validation bot and signs the CLA
personally:

```bash
gh workflow run winget-submit.yml -f version=<version>
```

[`winget-submit.yml`](../.github/workflows/winget-submit.yml) downloads the released MSI and
`SHA256SUMS`, checks that the hash matches, regenerates the three manifests from
[`packaging/windows/winget`](../packaging/windows/winget) with
[`winget-manifests.ps1`](../tools/windows/winget-manifests.ps1), validates them with
`winget validate --manifest`, and opens a pull request against `microsoft/winget-pkgs` from the
owner's fork with the `New package:` or `New version:` title the repository expects. A version that
was already submitted is detected and skipped, so a re-run is a no-op. Because
[`release.yml`](../.github/workflows/release.yml) creates the release with `GITHUB_TOKEN`, that
release raises no workflow-starting event; the publish job dispatches the submission explicitly, and
`workflow_dispatch` is exempt from that suppression. The workflow needs the
`WINGET_PKGS_TOKEN` secret (classic token, `public_repo` scope); without it the manifests are still
generated, validated and attached to the run for a manual submission. Verify a rotated token and the
fork without submitting anything with `gh workflow run winget-submit.yml -f check_only=true`. Record
channel state in [`.github/promotion/channels.md`](../.github/promotion/channels.md).

## Change application assets intentionally

The tracked icon is [`assets/device-companion.ico`](../assets/device-companion.ico). Regenerate it only when changing the artwork, using the existing Windows asset tool:

```powershell
powershell -NoProfile -File .\tools\assets\create-icon.ps1
```

For architectural changes, consult [architecture](architecture.md) before changing model selection, report framing or platform composition. For claims in user-facing documentation, consult [verification](verification.md) rather than inferring support from a successful build.
