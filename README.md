# Device Companion

Open-source, local-first companion for the peripherals on your desk — mouse, headset, keyboard, controller and more. Battery, inputs, settings and history, with JSON device profiles for built-ins and read-only HID descriptors for community devices. **No account, no cloud, no telemetry.** Windows first, Linux experimental.

[![Release](https://img.shields.io/github/v/release/oasaph/device-companion?label=release&color=146D65)](https://github.com/oasaph/device-companion/releases/latest) [![License](https://img.shields.io/github/license/oasaph/device-companion?color=146D65)](LICENSE) [![Verify](https://github.com/oasaph/device-companion/actions/workflows/verify.yml/badge.svg)](https://github.com/oasaph/device-companion/actions/workflows/verify.yml)

[Website](https://oasaph.github.io/device-companion/) · [Install](https://github.com/oasaph/device-companion/releases/latest) · [Get started](docs/getting-started.md) · [User guide](docs/user-guide.md) · [Device plugins](docs/device-plugins.md) · [Documentation](docs/README.md)

<p>
  <img src="docs/images/overview-light.png" width="49%" alt="Overview page in the light theme showing per-device cards with battery level, charging state, DPI stage and polling rate">
  <img src="docs/images/overview-dark.png" width="49%" alt="The same Overview page in the dark theme">
</p>

*Windows 11, English UI; the same pages are translated to Português (Brasil).*

## Supported devices

| Profile | Category | Support | Verified |
| --- | --- | --- | --- |
| `hrebos.osiris-if603` — HREBOS Osiris IF-603 | Pointer | Battery, DPI stages, polling rate, guarded settings writes, input tester (USB cable or receiver; Windows Bluetooth input observation only) | On hardware (Windows) |
| `logitech.g535` — Logitech G535 | Audio | Battery and charging; mic passthrough and auto-off are write-only | On hardware (Windows) |
| Read-only descriptors | Pointer, audio, keyboard, controller, other | Battery and charging read by a declared HID query; no settings, no input observation, no code | Not verified by this project |

The shell renders whatever profile is admitted, so categories without a built-in driver still get a card, a switcher chip, history, a tray row and a read-only Settings panel. There is no built-in keyboard or controller driver: those categories are served by descriptors until a compiled codec exists.

Built-in profiles and user descriptors share one validated JSON format. The two shipped profiles live in [`devices/`](devices/README.md) and are embedded in the application; community devices are plain files in your data directory. Read [Device plugins](docs/device-plugins.md) for the schema, limits and trust model.

## What you can do

- **See every device at once:** per-profile Overview cards, a switcher chip per seen profile, and one tray row per device.
- **See device status:** battery and charging, active DPI stage and polling rate, with the transport named.
- **Adjust mouse settings:** edit DPI presets, stage and polling rate with confirmation, a local backup and readback verification.
- **Adjust headset settings:** set mic passthrough and auto-off on the G535; the app states that the headset cannot report their current values.
- **Follow DPI changes live:** physical stage changes update the dashboard and tester; Windows also shows them in the tray.
- **Test your inputs:** inspect buttons, scrolling and movement with a device-specific visualizer over USB, receiver, or Bluetooth input on Windows.
- **Review battery history:** view observed charge sessions per device and export a selected range to CSV.
- **Add read-only devices:** drop a descriptor JSON into the data directory to get battery and charging for a matching HID device.
- **Customize Windows shortcuts:** configure per-application button mappings, scrolling and a hold-to-shift layer.

## Screenshots

![Settings page showing the Device support card with both built-in profiles and the devices folder action](docs/images/device-support.png)

*Settings: the Device support card lists the built-in profiles and any accepted or rejected descriptor files.*

![Device Companion input tester showing the IF-603 mouse, button labels and a full-width movement grid](docs/images/input-tester.png)

*Input tester on Windows with the IF-603 bound over its receiver.*

![Tray icon states: unknown reading, split gauge with two device batteries, charging device, full battery](docs/images/tray-states.png)

*Tray icon states, left to right: unknown reading, two device gauges, a charging device, and a full battery.*

## Install

- **Windows x64:** `DeviceCompanion-<version>-win-x64.msi` from the [latest release](https://github.com/oasaph/device-companion/releases/latest). Portable folders work too; the files must stay together.
- **Linux x64 (experimental):** `.deb`, `.rpm` or `.tar.gz` from the same release page.
- **Without an installer:** [build from source](docs/development.md) and run from `bin/`.

Connect the IF-603 with a USB data cable or its receiver (and, optionally, the G535 receiver) and launch the app. On Windows, launch **Device Companion** from the Start menu; closing the window hides it to the tray, and **Exit** stops it. Read **Overview** for current readings, **Settings** for device panels and the Device support card, **Input tester** to observe controls and **Preferences** for language and refresh interval. Full steps: [install with MSI](docs/getting-started.md#install-with-msi) and [try the Linux build](docs/getting-started.md#try-the-linux-build).

## Compatibility

| Platform | Status | Important limits |
| --- | --- | --- |
| Windows x64 | Live app, IF-603 device paths and G535 battery on hardware verified | Mappings affect all pointing devices, not only the IF-603 |
| Linux x64 | Experimental; cross-built and packaged | Native runtime and physical-device checks remain unverified; global remapping is unavailable |
| Descriptor plugins | Implemented and validated on both platforms | Read-only battery/charging; no hardware verification by the project |

USB cable and receiver configuration are implemented for the IF-603. Windows also recognizes Bluetooth input for the input tester and connection status; battery, DPI and settings require a USB cable or receiver because the BLE HID mode exposes no vendor control collection. Linux Bluetooth input is not implemented. Firmware flashing, RGB controls and onboard macros are not available. Every profile runs as an independent session at the same time; a failure in one does not stop the others.

Device Companion is an unofficial, independent project. It is not affiliated with, endorsed by, or sponsored by Hrebos or Logitech. Hrebos, Osiris and Logitech G535 are trademarks of their respective owners and are used only to describe compatibility.

See [verification status](docs/verification.md) for the exact tests and remaining gaps.

## Settings writes need care

**Settings writes are experimental and may persist on the device.** They require explicit confirmation and supported firmware, and stage-change write/readback/restoration is verified on Windows over cable and receiver — not every value or power-cycle behavior is tested. Startup and reconnect never apply settings automatically, and an unverified write is not retried or rolled back blindly. A settings backup cannot restore erased firmware. Descriptor plugins never write. Read [how to change settings safely](docs/user-guide.md#change-hardware-settings) before applying changes.

## Device plugins

A descriptor is a strict JSON file that matches one HID identity and declares one read query plus the byte layout of its reply. It is data, not code: the loader rejects unknown fields, built-in-only fields and any protocol other than `descriptor.v1`, and the session only writes that declared query. Descriptors are read-only in v1 — no settings, no input observation, no executable content — and you should install only files you trust. Built-in profiles cannot be overridden by user files.

- Install path: `%LOCALAPPDATA%\DeviceCompanion\devices` (Windows) or the Device Companion data directory on Linux; **Settings → Device support → Open devices folder** creates it.
- Restart the app after adding or removing a descriptor; there is no live reload.
- Schema, limits, matching precedence, diagnostics and troubleshooting: [docs/device-plugins.md](docs/device-plugins.md).
- Validate a change: `.\verify.ps1 -ValidateConfigs` (Windows) or `bash verify-linux.sh --validate-configs` (Linux).

## Your data

Settings, profiles, battery history and backups stay on your computer. Descriptor files stay in the data directory and their contents are excluded from support reports. Support reports can be previewed and exported locally, and nothing is uploaded automatically; a report carries the full session log at every severity, and an unexpected shutdown is flagged on the next start. The app ships **English** and **Português (Brasil)**, defaulting to your system language. Data locations, upgrade migration and privacy: [local data and privacy](docs/user-guide.md#local-data-and-privacy).

## Build and contribute

- [docs/development.md](docs/development.md): build, verify, device-config and capture commands for both platforms.
- [CONTRIBUTING.md](CONTRIBUTING.md): DCO sign-off, license headers, the device/config contribution path and the branch/PR flow; contributions are inbound under AGPL-3.0-only with no CLA.
- [Code of conduct](CODE_OF_CONDUCT.md): the Contributor Covenant 2.1 expectations and the private enforcement contact.
- [SECURITY.md](SECURITY.md): private vulnerability reporting and what is in scope.
- [SOURCE.md](SOURCE.md): how every binary release is paired with its complete source archive.
- [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md): bundled Avalonia, SkiaSharp, HarfBuzz, .NET runtime and their licenses.
- [LICENSE](LICENSE): the complete GNU Affero General Public License, version 3 only (AGPL-3.0-only).

Site preview rendering and social card are generated from the application's own controls; screenshots are real captures.