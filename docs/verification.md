# Verification and evidence

[Documentation index](README.md) · [Capability ledger](CAPABILITIES.md) · [Historical UI review](UI-REVIEW.md)

This page consolidates recorded validation through **2026-12-02**. It separates implementation, deterministic regression/replay results, real application checks and physical-device evidence. It is not a claim that every check was repeated after every refactor. The coverage-hardening run below is newer than the original documentation consolidation.

**Windows has actual runtime and IF-603 device evidence. Linux has cross-build, deterministic/replay, WSLg UI and packaging evidence; native distribution execution and physical HID/evdev validation remain unverified.** Earlier Windows captures are not Linux captures.

## Current platform validation matrix

“Recorded pass” means the corresponding run reported success within the scope below. “Unverified” means no successful observation establishes it; it does not mean the feature is absent or known broken.

| Area | Windows x64 | Linux x64 | Boundary |
| --- | --- | --- | --- |
| Build and regression runner | Release solution and executable verifier recorded passing with zero warnings/errors after platform extraction | App and verifier cross-compiled on Windows with zero warnings/errors | Cross-compilation is not a native Linux build or execution |
| Protocol and platform-independent state | Deterministic checks and scripted real-driver replay passed | Linux framing, descriptors, session identity and evdev decoder/state have deterministic coverage run from Windows | Scripted transport and synthetic fault cases do not validate Linux syscalls or hardware |
| Application UI and lifecycle | All eight deployed pages opened after extraction; tester surface inspected. Earlier runs verified tray reopen/Exit and second-launch activation | WSLg launch and page rendering observed on 2026-12-03; activation, close and physical input unverified | Windows UI Automation is not Linux UI proof |
| Receiver reads and events | Actual IF-603 receiver reads, physical DPI, A5/D0 battery and physical power-off/on observed | Implemented hidraw backend; physical reads/events unverified | Receiver replies can contain cached battery while the mouse is off |
| Direct-cable reads and events | Separate cable-only enumeration, reads, physical input and six-stage DPI cycle observed | Implemented cable path; physical reads/events unverified | Cable ED and unsolicited battery/connection events remain unsupported |
| Bluetooth input (Windows) | Live BLE mouse collection observed with the receiver still enumerated: dashboard showed input-only status, tester reported relative movement/wheel counts, hardware fields stayed disabled | Not implemented | No Bluetooth configuration channel; no Bluetooth settings writes; active link-loss transitions and Linux Bluetooth remain unverified |
| Guarded hardware settings writes | Authorized receiver stage 4→3→4 and cable stage 3→2→3 roundtrips restored original settings bodies | Implemented, but no physical Linux write was performed | Not every DPI/polling value; not power-cycle persistence or firmware recovery |
| Device-specific input tester | Receiver and cable physical-input evidence exists; individual later UI-only runs had no matching input | Passive evdev implementation and deterministic decoder tests; native input unverified | Available WSL kernel lacks evdev; ordinary WSLg pointer input is not device-scoped evdev proof |
| Host-side mappings and profile feedback | Hook install/remove, isolated Ctrl+W, signed scroll delivery and non-activating overlay observed | Explicitly unavailable | Physical shift-layer gestures and arbitrary application compatibility remain unverified |
| Localization and data migration | English/pt-BR page checks, language persistence, migration integrity and accessible-name checks recorded | Shared resources/build coverage only; runtime language/data behavior unverified | No full screen-reader, 200% scaling or RTL validation |
| Packaging and installation | Self-contained app launched; per-user MSI install/upgrade/downgrade rejection/repair/uninstall and native setup welcome/cancel verified | tar bundle produced and per-user install exercised under Git Bash; `.deb`/`.rpm` built with `dpkg-deb`/`rpmbuild`, structurally verified (metadata, required paths, identical payloads) and the `.deb` payload launched under WSLg | MSI tested on development Windows, not a pristine VM; Git Bash is not Linux desktop execution; Linux packages were not installed system-wide and no pristine distribution was tested |
| Startup registration | Run-key ownership/readback and Preferences state inspected; enabled entry migrated to Hrebos executable | Desktop-session autostart implemented; actual login launch unverified | Actual Windows sign-out/sign-in was not tested either |

The most recent extraction check included a **read-only Windows receiver session**, not another hardware-write roundtrip. Earlier successful cable and receiver writes retain their recorded scope; they are not evidence of post-extraction or Linux writes.

## Windows MSI verification

WiX 5.0.2 built `HrebosCompanion-1.0.0-win-x64.msi` with embedded cabinet and native ICE validation, without warnings. The unsigned package is **49,491,037 bytes** and contains **299 app/runtime files**, excluding capture utilities and PDBs. The x64 per-user package installs under LocalAppData, with a Start menu shortcut and Windows Installer registration. The Windows minimum-build check uses the actual 64-bit CurrentBuildNumber registry value rather than MSI's legacy compatibility OS properties.

`tools/windows/verify-package.ps1` passed on the development Windows account: install 0.9.0, upgrade to 1.0.0, verify every installed file hash/shortcut target and old-product removal, reject downgrade (1603), repair a deliberately removed application DLL, verify payload again, and uninstall. The user-data sentinel and pre-existing startup command were preserved; program files and shortcut were removed. Logs: `artifacts/installer-smoke/e078a97062914be5960ab9eb3b0d55d8/`. The native welcome wizard was visually inspected; keyboard cancellation returned 1602 without installation. Screenshot: `artifacts/installer-welcome.png`.

Signing, SmartScreen reputation, pristine-machine validation and actual Windows 10 minimum-version execution remain unverified. No signing certificate was created or trusted. The app itself was not launched from the installed location in this MSI check; previously verified portable app behavior is separate evidence. Startup remains app-managed: disable it before uninstall. CI packaging/lifecycle steps were added, not remotely executed in this session.

## Coverage-hardening verification

`verify.ps1 -Coverage` passed **87 named results, zero failures**, with zero build warnings/errors. Some legacy results aggregate multiple scenarios. The production-only Windows managed-code baseline is **2,587 / 3,862 lines (66.99%)** and **1,970 / 3,518 branches (56.00%)**, collected by pinned `dotnet-coverage` 18.12.0. No pre-change instrumented baseline exists; these are current measurements, not a claimed percentage improvement. JSON, JUnit and Cobertura artifacts are written under `artifacts/test-results/Windows/` and validated by `tools/testing/check-results.py`.

The run exercises receiver authorization failures, uncertain writes, exact backup contents/order, real registry ownership, virtual transaction deadlines, monitor queue/event/reconnect/shutdown behavior, isolated atomic settings saves, preference preservation, CSV contracts, privacy allowlists, Windows observation-source fault injection and actual headless Avalonia tester/window consumers. Unexpected scripted I/O attempts are counted and latched independently, so an expected production failure cannot swallow a fixture violation.

Lifecycle regressions exposed and now cover retained Raw Input ownership after failed unregister: callbacks stop, resources remain available for cleanup retry, and mappings stay paused until ownership is released. Reset/session transitions discard stale input; device replacement invalidates displayed motion/held knowledge. Monitor subscriber isolation and asynchronous task completion are also covered.

The Linux app/verifier cross-build passed with zero warnings/errors. Windows and Linux locked restores passed after separating their app/verifier lockfiles. Linux-specific observation, startup, activation-child and runtime-path tests are implemented and included in the Ubuntu CI job, but **were not executed locally** because native Linux execution remains blocked. The GitHub workflow has been added, not remotely executed in this session.

The first integration run passed 86 results and failed one headless Reset-button lookup. The test was corrected to select the existing accessible name, then the complete Windows coverage run passed. This was a test-selector defect, not suppressed application behavior.

No physical device access, settings writes, real input registration, deployment or user-profile mutation occurred in this coverage pass. Headless control tests establish behavioral contracts, not visual rendering or accessibility certification. Injected syscall errors and virtual deadlines do not establish actual kernel cancellation, USB timeouts, opened-fd provenance, physical input delivery or power-loss durability. Those native/hardware gates remain separate.

## Ninety-percent coverage milestone

The subsequent Windows run passed **230 named results, zero failures**, with zero build warnings/errors. The unchanged production-only collector scope measured **3,676 / 3,958 lines (92.88%)** and **3,028 / 3,560 branches (85.06%)**. The prior baseline was 66.99% lines / 56.00% branches; production seams and fixes changed the denominator. No production files, native wrappers or UI classes were excluded to meet the target. The 90% line gate passed locally and is enforced in the Windows CI job. Branch coverage is reported, not represented as 90%.

Additional scenarios exercise the actual Windows mapping controller (all shortcut actions, modifiers, partial injection cleanup, focus caching and held-release shutdown), HID discovery/revalidation and overlapped completion/cancellation with injected native calls, real isolated Windows mutex/event activation across processes, isolated registry ownership, startup recovery, actual shell settings confirmation, history/session filtering and exports, diagnostics preview/export, profile editing/removal, localized scrollbars and rendered chart/icon pixel distinctions.

The new history filtering test exposed a real null-template crash during Avalonia item recycling; the template now handles cleared item data. Profile selection/removal tests also cover synchronous text-property updates so delayed text-change events cannot mark a just-loaded profile as edited. Toast expiry is tested through a controllable timer boundary rather than a scheduler-dependent sleep. Headless icon assertions inspect the shared rendered bitmap before platform-specific icon wrapping.

Both Windows and Linux app/verifier builds passed with zero warnings/errors after these changes. The report gate's isolated boundary/failure tests passed. Native Linux execution and physical hardware remain blocked/unverified; Linux has no invented coverage percentage or enforced numeric floor before its own baseline. The configured GitHub workflow has not been run remotely during this session.

The tests do not install real input hooks, inject user input, open the connected HID device, write mouse settings, modify actual startup entries or deploy the app. Remaining uncovered/native boundaries include real P/Invoke behavior, kernel USB cancellation timing, platform file pickers, some application-entry/tray glue and actual Linux runtime/hardware. The managed coverage target does not replace those separate verification gates.

## Windows input collection lookup fix

A user-reported tester regression exposed a native identity distinction absent from the original fixtures: `GetRawInputDeviceInfo` returned the mouse-class interface suffix `{378de44c-56ef-11d1-bc8c-00a0c91405dd}`, while HID enumeration returned `{4d1e55b2-f16f-11cf-88cb-001111000030}` for the same collection. Exact full-path comparison silently rejected all reports. Input lookup now translates only that known class suffix before finding the full collection instance; capability, USB identity and physical-container checks remain required. Other collections, instances and interface classes remain rejected.

The new regression fixture uses the two distinct API path shapes. The verifier passed **231 results**, and build/deployment completed with zero warnings/errors. Read-only metadata inspection changed from no match to the actual IF-603 mouse collection with relative X/Y and three main buttons. The deployed tester then received real selected-mouse movement and displayed **Live · Mappings paused** with changing motion/travel counters; the screenshot was visually inspected. No synthetic mouse input or hardware configuration writes were used. This observation does not claim a fresh test of every button/wheel or Linux input.

## Running verification deliberately

Run these from the repository root with the SDK selected by [`global.json`](../global.json). `DeviceCompanionVerify` is an executable regression runner, **not** a `dotnet test` adapter. Build setup is covered by [Development](development.md).

### Windows

```powershell
# Deterministic checks; no live device access requested
powershell -NoProfile -ExecutionPolicy Bypass -File .\verify.ps1

# Also query the actual connected device; no settings change requested
powershell -NoProfile -ExecutionPolicy Bypass -File .\verify.ps1 -LiveRead

# Explicitly prompted temporary stage change, then restoration after successful readback
powershell -NoProfile -ExecutionPolicy Bypass -File .\verify.ps1 -HardwareRoundtrip
```

[`verify.ps1`](../verify.ps1) builds by default. Use `-NoBuild` only when the corresponding Windows verifier output already exists; `-Configuration Debug` selects a Debug build. The hardware option requires typing `APPLY`.

### Linux

```bash
# Build and run the Linux verifier on a Linux host
bash verify-linux.sh

# Optional real-device reads, after scoped access has been configured
bash verify-linux.sh --live-read

# Separate, explicit hardware experiment; requires typing APPLY
bash verify-linux.sh --hardware-roundtrip
```

[`verify-linux.sh`](../verify-linux.sh) builds the Linux verifier before running it. Set `DEVICE_DOTNET` to the intended SDK executable if necessary. These are reproduction instructions, **not commands recorded as passing on native Linux**.

Close competing device tools and release the companion's live reader before a separate hardware verifier session. Run as a normal user, not root. Do not use a hardware-write option merely to check installation. A successful settings roundtrip requires complete readback before restoration; uncertainty must stop the experiment, not trigger blind retries or rollback. Preserve the pre-write backup and investigate the reported state.

## Physical-device evidence and safety limits

### Receiver

- [Original hardware evidence](../research/mouse-evidence.json) records receiver `A8A5:2255`, its Windows HID surface and the user-authorized stage **4→3→4** change. Original settings-body bytes **8..63** were restored exactly.
- [Passive capture findings](../captures/FINDINGS.md) link the original and background-repeat recordings. The repeat contains **637 mouse reports and 9 vendor reports**, complete evidence for all five standard buttons, vertical wheel and relative movement, and eight DPI transitions ending at stage 6. It did **not** restore the initial stage in software. Horizontal-pan physical support remains unknown.
- [Battery-event findings](../captures/BATTERY-FINDINGS.md) document **10 A5/D0 events**, **32 battery-query replies**, and eight exact neighboring-query matches. Two intermediate states were not independently sampled. Earlier **AE/D0** frames remain unvalidated and are ignored; device-reported percentage is not capacity or health.
- [Online-state findings](../captures/ONLINE-FINDINGS.md) document a guided physical power-off/on experiment with the receiver retained: **26 matched replies, 33 total reports, zero timeouts or I/O errors**. Battery replies remained cached while off. Receiver ED queries and AE-envelope ED notifications therefore have separate decoding and connectivity roles.

Idle sleep, out-of-range and Bluetooth link transitions are not established by the power-switch test; the later Bluetooth record is device-level enumeration only. Query success alone is not fresh mouse telemetry. Polling Hz is a configured value, not a measured report frequency or latency.

### Direct USB cable

[Direct-cable findings](../research/WIRED-USB-FINDINGS.md) record the user's cable-only setup, receiver removed, and present-only Windows enumeration of `A8A4:2255`. This is not merely charging while communicating over radio.

- [Enumeration and replies](../research/wired-usb-check.json): exact wired firmware, settings and battery framing. The cable's ED reply did not match validated receiver online framing; production cable reads do not use that query.
- [Physical input](../research/wired-input-check.json): **3,618 target reports**, **3,510 movement reports**, seven downs and seven ups for each of five buttons, and 14 positive/16 negative vertical-wheel reports in the isolated capture.
- [DPI capture](../research/wired-dpi-events.json) and [live UI observations](../research/wired-dpi-ui.json): six changes **4→5→6→1→2→3**, no queries during the capture's notification window. Cable `AA FA 00` framing differs from receiver `AA FA AE` framing. The first UI observation window received no events; the later window observed the complete cycle. An occluded final screenshot is not visual proof.
- [Authorized write result](../research/WIRED-USB-FINDINGS.md#authorized-cable-settings-writes): stage **3→2→3**, full body readback and exact original-body restoration, with durable backups before both writes. The cable header ends in `00`, whereas the receiver header ends in `01`; [source excerpts](../research/cable-write-source/excerpts.json) and [retained analysis evidence](../research/cable-write-rea-evidence.json) document its provenance.

The original integrated cable UI check was read-only. Later DPI and authorized-write sections supersede that earlier limitation, without changing what the earlier run actually tested. New physical gestures in the integrated tester, cable unplug/replug recovery and simultaneous live cable/receiver selection were not demonstrated by the isolated input capture.

### Bluetooth LE HID

A paired Windows BLE device named **`IF 603BRBT1`** (address `C6:11:8A:93:3E:6B`, container `{51D12777-CC56-52BA-B06D-EE144718F925}`) was enumerated on 2026-12-02 while the mouse was using its `A8A5:2255` receiver. The BLE HID service registered three collections: Mouse, consumer control and keyboard. The BLE identity was VID `2717`/PID `32B0`.

A 2026-12-02 read-only GATT/HID probe recorded the exposed report surface: the mouse collection (`0001`/`0002`) has a 9-byte input report, **no output report and no feature report**, with X, Y, wheel and AC Pan value caps; the consumer collection (`000C`/`0001`) has a 3-byte input and no output/feature; the keyboard collection (`0001`/`0006`) has a 9-byte input and a 2-byte output (the standard LED report) with no feature. No `FF01`/`0010` vendor collection, no battery usage page (`0x06`) and no 64-byte output report were present. GATT enumerated Generic Access, Generic Attribute, Device Information and HID, but **no Battery Service (`0x180F`)** and no device vendor service. The remaining `02F00000-...-00000000FE00` node is Windows's `BTHLEDevice\GenericATTService` (`UmPass`, provider Microsoft, `bthleenum.inf`, `DEVPKEY_Device_PresenceNotForDevice=True`), not an IF-603 configuration channel. Direct GATT access to the HID service (`0x1812`) was `AccessDenied` while Windows HID owned the device; the HID caps above are the exposed collection surface.

The input-only implementation recognizes the Bluetooth mouse collection for the input tester and publishes an input-only Bluetooth connection instead of opening a control driver. The BLE path parser, model matcher and monitor fallback have deterministic coverage.

A later Windows evaluation on 2026-12-02 switched the mouse to Bluetooth while its receiver remained enumerated. Windows then exposed the BLE mouse collection (`Present=True`, usage page `0001`/usage `0002`, 9-byte input, no output). The deployed Windows build showed **Bluetooth connected · Input only**; the input tester bound to the BLE container and reported live relative movement and wheel counts; battery/DPI/polling metrics were hidden; hardware fields were disabled; and the settings page displayed the input-only explanation. No hardware configuration write was performed. Active Bluetooth link-loss transitions and Linux Bluetooth discovery remain unverified. This record does not establish that the USB YJX protocol is reachable over Bluetooth.

### What the write results do not prove

A selected-stage roundtrip validates that path on the observed device and firmware. It does **not** establish:

- Every supported DPI-table or polling-rate choice, physical CPI accuracy, or persistence after a power cycle.
- Safe writes to unknown firmware or another mouse sharing a USB ID.
- Onboard button remapping, macros, lighting, debounce or undecoded settings fields.
- Firmware dumping, flashing, recovery or a general factory reset. A settings backup cannot restore erased firmware; see [Firmware access investigation](../research/FIRMWARE-ACCESS.md).
- Linux device permissions, native transport deadlines, cooperative locking or uninterrupted-session write checks on real hardware.

## Linux implementation and packaging

The recorded implementation pass completed the Windows solution/verifier with zero warnings/errors and exercised deterministic checks covering:

- Normalized Windows/Linux HID report framing and strict descriptor validation.
- Scripted real-driver receive ordering, stale-session/node identity and uncertain-write safety.
- Evdev fragmentation, high-resolution wheels, reset and lost-synchronization handling.
- Localization and data migration regressions.

The Linux application and verifier **cross-compiled on Windows** with zero warnings/errors. The generated `artifacts/packages/HrebosCompanion-linux-x64.tar.gz` contained a Linux ELF executable with executable archive modes, scoped udev rules, desktop/icon assets and user installers. Isolated Git Bash install/reinstall/uninstall preserved user settings. These generated artifacts are not stable documentation links or published download URLs.

Release `.deb` and `.rpm` installers are built from the same publish tree by `tools/linux/package-native.sh`; `tools/linux/verify-package.sh` checks metadata, dependencies, required paths, launcher symlink, desktop entry, device rules and that both payloads contain identical app files. Both were built on Debian 13 with `dpkg-deb` and `rpmbuild`, and the application extracted from the `.deb` launched under WSLg on 2026-12-03. The packages were verified structurally, not installed system-wide, and no pristine distribution was tested.

### Blocked native verification

Native RHEL 9.5/WSLg runtime and physical Linux HID checks remained unverified because:

- WSL execution changed to **Permission denied** during implementation.
- `sudo` required interactive authentication.
- `usbipd-win` was absent, so no supervised USB passthrough was performed.
- The available WSL kernel had HIDRAW/USBIP but no `CONFIG_INPUT_EVDEV`; it cannot supply physical evdev evidence as configured.

The user elected to continue the available verification with those prerequisites blocked. **No USB forwarding, temporary ACL change, kernel replacement or hardware configuration write occurred in the Linux implementation pass.**

A future authorized run still needs a native distribution install (RHEL or a pristine distribution), all eight pages, language/narrow-layout behavior, same-user activation, visible `--tray` behavior, close/exit, isolated data paths, scoped device permissions, real receiver/cable reads and events, and physical disconnect/reconnect behavior. Any write roundtrip is a separate deliberate hardware experiment. Physical evdev proof requires a suitable Linux kernel/host; do not replace the existing WSL kernel or substitute desktop pointer events and call that validation.

Linux remapping and per-application activation are intentionally unavailable, not pending test failures. Linux hidraw locks exclude cooperating companion instances, not every other client. An output syscall can wait for the kernel USB timeout; a user-space deadline does not prove cancellation.

## Historical milestones

These are consolidated historical results from the former README, recorded through 2026-12-02. Ordering groups related work rather than assigning unrecorded timestamps. Transient battery samples and statements that a preference “remains enabled” are not current device promises. Exact capture values remain in their original evidence files. Old Osiris names and paths refer to the installation at that milestone.

### Initial application and polling prototype

Build and deterministic protocol/input-state checks passed. The initial three-tab Windows UI was opened and visually inspected; saving disabled fallback profiles through the real UI persisted and reloaded. Real Windows hook install/removal and Ctrl+W delivery to an isolated test window passed. Physical side-button/shift-layer gestures remained unverified; no automatic mappings were left enabled by that check.

An earlier polling prototype verified live **250 ms** reads, preference persistence, unsaved-edit preservation and stage icons. It was superseded by the event-driven reader; the rapid-poll setting is not the current operating model.

### Event-driven dashboard and online-state integration

The event-driven run received **six live DPI notifications with zero full-profile queries during a 20-second window**. It verified immutable settings bytes, preserved edits, blocked stale Apply, reconciliation, paused manual reads and clean shutdown. Battery-ring states were inspected at **16px/32px** on light/dark backgrounds. No configuration writes were sent.

A separate dock/undock integration run received **three A5/D0 charge-state transitions with zero reconciliation queries in a 25-second window**. Dashboard, tray ring and tooltip followed the events without changing edits or raw settings. Regression checks rejected AE/D0, invalid percentage/charge codes and malformed framing.

Live physical power-off/on then verified offline history suppression, no cached offline snapshot, disabled Apply, preserved edits and automatic fresh reconciliation after wake. Missing-receiver and access-error UI presentations were checked separately, **not by physically unplugging the receiver**. No hardware settings were written.

### Headset (Logitech G535)

The G535 receiver (`046D:0AC4`) was enumerated on Windows: the vendor collection `FF43:0202` declares 20-byte input and output reports under ID `0x11`; the consumer collection `000C:0001` has no output. A direct charge query returned `11 FF 05 0D 0F 0A 01` — 3850 mV, discharging — which the curve maps to 54%. Automated checks cover the curve knots, reply parsing, collection ranking, the query bytes, both monitor paths, numbered framing and the descriptor parser; the regression suite also starts a headset session while the mouse session fails. Live app verification covers detection, the battery card, diagnostics entries and coexistence with the mouse. A charging transition was observed (`state=03`, 3949 mV, card showing Charging), and powering the headset off produced the receiver's error frame, an immediate `offline` read failure, the Not connected card, and automatic reconnection when it was switched back on. The consumer collection emitted Volume Increment/Decrement reports while the wheel turned. Write-only settings were applied through the UI: mic passthrough `20` then restored to `0`, with auto-off at `30` minutes; the receiver echoed both values and the journal recorded each write, while a client-side range check rejects `101`. Automated cases cover the exact write frames, range validation and queued application. Passthrough audibility was then verified in a controlled A/B: with Logitech G HUB stopped, the app wrote `0` then `100`, and a continuous capture on the headset microphone made the passthrough clearly audible at `100`. It is silent whenever no application is capturing the microphone, which matches the documented headset behavior. Linux hidraw access, mute reporting and other headset models were not exercised.

### History, diagnostics, profiles and input tester

History/session persistence and interruption, scroll transformations, support-report redaction/retention and input-state regressions passed. All seven pages were opened and visually inspected. The real receiver supplied **1,923 tester reports**, including **3 positive/7 negative wheel reports**; leaving the page stopped observation. Live battery observations persisted.

Native signed vertical/horizontal scroll delivery and the non-activating profile overlay were verified in an isolated window. A second launch reopened the existing app and exited, leaving one process. Login registration was initially inspected but left disabled; a later refinement enabled `bin\OsirisCompanion.exe --tray` and checked the registry and real Preferences screen. Actual Windows sign-out/sign-in and arbitrary application-specific scroll behavior were not exercised.

The refinement split profiles into Buttons, Scrolling and Shift layer, added a styled history table/empty state, separated diagnostics counters/timeline, and checked default/minimum window layouts.

### SDK project organization

Release solution build completed with zero warnings/errors; NuGet locked restore and executable regressions passed. A read-only hardware check and deployed dashboard inspection succeeded. Live updates and the existing login executable path were retained at that time; no hardware configuration writes were sent. Build wrappers disabled SDK CLI telemetry and ASP.NET certificate generation for subsequent invocations.

Research relocation retained all seven files involved in that move byte-for-byte. Local Markdown links and analyzer execution from outside the repository were checked without querying hardware or overwriting archived analysis. Original raw evidence remains under [research](../research/) and [captures](../captures/), not moved into documentation.

### Modularization, localization and data migration

Release solution build and executable regressions passed with zero warnings/errors, covering registry ambiguity/rejection, protocol/write guards, migration collision/retry preservation, language fallback/placeholder parity and model-separated battery sessions. A live wireless read through the extracted driver succeeded; no hardware configuration writes occurred in that refactor.

The deployed app opened all seven pages in Portuguese and English. Changing language in Preferences persisted across restart, and System language was restored on the pt-BR Windows account. Portuguese desktop and **460px-wide** Preferences screenshots were inspected. Fluent scrollbar accessible names and history-list item names were checked in Portuguese.

Legacy data files stayed hash-identical; migrated settings/backups matched, history counts were retained, enabled sign-in registration moved to `HrebosCompanion.exe`, and obsolete Osiris executable artifacts were retired. This did not exercise full screen-reader narration, 200% scaling, RTL locales, simultaneous peripherals or a new cable hardware session.

### Tester floor and platform extraction

Published-build screenshots at **1060px and 460px** verified that the report-driven grid filled the visualization container rather than a fixed **280×360** inset. Artwork stayed centered, scaled down only when necessary and did not enlarge with the floor. Counters/controls remained outside it; movement and animation-consent behavior were unchanged by that layout pass.

After Linux platform extraction, a live Windows receiver read succeeded, all seven deployed Windows pages opened, and the tester surface was visually inspected. The cross-build, replay and packaging results—and the blocked native Linux checks—are recorded [above](#linux-implementation-and-packaging).

## Device Companion 2.0.0 licensing and rename (2026-12-03)

The project became **Device Companion** at version **2.0.0**, licensed **AGPL-3.0-only** with a DCO
contribution policy. First-party code, build identity, packaging, data/startup migration and
maintained documentation were renamed together; the Hrebos Osiris IF-603 remains the only supported
device, and `If603Definition.Id` stays `hrebos.osiris-if603` because battery history is keyed by it.
The MSI keeps UpgradeCode `DA74964F-CE98-4466-9C67-27923EBC3CA6` so 2.0.0 replaces an installed
Hrebos Companion 1.x.

| Check | Command | Result |
| --- | --- | --- |
| Regression suite | `./verify.ps1` | 242 results, 0 failed |
| Coverage gate | `./verify.ps1 -Coverage` then `python tools/testing/check-results.py artifacts/test-results/Windows --minimum-line 90` | 4027/4320 production lines (93.22%), 3306/3874 branches (85.34%); gate passes |
| Windows build and deployment | `./build.ps1` | Success, 0 warnings/0 errors; `bin\DeviceCompanion.exe` deployed; predecessor binaries retired from `bin/` |
| Locked restores | `dotnet restore tests/DeviceCompanionVerify/DeviceCompanionVerify.csproj -p:DevicePlatform=Windows|Linux --locked-mode` | Both accepted the renamed project keys |
| MSI build | `pwsh -NoProfile -File tools/windows/package.ps1 -Version 2.0.0` | `DeviceCompanion-2.0.0-win-x64.msi`, 49,503,902 bytes, 302 payload files, SHA-256 `c47b160ca1ac28b3f08047fac0a3cbb5098c8c3a8ab9cc18c4bde4a5f083d741` |
| Source archive (Windows) | same command | `DeviceCompanion-2.0.0-source.zip`, 216 entries, 696,892 bytes; contains `LICENSE`, `THIRD-PARTY-NOTICES.md`, `SOURCE.md`, `CONTRIBUTING.md`, `DCO` and `src/DeviceCompanion/DeviceCompanion.csproj`, with no `bin/` or `artifacts/` paths |
| MSI install/repair/uninstall | `pwsh -NoProfile -File tools/windows/verify-package.ps1 -Msi artifacts/packages/DeviceCompanion-2.0.0-win-x64.msi` | Install exit 0; 302 installed file hashes plus installed `LICENSE`, `THIRD-PARTY-NOTICES.md`, `SOURCE.md` and Start menu target verified; repair after deleting `DeviceCompanion.dll`; payload re-verified; uninstall removed program files and shortcut and left the product state at -1 |
| Linux cross-build | `bash build-linux.sh` | Success, 0 warnings/0 errors; `artifacts/publish/linux-x64/DeviceCompanion/DeviceCompanion` |
| Linux packaging | `bash tools/linux/package.sh 2.0.0` | `DeviceCompanion-2.0.0-linux-x64.tar.gz` (44,850,728 bytes) with app, launcher, udev rules, icon and the three legal/source files; `DeviceCompanion-2.0.0-source.tar.gz` validated for the same six required paths |
| DCO fixtures | `python tools/testing/test_check_dco.py` | 6 cases pass, including a missing sign-off and a skipped merge commit |
| DCO gate | `python tools/testing/check-dco.py --base <sha>` | 0 commits flagged at the current `HEAD` (this work is uncommitted); against the initial commit it correctly flags the three pre-policy commits by SHA and exits 1 |
| Brand scan | `rg -n -i "hrebos|osiris" src tests packaging tools *.sln *.ps1 *.sh README.md docs --glob '!docs/UI-REVIEW.md' --glob '!docs/verification.md' --glob '!docs/CAPABILITIES.md'` | Only allowed hits: device vendor/identity lines, legacy migration identifiers/paths, and factual compatibility or disclaimer text |

### Live application evidence

`bin/DeviceCompanion.exe` was launched against the real desktop. Windows UI Automation reported the
window title and sidebar heading **Device Companion**, the sidebar/Preferences copies
“Iniciar Device Companion na bandeja ao entrar” and “Sair do Device Companion”, the visible footer
`Dispositivos compatíveis: IF-603`, and no `Hrebos Companion` or `Osiris` product identity. The support
report's `Application` field is `AppIdentity.Name`, now `Device Companion`. The application exited
through its own Preferences action (process count 0).

On first launch it copied the existing `%LOCALAPPDATA%\HrebosCompanion` settings/history into
`%LOCALAPPDATA%\DeviceCompanion`, wrote `.legacy-migration-complete`, and left the original folder
untouched. The installer did not change app-managed startup: the pre-existing `HrebosCompanion` Run
value remained and no `DeviceCompanion` value was written.

`docs/images/input-tester.png` was replaced with a new 1060×800 capture of the Input tester page
showing that sidebar and footer. The interactive session was locked, so `CopyFromScreen` returned the
lock screen; the window was captured with `PrintWindow(PW_RENDERFULLCONTENT)` instead, and the image
was inspected after capture.

### Limits of this run

- The upgrader path was not exercised: `-PreviousMsi artifacts/packages/HrebosCompanion-1.1.0-win-x64.msi`
  was intentionally skipped because it would rewrite the developer's real installed 1.1.0 product and
  no clean Windows test account was available. Upgrade continuity and leftover-free removal therefore
  remain **unverified**; only the retained UpgradeCode and the verifier's predecessor-footprint
  assertion cover it statically.
- No native Linux execution, package installation, autostart migration or device access was tested;
  only the cross-build and archive contents are recorded.
- The 2.0.0 change is uncommitted in this workspace, so no commit carries a DCO sign-off yet. Existing
  history predates the policy and is not retroactively signed.
- `pwsh` was required for the packaging scripts on this host: Windows PowerShell 5.1 resolved a
  PowerShell 7 `Microsoft.PowerShell.Utility` module from `PSModulePath` and lost `Get-FileHash`. The
  Linux packaging scripts need GNU tar, which the host's default `tar` was not; they were run with
  GNU tar 1.35 explicitly.

## Enriched post-mortem diagnostics (2026-12-04)

[`Diagnostics.cs`](../src/DeviceCompanion/Diagnostics.cs) records a leveled, categorized session log (`info`/`warning`/`error`)
that any peripheral driver feeds through `IDiagnosticSink`. Events carry an open category and an
invariant reason mapped from the exception type, never an exception message. The in-memory timeline
keeps the newest **500** entries and counts drops; `diagnostics/session.jsonl` mirrors the exported
fields, rotates to `previous.jsonl` and leaves `.session-open` behind only on an unexpected end. The
page shows warnings, errors and the startup summary; Preview/export and **Report a problem…** carry
every level. The support report is schema 2 with retry/reconnect/settings-write counters, an
environment inventory of relative file names and backup count, and the previous session's verdict.
**Report a problem…** copies the JSON, fills the issue form's version field and heads the timeline
with the platform and connection.

| Check | Command | Result |
| --- | --- | --- |
| Regression suite and coverage gate | `./verify.ps1 -Coverage` | **252** results, 0 failed; **4574/4919** production lines (92.99%); gate passes |
| Windows and Linux builds | `dotnet build src/DeviceCompanion/DeviceCompanion.csproj -p:DevicePlatform=Windows\|Linux -c Release` | 0 warnings, 0 errors |
| Self-contained deploy | `./build.ps1` | win-x64 self-contained publish deployed to `bin/`; `bin\DeviceCompanion.exe` started with `DOTNET_ROOT` pointing at a nonexistent path and `DOTNET_MULTILEVEL_LOOKUP=0` |
| Live page | `bin/DeviceCompanion.exe`, real receiver | startup row and no ordinary info rows; a wireless read failure produced `Warning Device … read-failed` plus the unavailable warning, and the last-failure line named the newest failure |
| Live report | **Report a problem…** | `Schema == 2`, 20 events (18 info, 2 warning), `JournalFailures == 0`, JSON on the clipboard, timeline prefilled |
| Issue form | live Brave address bar and form | `&version=1.0.0 · 0851732 · win-x64` filled; platform and connection head the timeline (the local build reports the default assembly version; release builds pass the tag) |
| Dropdown prefill probe | `?platform=…&connection=…`, also before `template` | GitHub leaves both selects at `None`, so no dropdown parameters are sent |
| Unclean session | forced process kill, restart | `.session-open` retained, `Warning Session` previous-unclean row, `PreviousSession.CleanExit == false`, previous 20 events in the report |
| Clean session | **Preferences → Exit Device Companion**, restart | marker removed, `lifecycle exit` last journal row, no warning row, `PreviousSession.CleanExit == true` |

### Limits of this run

- The live checks ran on the developer desktop with the real receiver; the mouse was offline during
  part of the session, and no hardware settings write was performed.
- GitHub's issue-form prefill ignores dropdown fields, so platform and connection are offered as the
  timeline head rather than preselected; free-text fields and the privacy checkbox stay with the
  reporter.
- MSI install/repair/upgrade remains verified by `tools/windows/verify-package.ps1` in CI, not
  repeated on this desktop.

## Peripheral platform pivot and generic profiles (2026-12-04)

The shell, device model and configuration format were generalized: built-in profiles and user descriptors now share one validated JSON format, one session contract and one rendered view per profile.

### Evidence from this run

- Windows regression suite: **293 passed; 0 failed** (headless; no hardware reads or settings writes).
- Linux Release build: 0 errors, 0 warnings; Linux verifier build used by `verify-linux.sh`.
- Device-config gate: `verify.ps1 -ValidateConfigs` and `verify-linux.sh --validate-configs` validate **2 built-in configs**; CI runs the same steps on both matrix legs, and a `device-config.repo` regression validates the repository copy locally.
- Generic shell (headless, three profiles: pointer, audio, keyboard descriptor): three chips/cards/panels, unseen profiles hidden, seen-offline retention, selected-session history and diagnostics rows, descriptor history and low-battery tracking, one tray row per seen session, gauge ordering by profile order, stage badge from the pointer, Device support rows for built-ins/accepted/rejected files, and a support-report device list with descriptor contents excluded.
- Config and loader: strict parser rejections (unknown/duplicate fields, schema/protocol/context, capability sets, index/mask/shift/query/prefix bounds, duplicate IDs, reserved built-in IDs, 32-file and 64 KiB limits, missing directory).
- Descriptor protocol: exact payload decode, invalid sentinel, prefix and charging-map mismatch, one write per poll, timeout → offline, recovery, admission detection and built-in shadowing.
- Issue forms: bug and device-support YAML parsed by a subset reader; `device`/`device-category`/connection options and the chooser link asserted; `IssuePrefill` emits the `device` parameter inside the timeline URL budget; conduct file and links asserted.
- Pointer type rename: sweep clean; suite count returned to the previous baseline.
- Live hardware check (2026-12-04, after the pivot): the config-driven IF-603 profile matched the receiver endpoint and read `transport=WirelessReceiver`, `firmware=YJX.co.mouse…`, `battery=93`, `stage=3`, `dpi=1600`, `poll-code=3` with no settings write. The G535 vendor collection (`FF43:0202`, report 17, 19-byte payloads) enumerated alongside it; both built-in profiles were visible in the running app.
- Screenshots recaptured from the running Windows build at 1060×800 in English: `overview-dark.png`, `overview-light.png`, `input-tester.png` and `device-support.png`; the tray strip and social card were regenerated from the same build.
- Startup regression found and fixed while capturing: a profile with stored history made the app select it before the history view existed, throwing a null reference at launch. Selection now runs after the history view is constructed, and `shell.seen-from-history` covers the path. Suite count after the fix: **294 passed; 0 failed**.

### Limits of this run

- The live check is read-only; no settings write was performed during this change. The capture machine had the IF-603 receiver and the G535 connected; cable behavior was not re-exercised.
- Descriptor support is read-only battery/charging. No descriptor was verified against physical third-party hardware, and no keyboard/controller built-in driver exists or is claimed.
- Linux remains cross-built and packaged, not physically verified.

## Remaining validation gaps

- Native Linux runtime/UI, permissions, hardware HID and physical evdev checks.
- Full screen-reader narration, complete keyboard-only workflows, high-contrast mode, 200% scaling and RTL locales. Accessible-name and contrast checks are useful but not accessibility certification.
- Actual sign-in startup, clean-machine installation/signing validation and broad application-specific mapping/scroll compatibility.
- Physical shift-layer gesture coverage, horizontal-pan hardware capability, receiver sleep/range, Bluetooth link-loss transitions, Linux Bluetooth discovery, and the untested cable lifecycle cases identified above.
- Every DPI/polling value, power-cycle settings persistence and unsupported firmware/device compatibility.

For byte-level protocol confidence and candidate interpretations, use the [capability ledger](CAPABILITIES.md). Keep new observations labeled by platform, transport, firmware, acquisition method and exact limitations rather than promoting historical success to universal support.
