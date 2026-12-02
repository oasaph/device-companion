# Hrebos Companion

Monitor your mouse, check its inputs and adjust supported settings from one desktop app—without an account or cloud connection.

Currently supports the **Hrebos Osiris IF-603** over USB cable and its wireless USB receiver, plus Bluetooth input observation on Windows. The driver structure is designed for additional peripherals, but other models are not supported yet.

[Get started](docs/getting-started.md) · [User guide](docs/user-guide.md) · [Documentation](docs/README.md) · [Build from source](docs/development.md)

![Hrebos Companion input tester showing the Osiris mouse, button labels and a full-width movement grid](docs/images/input-tester.png)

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

1. Install the Windows MSI, obtain a complete portable application folder, or [build from source](docs/development.md). See [installation instructions](docs/getting-started.md#install-with-msi). Portable files must stay together; the executable alone is not sufficient.
2. Connect the IF-603 with a USB data cable or its receiver, and close competing mouse configuration tools.
3. On Windows, launch **Hrebos Companion** from the Start menu after MSI installation, or open the portable `HrebosCompanion.exe` (source builds use `bin/`). For Linux, follow the [experimental installation guide](docs/getting-started.md#try-the-linux-build).
4. Check **Overview** for current readings. Open **Input tester** to observe controls, or **Preferences** to change the language and refresh interval.

On Windows, closing the window hides it to the tray; use **Exit** to stop it. On Linux, closing the window exits. Launch at sign-in/session start is optional.

## Your data and language

Settings, profiles, battery history and backups stay on your computer. Support reports can be previewed and exported locally; nothing is uploaded automatically.

The app defaults to your system language, with **English** and **Português (Brasil)** available. Unsupported languages fall back to English. A language override in Preferences takes effect after restart.

Upgrading from Osiris Companion preserves existing Windows data. See [data locations and privacy](docs/user-guide.md#local-data-and-privacy).

## Hardware changes need care

**Settings writes are experimental and may persist on the mouse.** They require explicit confirmation and supported firmware. Stage-change write/readback/restoration has been verified on Windows over cable and receiver; not every value or power-cycle behavior has been tested.

Startup and reconnect never apply settings automatically. If a write cannot be verified, the app does not retry or roll it back blindly. A settings backup cannot restore erased firmware. Read [how to change settings safely](docs/user-guide.md#change-hardware-settings) before applying changes.

## Help and development

- [Troubleshoot a connection or disabled Apply](docs/user-guide.md#troubleshoot-a-connection).
- [Build, test and capture device behavior](docs/development.md).
- [Understand the architecture or add a peripheral driver](docs/architecture.md).
- [Consult the IF-603 capability ledger](docs/CAPABILITIES.md).
- [Browse all documentation](docs/README.md).
