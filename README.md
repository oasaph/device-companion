# Device Companion

Monitor your mouse, check its inputs and adjust supported settings from one desktop app—without an account or cloud connection.

Currently supports the **Hrebos Osiris IF-603** over USB cable and its wireless USB receiver, plus Bluetooth input observation on Windows. The driver structure is designed for additional peripherals, but other models are not supported yet.

Device Companion is an unofficial, independent project. It is not affiliated with, endorsed by, or sponsored by Hrebos. Hrebos and Osiris are trademarks of their respective owners and are used only to describe compatibility with the Hrebos Osiris IF-603 mouse.

[Get started](docs/getting-started.md) · [User guide](docs/user-guide.md) · [Documentation](docs/README.md) · [Build from source](docs/development.md)

![Device Companion input tester showing the IF-603 mouse, button labels and a full-width movement grid](docs/images/input-tester.png)

*Input tester on Windows, shown in Brazilian Portuguese. English is also included.*

## What you can do

- **See device status:** battery, charging, active DPI stage and configured polling rate.
- **Follow DPI changes live:** physical stage changes update the dashboard and tester; Windows also shows them in the tray.
- **Test your inputs:** inspect buttons, scrolling and movement with a device-specific visualizer over USB, receiver, or Bluetooth input on Windows.
- **Review battery history:** view observed charge sessions and export a selected range to CSV.
- **Adjust mouse settings:** edit DPI presets, stage and polling rate with confirmation, a local backup and readback verification.
- **Customize Windows shortcuts:** configure per-application button mappings, scrolling and a hold-to-shift layer.

## Compatibility

| Platform | Status | Important limits |
| --- | --- | --- |
| Windows x64 | Live app and IF-603 device paths verified | Mappings affect all pointing devices, not only the IF-603 |
| Linux x64 | Experimental; cross-built and packaged | Native runtime and physical-device checks remain unverified; global remapping is unavailable |

USB cable and receiver configuration are implemented. Windows also recognizes Bluetooth input for the input tester and connection status; battery, DPI and settings require a USB cable or receiver because the BLE HID mode exposes no vendor control collection. Linux Bluetooth input is not implemented. Firmware flashing, RGB controls and onboard macros are not available. Only one peripheral is selected at a time.

See [verification status](docs/verification.md) for the exact tests and remaining gaps. Linux users should read the [permissions and WSL limitations](docs/getting-started.md#try-the-linux-build) before trying the build.

## Start using the app

1. Install the Windows MSI or the Linux `.deb`/`.rpm` package, obtain a complete portable application folder, or [build from source](docs/development.md). See [installation instructions](docs/getting-started.md#install-with-msi). Portable files must stay together; the executable alone is not sufficient.
2. Connect the IF-603 with a USB data cable or its receiver, and close competing mouse configuration tools.
3. On Windows, launch **Device Companion** from the Start menu after MSI installation, or open the portable `DeviceCompanion.exe` (source builds use `bin/`). For Linux, follow the [experimental installation guide](docs/getting-started.md#try-the-linux-build).
4. Check **Overview** for current readings. Open **Input tester** to observe controls, or **Preferences** to change the language and refresh interval.

On Windows, closing the window hides it to the tray; use **Exit** to stop it. On Linux, closing the window exits. Launch at sign-in/session start is optional.

## Your data and language

Settings, profiles, battery history and backups stay on your computer. Support reports can be previewed and exported locally; nothing is uploaded automatically.

The app defaults to your system language, with **English** and **Português (Brasil)** available. Unsupported languages fall back to English. A language override in Preferences takes effect after restart.

Upgrading from Hrebos Companion 1.x keeps your settings and history: on first launch they are copied into the new data folder without overwriting anything, and the old files remain in place. Data from the older Osiris Companion is imported the same way when the newer folder has no such file. See [data locations and privacy](docs/user-guide.md#local-data-and-privacy).

## Hardware changes need care

**Settings writes are experimental and may persist on the mouse.** They require explicit confirmation and supported firmware. Stage-change write/readback/restoration has been verified on Windows over cable and receiver; not every value or power-cycle behavior has been tested.

Startup and reconnect never apply settings automatically. If a write cannot be verified, the app does not retry or roll it back blindly. A settings backup cannot restore erased firmware. Read [how to change settings safely](docs/user-guide.md#change-hardware-settings) before applying changes.

## License

Device Companion is free software licensed under the **GNU Affero General Public License, version 3
only** (AGPL-3.0-only). There is no noncommercial restriction: you may use, study, share and modify it
under those terms, including running a modified version as a network service, provided you offer the
corresponding source.

- [LICENSE](LICENSE): the complete AGPL-3.0 text. First-party code carries
  `SPDX-License-Identifier: AGPL-3.0-only`.
- [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md): the bundled Avalonia, SkiaSharp, HarfBuzz,
  .NET runtime and other components, with their own licenses.
- [SOURCE.md](SOURCE.md): how each binary release is accompanied by its complete source archive.
- [CONTRIBUTING.md](CONTRIBUTING.md): contributions are accepted inbound under AGPL-3.0-only with a
  Developer Certificate of Origin sign-off (`git commit -s`). There is no CLA and no copyright
  assignment.

Device Companion is an unofficial project. Hrebos is a separate manufacturer and does not license,
endorse or maintain this software.

## Help and development

- [Troubleshoot a connection or disabled Apply](docs/user-guide.md#troubleshoot-a-connection).
- [Build, test and capture device behavior](docs/development.md).
- [Understand the architecture or add a peripheral driver](docs/architecture.md).
- [Consult the IF-603 capability ledger](docs/CAPABILITIES.md).
- [Contribute a change](CONTRIBUTING.md).
- [Browse all documentation](docs/README.md).
