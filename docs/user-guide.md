# Use Device Companion

[Documentation](README.md) · [Get started](getting-started.md) · [Verification status](verification.md)

Instructions use English control names; the app also includes Brazilian Portuguese. Linux features are implemented but not yet validated on physical Linux hardware. Windows-only features are marked below.

## Read device status

**Overview** shows one card per connected device. The mouse card shows battery percentage, charging state, active DPI stage and configured polling rate; polling rate is a setting—not a measured USB report frequency, and the selected stage has an **Active** label as well as a color. The headset card shows the Logitech G535 battery and charging state when its receiver is connected, and the two devices update independently. A supported device is listed only after you add it: the first time one is seen the app asks, and **Not now** keeps it hidden until you use the **Device access** card in **Settings**. The headset's **Mic passthrough** (0–100) and **Auto-off** (Never or 1–30 minutes) with **Apply to headset** live in **Settings** when the headset is selected. These settings are write-only on the G535: no query returns their current value, so the controls start at suggested defaults (0 and 30 minutes) and the panel says so instead of pretending to show the device state. Mic passthrough is only audible while an application is using the microphone; with every app idle the headset stays silent even at 100.

Physical DPI changes update the display from device notifications over cable and receiver. Receiver battery/charging events also update immediately; cable battery readings use periodic queries. Full readings refresh every **30 seconds** by default. Change the interval from **5–300 seconds** in **Preferences**.

**Last known** means the app cannot confirm that the displayed reading is current. Power-off, loss of connection and paused readings create gaps in battery history rather than treating cached values as fresh. Keep **Live updates** enabled for automatic reconnection and DPI notifications. Pausing it releases the configuration connection so another tool can use the mouse; manual refresh remains available.

When both USB transports are present, the app prefers a single cable device when opening a connection. Use **Refresh now** after changing connections; an existing healthy receiver connection does not switch merely because a cable was added. Ambiguous device selections are refused rather than guessed.

On Windows, a paired IF-603 in Bluetooth mode is recognized for input testing and connection status. Its BLE HID interface exposes standard mouse, consumer and keyboard collections only, so battery, DPI and settings remain unavailable over Bluetooth; connect a USB cable or receiver for those readings. Linux Bluetooth input is not implemented.

On Windows, the tray icon shows the stage and battery ring. Charging, low battery and unavailable readings have different cues; without device readings the icon shows a neutral product mark instead of a stage number. These indicators do not change the mouse's physical LEDs.

## Change the appearance

**Preferences → Theme** sets the app appearance. **System** is the default: it follows the operating system light/dark setting, including changes made while the app is running. **Light** and **Dark** pin one appearance, and the choice is saved for the next launch. Custom-drawn views — device artwork, battery history, diagnostics and dialogs — use the same palette; the navigation sidebar keeps its fixed dark surface.

## Change hardware settings

**Hardware changes are experimental and may persist on the device.** A settings backup is not a firmware backup. Keep the mouse connected, close competing configuration tools, and do not use the app with a different YJX mouse merely because it has the same USB identifier.

The IF-603 editor exposes:

| Setting | Allowed values |
| --- | --- |
| DPI presets | Six values, 200–8000 DPI in steps of 100 |
| Active stage | 1–6 |
| Configured polling rate | 125, 250, 500 or 1000 Hz |

Stage-change write/readback/restoration has been verified on Windows over receiver and cable. Not every value or persistence across power cycles has been tested. Linux write support remains physically unverified.

1. Open **Settings** with the mouse selected (its Overview card or the chip above the page), then load current readings.
2. Edit the values locally. On Linux, keep **Live updates** enabled so the editor retains the same device session.
3. Acknowledge the experimental hardware-write risk for this session.
4. Select **Apply to mouse** and review the connection and requested values.
5. Select **Write settings** to commit, or **Cancel** to leave the device unchanged.

Each actual change saves a local backup, checks the current identity/firmware/settings, preserves unknown settings bytes, sends one settings command and verifies the complete readback. Nothing is written just by launching, reconnecting or editing a field.

If the device changes while you edit, Apply stays blocked until reconciliation or **Reload from mouse**. Reload asks before discarding unsaved hardware edits. The app does not blindly retry or roll back an uncertain write. If verification fails, inspect the error and backup before trying again; power-cycle the mouse if movement stops.

**Open backups** shows the saved pre-write settings. There is no arbitrary backup-import function: load the current device profile and re-enter supported values deliberately.

## Configure Windows mappings

Mappings are host-side Windows shortcuts, not onboard mouse programming. They start disabled on a fresh installation. Linux displays this feature as unavailable and preserves saved Windows profiles.

**Important:** Windows mappings apply to all pointing devices, including other mice and touchpads; the low-level mapping hook cannot identify the source mouse. The device-specific input tester is different.

1. Open **App profiles** and select the default profile, or use **Add application**.
2. Choose an executable basename such as `chrome.exe` or `Code.exe`. Matching is case-insensitive.
3. Choose actions for the back, forward and middle buttons.
4. Optional: enable the shift layer, choose its side-button trigger, and set shifted wheel/left-click/right-click actions.
5. Select **Enable mappings**, then **Save profiles**.

Actions include navigation, clipboard commands, undo/redo, tab switching, media controls, zoom and virtual-desktop switching. Applications, elevation and keyboard layouts can affect shortcut behavior. Conflicting held modifiers let the original action pass through; elevated applications may reject injected shortcuts.

A shift-button tap replays its original side click. Holding it while using another mapped control uses the layer without replaying the tap. The shift trigger takes precedence over that button's ordinary mapping. The default layer offers volume on the wheel and previous/next tab on clicks, but the layer itself starts disabled.

The **Scrolling** section supports reversal, a 1–5× multiplier and Shift + wheel horizontal scrolling. Shift-layer wheel actions take precedence. **Show profile overlay** enables a brief profile-change notification on Windows.

The tray mapping toggle affects the current session; **Save profiles** persists enabled state. Application profiles can be removed after confirmation; the default profile cannot. If shutdown asks you to release a held button, do so to let the app finish releasing owned input safely.

## Test mouse input

Open **Input tester** to observe the selected supported mouse. The **Mouse**, **Buttons** and **Details** views show button transitions, scrolling, movement counts and vendor DPI events. **Reset observations** clears the counters.

The mouse remains centered while the floor fills its visualization container. **Animate movement floor** controls the illustrative grid movement; Windows also honors its system animation preference. Movement counts are not calibrated physical distance, wheel counts are not necessarily physical detents, and a long-held warning is not a hardware diagnosis.

Leaving the page or hiding the app stops observation. Reopening starts a new observation period; releases while hidden were not observed, so held-state knowledge is reset. On Windows, mappings pause while raw observation is active and resume afterward. Clicks and scrolling can still affect the focused application.

DPI activity represents a stage-change notification, not a physical DPI-button hold/release. It requires current device telemetry and Live updates. Linux uses passive evdev input without grabbing or injecting events. Vendor DPI activity can remain available even if evdev is absent or inaccessible. Raw tester observations are not saved to disk.

## Review battery history

**Battery history** offers 24-hour, 7-day and 30-day views, plus observed charging sessions for the selected model. It retains up to 30 days and bounds stored entries. History begins with actual observations; it cannot reconstruct earlier use.

The chart keeps a fixed 0–100% scale, with local time labels. The line and pale fill stop where observations are missing; blank space is not zero battery. The separate strip below marks observed charging, rather than adding a marker to every sample. **Last observed** is a recorded reading, not a promise that the mouse is currently connected.

Select the chart to inspect a reading, or use **Previous**, **Next** and **Latest reading**. With the chart focused, Left/Right step through readings, Home/End jump to the ends, and Escape clears selection. The exact timestamp, percentage and charging state appear as text below it. **Clear selection** returns to the overview without changing stored data.

Sessions show observed duration and percentage change. A session is incomplete when charging started before observation, the app closed, readings paused or the connection was interrupted. Gaps are not counted as known charging time. Battery percentage can fluctuate; these readings do not measure battery capacity, health or precise remaining runtime.

Use **Export CSV** for the selected range. CSV timestamps are UTC, while the view uses local time. **Pause view updates** stops view updates, not recording. **About these readings** contains collection details and the confirmed **Clear history** action. If an unreadable history file is encountered, the original is preserved and the app reports the storage problem.

## Local data and privacy

The app needs no account and does not upload application telemetry. Settings and history remain on your computer.

| Platform | Data folder |
| --- | --- |
| Windows | `%LOCALAPPDATA%\DeviceCompanion` |
| Linux | `$XDG_DATA_HOME/DeviceCompanion` when absolute; otherwise `~/.local/share/DeviceCompanion` |

The folder contains `settings.json`, `battery-history.json` and `backups/`. Backups include raw settings and device identity; review them before sharing. On first launch the app copies data from the predecessor folder `%LOCALAPPDATA%\HrebosCompanion`, then from the older `%LOCALAPPDATA%\Osiris`, without overwriting files the new folder already has; the originals remain, so nothing is lost if you roll back. On Linux, a sibling `HrebosCompanion` data directory is copied the same way. Windows data is not imported automatically on Linux.

**Diagnostics** shows only warnings, errors and a startup summary; the exported report contains the complete session log at every severity, including retry/reconnect counts, transport failures, settings-write verification and the previous session's last events when that session ended unexpectedly. **Diagnostics → Preview / export support report** produces a local, redacted report of counters, platform/runtime facts and safe status events. It excludes device paths/serial identifiers, firmware text, profile/process names, raw packets, input activity and history samples. **Report a problem…** copies the complete JSON report to the clipboard, fills the issue form's version field, and prefills the timeline with the session log, truncated to the issue-form limit, headed by the platform and connection the form asks for; paste the report into the report field. Preview before exporting; nothing is uploaded automatically. Exported machine-readable field names remain stable across UI languages.

## Troubleshoot a connection

Try these steps before changing hardware settings:

1. Confirm the mouse is powered on and connected by its receiver, a USB data cable, or Bluetooth (input only).
2. Close other mouse configuration/capture tools, or pause their readers.
3. Enable **Live updates** and select **Refresh now**, or use the retry action in **Diagnostics**.
4. Read the exact status: missing connection, mouse offline, access failure and stale readings mean different things.

A receiver can respond with cached battery data while the mouse is off. The app therefore does not treat any reply as proof that the mouse is online. If your device or firmware is rejected, do not bypass the check or substitute settings from another model. Consult [device evidence](CAPABILITIES.md).

### Apply is unavailable

Wait for current full settings, acknowledge risk and make a supported edit. After a physical DPI change, allow reconciliation or reload. On Linux, Apply additionally requires the same uninterrupted live session; paused/manual-only readings cannot authorize a write.

### Linux device access

Use the [scoped permission installer](getting-started.md#grant-device-access), then replug. Missing evdev does not mean configuration HID is unavailable, and permission denial does not mean the mouse is physically disconnected. The app reports each separately.

Do not grant access to every `/dev/input` or `/dev/hidraw` node, disable security policy, or run the GUI as root. Linux locking coordinates Device Companion readers but cannot exclude unrelated tools that ignore the lock. Close competing tools before writing.

### Settings or history cannot be loaded

Settings recovery offers to preserve the unreadable file and start with defaults; declining leaves it intact. History errors preserve the source file and may limit new recording to memory until repaired or explicitly cleared. Copy important data before manual repair. Reinstalling the app does not require deleting your history.

### Report a problem

Include the model, connection type, operating system, exact steps and error message. Use the redacted support report where useful. Do not include unrelated application names or private paths. Device/protocol contributors should also consult [verification and capture guidance](development.md#keep-hardware-checks-explicit).

## Unsupported operations

Bluetooth configuration, firmware image dumping/flashing, RGB/lighting, debounce, onboard macros and onboard button remapping are not implemented. The Bluetooth HID mode is input-only and exposes no vendor configuration collection. Reading a firmware version does not read a firmware image. No verified IF-603 updater/recovery procedure has been established; see the [firmware investigation](../research/FIRMWARE-ACCESS.md).
