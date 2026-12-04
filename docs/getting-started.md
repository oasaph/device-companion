# Get started with Device Companion

[Documentation](README.md) · [User guide](user-guide.md) · [Troubleshooting](user-guide.md#troubleshoot-a-connection)

Device Companion currently supports the **Hrebos Osiris IF-603** mouse over a USB data cable or its wireless USB receiver, and the **Logitech G535** headset through its USB wireless receiver. Both can be connected at the same time. On Windows the app also recognizes the mouse's Bluetooth input for the input tester and connection status; mouse battery, DPI and settings require a cable or receiver. The headset exposes battery and charging only. Linux Bluetooth input and other peripheral models are not supported.

Windows x64 has live-device verification. **Linux x64 is experimental:** its application and tests compile, but native Linux UI and physical-device operation have not been verified. See [verification status](verification.md) before relying on Linux hardware writes.

## Prepare the application

Use the complete application folder, not an executable copied out of it. Published builds include the .NET runtime; building from source also requires the SDK.

This repository produces local application folders and a Windows MSI; it does not assume a public release download exists. To build from source, follow [Build and verify](development.md#build-on-windows) or [Build the Windows installer](development.md#build-the-windows-installer).

## Start on Windows

### Install with MSI

Use `DeviceCompanion-<version>-win-x64.msi` on Windows 10 version 1809 or later, x64. Exit any running companion through **Preferences → Exit** first; closing the window only hides it to the tray. Double-click the trusted MSI and follow the setup wizard.

The MSI installs for the current user in `%LOCALAPPDATA%\Programs\DeviceCompanion`, creates a Start menu shortcut, and registers with Windows **Installed apps**. The .NET runtime is bundled. Installation does not enable startup, alter mouse settings, install drivers, or copy developer capture tools. Current locally built packages are **unsigned**; there is no verified-publisher signature. Do not bypass organizational installation policy.

Install a higher-version MSI to upgrade. Reopening the same MSI offers repair/removal. Before uninstalling, disable launch at sign-in in Preferences and exit the app; the preference is app-managed, not MSI-owned. Uninstall removes installed program files and shortcuts but preserves settings, battery history and backups. A portable copy remains separate; if switching to the installed app, re-enable startup from that copy so the registered path is correct.

### Start the app

1. Connect the IF-603 receiver and switch the mouse on, connect the mouse with a USB **data** cable, or pair it over Bluetooth on Windows (input only). Optionally connect the G535 receiver and switch the headset on; both devices then report independently.
2. Open **Device Companion** from the Start menu after MSI installation, or open `DeviceCompanion.exe` from a complete portable application folder. A source build deploys it to `bin\DeviceCompanion.exe`.
3. Open **Overview** and wait for an online status and current readings. Bluetooth mode reports input-only status and has no battery, DPI or settings readings.

Startup reads the device; it does not apply settings. Mappings start disabled on a fresh installation. Keep other mouse configuration tools closed while Device Companion is reading the device.

Closing the window hides it to the Windows tray. Select its tray icon to reopen it, or use **Exit** in the tray menu or **Preferences** to stop the app. A second launch reopens the existing window rather than starting another reader. Windows may place the icon under its hidden-icons menu.

Optional: enable launch at sign-in in **Preferences**. It is not enabled automatically on a fresh installation. Re-enable it after moving the application folder.

## Try the Linux build

The Linux implementation needs a graphical desktop, its native runtime libraries, `libudev`, and access to the supported device. It does not require running the GUI as root. RHEL's packages include `libX11`, `libICE`, `libSM`, `fontconfig` and `xdg-utils`, in addition to the [.NET runtime dependencies](https://learn.microsoft.com/en-us/dotnet/core/install/linux-rhel#dependencies).

### Install the distribution package

Release `.deb` and `.rpm` packages install the application, desktop launcher, icon and device-access rules for every user:

```bash
sudo apt install ./DeviceCompanion-<version>-linux-x64.deb
sudo dnf install ./DeviceCompanion-<version>-linux-x64.rpm
```

They install the self-contained app to `/opt/device-companion` and add `/usr/bin/device-companion`. The package metadata lists the desktop runtime libraries (X11, fontconfig, EGL/GL, ICU and `libudev`), so the permission step below is only needed after unpacking the user bundle.

### Install the user application

Alternatively, the [Linux build and packaging instructions](development.md#build-and-package-on-linux) produce `DeviceCompanion-<version>-linux-x64.tar.gz`. In the directory containing that trusted bundle:

```bash
tar -xzf DeviceCompanion-<version>-linux-x64.tar.gz
cd DeviceCompanion-<version>-linux-x64
bash install-user.sh
```

The installer places the app in `~/.local/opt/DeviceCompanion` and adds a desktop launcher. It does not enable autostart or install device-access rules. Existing unowned files are preserved rather than silently overwritten.

### Grant device access

This step needs administrator authorization. From the extracted bundle directory:

```bash
sudo bash install-device-access.sh
```

Unplug and reconnect the device afterward. The rules grant active-seat access only to the supported configuration and mouse-input interfaces. If a different rules file already exists, the installer stops for review.

**Do not run Device Companion as root or grant access to every input/HID device.** Permission errors and input-kernel limitations are separate from a disconnected mouse. See [Linux troubleshooting](user-guide.md#linux-device-access).

### Launch and exit

Start **Device Companion** from the desktop launcher, or run:

```bash
~/.local/opt/DeviceCompanion/DeviceCompanion
```

On Linux, closing the main window exits the app; **Minimize** replaces hide-to-tray. Even a `--tray` launch remains visible. Preferences offers opt-in Linux desktop-session autostart, which is not a promise of Windows sign-in startup under WSLg.

To remove the installed application, first turn off its autostart preference and exit. From the extracted bundle directory:

```bash
bash install-user.sh uninstall
```

Uninstall preserves settings, history, backups and any remaining autostart registration. Keep the extracted installer if you want to use its uninstall command later.

### WSL limitations

WSLg window rendering does not give the app direct USB access. USB passthrough requires an authorized [usbipd-win setup](https://learn.microsoft.com/en-us/windows/wsl/connect-usb), and forwarding the mouse or receiver temporarily removes it from Windows. Have another pointing device available.

The RHEL WSL kernel inspected for this project has HIDRAW and USB/IP but **no evdev support**. The raw button/movement tester cannot work on that kernel; vendor DPI notifications are a separate path. No WSL kernel replacement or broad device-permission workaround is included.

## Choose a language

In **Preferences**, select **System language**, **English**, or **Português (Brasil)**. The choice is saved immediately and applies after restart.

System mode uses the Windows/Linux display culture: Portuguese locales select Brazilian Portuguese; other currently unsupported languages fall back to English. Date and number formatting follows the system in System mode. Explicit choices use the selected locale's formatting. Changing the preference does not apply or discard local hardware/profile edits; review or save them before exiting.

## Continue

- [Read battery, DPI and connection status](user-guide.md#read-device-status).
- [Test buttons, scrolling and movement](user-guide.md#test-mouse-input).
- [Change hardware settings safely](user-guide.md#change-hardware-settings).
- [Configure Windows application profiles](user-guide.md#configure-windows-mappings).
- [Find local data and backups](user-guide.md#local-data-and-privacy).
