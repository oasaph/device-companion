# Device Companion

Open-source companion for the **Hrebos Osiris IF-603** mouse and the **Logitech G535** wireless headset — battery and charging, DPI stages, polling rate, a live input tester, battery history and per-app mappings. **Local-first: no account, no cloud, no telemetry.** Windows first, Linux experimental.

[![Release](https://img.shields.io/github/v/release/oasaph/device-companion?label=release&color=146D65)](https://github.com/oasaph/device-companion/releases/latest) [![License](https://img.shields.io/github/license/oasaph/device-companion?color=146D65)](LICENSE) [![Verify](https://github.com/oasaph/device-companion/actions/workflows/verify.yml/badge.svg)](https://github.com/oasaph/device-companion/actions/workflows/verify.yml)

[Website](https://oasaph.github.io/device-companion/) · [Install](https://github.com/oasaph/device-companion/releases/latest) · [Get started](docs/getting-started.md) · [User guide](docs/user-guide.md) · [Documentation](docs/README.md)

<p>
  <img src="docs/images/overview-light.png" width="49%" alt="Overview page in the light theme showing battery level, charging state, DPI stage and polling rate for the connected IF-603">
  <img src="docs/images/overview-dark.png" width="49%" alt="The same Overview page in the dark theme">
</p>

*Windows 11, English UI; the same pages are translated to Português (Brasil).*

## What you can do

- **See device status:** mouse battery, charging, active DPI stage and polling rate; headset battery and charging alongside them.
- **Adjust headset settings:** set mic passthrough and auto-off on the G535; the app states that the headset cannot report their current values.
- **Follow DPI changes live:** physical stage changes update the dashboard and tester; Windows also shows them in the tray.
- **Test your inputs:** inspect buttons, scrolling and movement with a device-specific visualizer over USB, receiver, or Bluetooth input on Windows.
- **Review battery history:** view observed charge sessions and export a selected range to CSV.
- **Adjust mouse settings:** edit DPI presets, stage and polling rate with confirmation, a local backup and readback verification.
- **Customize Windows shortcuts:** configure per-application button mappings, scrolling and a hold-to-shift layer.

## Screenshots

![Device Companion input tester showing the IF-603 mouse, button labels and a full-width movement grid](docs/images/input-tester.png)

*Input tester on Windows, shown in Brazilian Portuguese. English is also included.*

![Tray icon states: unknown reading, mouse at 55 % beside headset at 90 %, mouse charging at 15 %, mouse at 100 %](docs/images/tray-states.png)

*Tray icon states, left to right: unknown reading, mouse at 55 % beside headset at 90 %, mouse charging at 15 %, mouse at 100 %.*

## Install

- **Windows x64:** `DeviceCompanion-<version>-win-x64.msi` from the [latest release](https://github.com/oasaph/device-companion/releases/latest). Portable folders work too; the files must stay together.
- **Linux x64 (experimental):** `.deb`, `.rpm` or `.tar.gz` from the same release page.
- **Without an installer:** [build from source](docs/development.md) and run from `bin/`.

Then connect the IF-603 with a USB data cable or its receiver (and, optionally, the G535 receiver) and launch the app. On Windows, launch **Device Companion** from the Start menu; closing the window hides it to the tray, and **Exit** stops it. Read **Overview** for current readings, **Input tester** to observe controls and **Preferences** for language and refresh interval. Full steps: [install with MSI](docs/getting-started.md#install-with-msi) and [try the Linux build](docs/getting-started.md#try-the-linux-build).

## Compatibility

| Platform | Status | Important limits |
| --- | --- | --- |
| Windows x64 | Live app, IF-603 device paths and G535 battery on hardware verified | Mappings affect all pointing devices, not only the IF-603 |
| Linux x64 | Experimental; cross-built and packaged | Native runtime and physical-device checks remain unverified; global remapping is unavailable |

USB cable and receiver configuration are implemented. Windows also recognizes Bluetooth input for the input tester and connection status; battery, DPI and settings require a USB cable or receiver because the BLE HID mode exposes no vendor control collection. Linux Bluetooth input is not implemented. Firmware flashing, RGB controls and onboard macros are not available. The mouse and headset run as independent sessions at the same time; a failure in one does not stop the other.

Device Companion is an unofficial, independent project. It is not affiliated with, endorsed by, or sponsored by Hrebos. Hrebos and Osiris are trademarks of their respective owners and are used only to describe compatibility with the Hrebos Osiris IF-603 mouse.

See [verification status](docs/verification.md) for the exact tests and remaining gaps.

## Settings writes need care

**Settings writes are experimental and may persist on the mouse.** They require explicit confirmation and supported firmware, and stage-change write/readback/restoration is verified on Windows over cable and receiver — not every value or power-cycle behavior is tested. Startup and reconnect never apply settings automatically, and an unverified write is not retried or rolled back blindly. A settings backup cannot restore erased firmware. Read [how to change settings safely](docs/user-guide.md#change-hardware-settings) before applying changes.

## Your data

Settings, profiles, battery history and backups stay on your computer. Support reports can be previewed and exported locally, and nothing is uploaded automatically; a report carries the full session log at every severity, and an unexpected shutdown is flagged on the next start. The app ships **English** and **Português (Brasil)**, defaulting to your system language. Data locations, upgrade migration and privacy: [local data and privacy](docs/user-guide.md#local-data-and-privacy).

## Build and contribute

- [docs/development.md](docs/development.md): build, verify and capture commands for both platforms.
- [CONTRIBUTING.md](CONTRIBUTING.md): DCO sign-off, license headers and the branch/PR flow; contributions are inbound under AGPL-3.0-only with no CLA.
- [Code of conduct](CODE_OF_CONDUCT.md): the Contributor Covenant 2.1 expectations and the private enforcement contact.
- [SECURITY.md](SECURITY.md): private vulnerability reporting and what is in scope.
- [SOURCE.md](SOURCE.md): how every binary release is paired with its complete source archive.
- [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md): bundled Avalonia, SkiaSharp, HarfBuzz, .NET runtime and their licenses.
- [LICENSE](LICENSE): the complete GNU Affero General Public License, version 3 only (AGPL-3.0-only).

Site preview rendering and social card are generated from the application's own controls; screenshots are real captures.
