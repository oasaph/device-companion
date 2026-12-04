# Architecture

Device Companion is one Avalonia desktop application with shared device logic and compile-selected Windows/Linux backends. It ships two built-in profiles — the Hrebos Osiris IF-603 pointer and the Logitech G535 audio device — and admits read-only JSON descriptors for other HID devices. This page explains the implementation boundaries and the safeguards that a contribution must preserve; it does not establish hardware validation for a new platform or model.

Return to the [documentation index](README.md) or [project README](../README.md). See [development](development.md) for build/tool commands and [verification](verification.md) for evidence and remaining validation limits.

## Keep the project graph small

[`DeviceCompanion.sln`](../DeviceCompanion.sln) contains the app, executable regression runner and three Windows capture utilities. The application remains a single project, [`src/DeviceCompanion/DeviceCompanion.csproj`](../src/DeviceCompanion/DeviceCompanion.csproj), rather than separate UI, protocol and platform assemblies.

[`Directory.Build.props`](../Directory.Build.props) selects `DevicePlatform` from the host by default and accepts only `Windows` or `Linux`. The app project selects the target framework, a singular target runtime and compilation symbol, and excludes the opposite platform's source directory. Build outputs include the runtime suffix; restore support alone (`RuntimeIdentifiers`) is not used as a substitute for selecting the runtime:

| Build | Framework and runtime | Native source included |
| --- | --- | --- |
| Windows | `net10.0-windows`, `win-x64`, `DEVICE_WINDOWS` | `Platform/Windows/` |
| Linux | `net10.0`, `linux-x64`, `DEVICE_LINUX` | `Platform/Linux/` |

Both targets use Avalonia 12.2.1 and x64. Windows Forms is enabled only for Windows native input integration; application screens are code-built Avalonia controls. The standalone Windows investigation utilities also use Windows Forms. Linux build scripts target the app/verifier projects rather than the Windows-capture solution.

`DeviceCompanionVerify` references the app assembly and has friend access to its internals. `PassiveCapture` also has friend access for structured discovery. Public APIs are not expanded merely to make tests possible. `src/DeviceCompanion` is the application root, not a device implementation; model-specific codec code lives under `Devices/If603` and `Devices/Headset`, reviewed configs under `devices/`, and the generic profile/session/plugin layers under `Devices/Config`, `Devices/Sessions` and `Devices/Plugins`. Application and test code use the `DeviceCompanion` namespace; embedded localization resources use `DeviceCompanion.Localization.*`.

## Follow the shared device path

```mermaid
flowchart TD
    UI["Avalonia UI: one view per profile"] --> Host["PeripheralHost"]
    Host --> Pointer["PointerSession"]
    Host --> Audio["AudioSession"]
    Host --> Descriptor["DescriptorSession"]
    Pointer --> Monitor["PointerMonitor"]
    Monitor --> Registry["PeripheralRegistry"]
    Registry --> Definition["PeripheralDefinition / IPeripheralDriver"]
    Definition --> Driver["If603Definition / MouseDevice / Protocol"]
    Audio --> Headset["HeadsetMonitor"]
    Headset --> Codec["HeadsetDevice / g535 codec"]
    Descriptor --> Query["declared query + reply layout"]
    Registry --> HID["IHidBackend / IHidReportTransport"]
    Descriptor --> HID
    HID --> Windows["Windows HID"]
    HID --> Linux["Linux hidraw"]
    UI --> Input["IMouseObservationSource"]
    Input --> Raw["Windows Raw Input"]
    Input --> Evdev["Linux evdev"]
    UI --> Platform["PlatformServices: lifecycle and optional mappings"]
```

These are responsibilities inside the project, not independent processes or a plug-in loader.

| Shared area | Responsibility |
| --- | --- |
| [`Devices/PeripheralDefinition.cs`](../src/DeviceCompanion/Devices/PeripheralDefinition.cs) | Model capabilities, settings limits, transport identities, selection/open contract and `IPeripheralDriver`. |
| [`Devices/PeripheralRegistry.cs`](../src/DeviceCompanion/Devices/PeripheralRegistry.cs) | Explicit model registration, ambiguity rejection, discovery and transport ownership transfer. |
| [`Devices/Transport/HidEndpoint.cs`](../src/DeviceCompanion/Devices/Transport/HidEndpoint.cs) | Structured endpoint/input identity, backend/transport contracts and normalized framing helpers. |
| [`Devices/Transport/HidReportDescriptor.cs`](../src/DeviceCompanion/Devices/Transport/HidReportDescriptor.cs) | Bounded HID report descriptor parsing used to establish a schema, not to infer protocol commands. |
| [`Devices/If603/`](../src/DeviceCompanion/Devices/If603/) | IF-603 identity, firmware restrictions, packet codecs, notifications, backups and guarded write/readback policy. |
| [`PointerMonitor.cs`](../src/DeviceCompanion/PointerMonitor.cs) | Sole worker ownership of its selected driver, request serialization and notification/reconciliation orchestration. |
| [`Devices/Sessions/`](../src/DeviceCompanion/Devices/Sessions/) | `IPeripheralSession` plus the pointer and audio adapters that give every profile one state and one `Changed` event. |
| [`Devices/PeripheralHost.cs`](../src/DeviceCompanion/Devices/PeripheralHost.cs) | Creates one session per profile, fans out lifecycle calls and owns profile ordering. |
| [`Devices/Config/`](../src/DeviceCompanion/Devices/Config/) | `DeviceConfig`, the single strict JSON validator, the embedded-config catalog and the descriptor decoder. |
| [`Devices/Plugins/`](../src/DeviceCompanion/Devices/Plugins/) | User descriptor loading, the read-only session and its diagnostics. |
| [`Input/`](../src/DeviceCompanion/Input/) | Observation contracts, input state, Raw Input/evdev decoding helpers and mapping-controller interface. |
| [`InputProfiles.cs`](../src/DeviceCompanion/InputProfiles.cs) | Persisted settings/profile models and pure mapping/press-state helpers. |
| `MainWindow` partials, `Ui`, `InputTester`, `BatteryHistoryView` | Shell, dashboard, settings/preferences, common controls and presentation. |
| `AppPaths`, `BatteryHistory`, `Diagnostics`, `Localization/` | Local storage, history continuity, bounded support reporting and translated resources. |

Shared transport contracts live under `Devices/Transport`; native I/O implementations live under `Platform/Windows` and `Platform/Linux`.

## Render profiles, not device kinds

The shell never switches on a device kind. `PeripheralHost` exposes `Profiles` in registration order: the two built-in profiles first, then user descriptors sorted by display name and persisted ID. For each profile the shell builds one chip, one Overview card and one Settings panel:

| Profile surface | Built-in pointer | Built-in audio | Descriptor |
| --- | --- | --- | --- |
| `IPeripheralSession.Profile` | `If603Definition` | `HeadsetDefinition` | `DescriptorDefinition` |
| `IPointerSession` | present | absent | absent |
| `IAudioSession` | absent | present | absent |
| Settings | DPI/polling editor | mic passthrough / auto-off | read-only note and folder action |
| Artwork | brand drawing | brand drawing | drawn category glyph |

A profile is "seen" when it was added by the user and either connected in this session or left history behind; unseen profiles have no chip, card, panel or tray row. A seen offline profile keeps its place and states that it is offline. History recording, low-battery notifications, the tray gauge, diagnostics rows and the support-report device list are shell responsibilities driven by `PeripheralSessionState`, so a descriptor gets them without any extra code.

## One config format, two codecs

`devices/if603.json` and `devices/g535.json` are embedded resources and the source of truth for identity, category, capabilities, matching rules and UI ranges. `DeviceConfigCatalog` parses them through `DeviceConfigLoader.Parse` at first use and exposes the constructed `If603Definition` and `HeadsetDefinition`. A missing or invalid embedded resource throws `InvalidDataException` naming the resource and reason.

`DeviceConfigLoader.Parse` is the only schema implementation. The same method validates built-in and user files; the `allowBuiltIn` flag governs which protocols, fields and capability sets are legal:

| Context | Protocol | Required sections |
| --- | --- | --- |
| Built-in pointer | `builtin.if603` | matches, input identities, pointer ranges, exact capability set |
| Built-in audio | `builtin.g535` | matches with unique priorities, audio ranges, exact capability set |
| User descriptor | `descriptor.v1` | battery read; no built-in-only fields |

The protocol bytes stay compiled. `builtin.if603` selects `MouseDevice`/`Protocol`; `builtin.g535` selects the HID++ charge codec and voltage curve. There is no scripting or assembly loading in a config.

## Treat descriptors as data

`PeripheralPluginLoader` reads only top-level `*.json` files from the data directory, in ordinal file order, rejecting reparse points, files above 64 KiB and anything past the 32-file limit without reading it. Each accepted file becomes a `DescriptorDefinition`; each rejected file becomes a `PluginIssue` carrying only a base file name and a reason code, never content or a full path.

`DescriptorSession` runs one worker, sends the declared query once per poll, accepts only replies with the declared prefix, and decodes percentage and charging with the declared masks and shifts. It has no settings path, no input observation and no write other than that query. A timeout, open failure or invalid reply closes the handle, writes `plugin-read-failed` once per streak, marks the device offline and retries after three seconds; recovery writes `plugin-recovered`.

The loader and session never resolve URLs, read paths from the descriptor, spawn processes, load assemblies or write outside the data directory. Descriptor file names and contents are excluded from support reports.

## Resolve identity by precedence

- Built-in profiles match first. A descriptor that also matches a built-in endpoint is ignored there and logs `plugin-shadowed` once.
- Two descriptors claiming the same endpoint keep it closed and log `plugin-ambiguous`; the app never guesses.
- A descriptor matches USB only and exactly one declared rule must match every declared value: vendor ID, product ID, interface, usage page, usage, report ID and payload sizes. The physical path is not part of the identity.
- Admission uses the existing `DeviceCandidate` flow with `ModelId = plugin.<id>`; accept/decline persistence and the manual Add path are unchanged.

## Keep persisted ids stable

`hrebos.osiris-if603`, `logitech.g535` and `plugin.<descriptor-id>` are persisted keys in `AddedDevices`/`DeclinedDevices`, battery history and diagnostics. Renaming a built-in ID would orphan history and admission decisions, so it is not allowed. A user descriptor cannot reuse a built-in ID; the loader rejects it as `duplicate-id`.

The pointer codec, input-observation and mapping types (`MouseDevice`, `IMouseObservationSource`, `MouseObservationStatus`, `MouseAction`, `MouseInput`) stay pointer-specific. They describe input mapping behaviour, not the generic peripheral boundary, and renaming them would imply a generality the implementation does not have.

## Separate OS services from model capabilities

[`Platform/PlatformServices.cs`](../src/DeviceCompanion/Platform/PlatformServices.cs) is the compile-selected composition point. Its lazy construction must remain safe for a verifier or capture host that has not started Avalonia or the GUI entry point. It supplies HID access, observation and mapping factories, startup registration, single-instance services, folder opening and desktop policy.

| Concern | Windows implementation | Linux implementation |
| --- | --- | --- |
| Control HID | `WindowsHidBackend`, `WindowsHidReportTransport`, `WindowsHidPath` | `LinuxHidBackend`, `LinuxHidReportTransport`, `LinuxDeviceDiscovery`, `LinuxNative` |
| Bluetooth HID input | `WindowsHidBackend` (`IBluetoothInputDiscovery`) | Not implemented |
| Bluetooth control | None; the BLE HID mode exposes no vendor collection | None |
| Mouse observation | `WindowsMouseObservationSource` | `LinuxEvdevObservationSource`, `EvdevNative` |
| Host mappings | `InputController` in `WindowsInputController.cs` | No controller; factory returns `null` and `SupportsMappings` is false |
| Single instance | `WindowsSingleInstanceService` | `LinuxSingleInstanceService`, `LinuxRuntimeDirectory` |
| Startup and desktop integration | `WindowsDesktopIntegration.cs` | `LinuxStartupRegistration.cs` |

All native files are under [`Platform/Windows/`](../src/DeviceCompanion/Platform/Windows/) or [`Platform/Linux/`](../src/DeviceCompanion/Platform/Linux/).

`PeripheralCapabilities` describes the model's hardware functions. It is not a permission grant and does not imply that the OS supplies every host-side feature. Linux can have a functioning control channel while evdev input observation is unavailable; Linux mappings and foreground-application activation remain unsupported. Saving unrelated preferences must preserve saved mapping data rather than rewriting it as disabled merely because the current platform cannot execute it.

[`Program.cs`](../src/DeviceCompanion/Program.cs) acquires the GUI instance service before starting Avalonia. A capture or verifier obtains backend services without acquiring that GUI activation lock. Windows supports close-to-tray; Linux does not create a tray-dependent background lifecycle. Linux close exits, and `--tray` does not hide the window.

## Treat identity and framing as trust boundaries

`HidEndpoint` carries native path, physical grouping identity, observed USB metadata and report schema. A path is a locator, not sufficient evidence of model compatibility. `PeripheralInputIdentity` separately describes a mouse input collection and its required capabilities.

Two control models are registered, each with its own matcher, worker and handle. The IF-603 control match requires all of these properties:

- USB bus and either cable `A8A4:2255` or receiver `A8A5:2255`.
- Interface `02`, usage page `FF01`, usage `0010`.
- Report ID zero, 64-byte input payload, 64-byte output payload and no feature payload.

The input tester matches interface `00`, a mouse with relative X/Y and the three main buttons, and a nonempty physical identity. The selected control device's physical identity binds the tester to that device rather than combining every matching mouse.

The Logitech G535 match requires USB bus, VID `046D`, PID `0AC4`, numbered reports, and application usage `FF43:0202` or `000C:0001`. On the tested receiver only `FF43:0202` declares an output report: input and output are 20 bytes each under report ID `11`, and the consumer collection has no output. The headset has no settings readback surface: mic passthrough and auto-off are write-only, and only the echo of the applied value confirms a write.

The paired Bluetooth LE HID mode is separate from the USB control paths. It registers standard mouse, consumer and keyboard collections under VID `2717`/PID `32B0`; Windows also reports a Bluetooth HID service. No `FF01`/`0010` vendor collection is registered, so there is no control transport to open. The registry matches the Bluetooth mouse collection for input observation only, and Bluetooth settings writes are rejected at the identity and protocol guards. Bluetooth fallback is used when no cable or receiver candidate exists, or after an open receiver control channel does not report the mouse online while a matching Bluetooth input collection is present.

Windows obtains HID/SetupAPI metadata and uses a container identity to group collections. Linux obtains USB ancestry through libudev/sysfs and checks the report descriptor. The opened endpoint is revalidated, including Linux file-descriptor-to-sysfs identity, rather than trusting an enumerated `/dev/hidrawN` name after a device replacement.

The transport contract exposes **64-byte protocol payloads** to the IF-603 driver:

| Boundary | Input | Output |
| --- | --- | --- |
| Windows native HID | 65 bytes including leading zero report ID; strip only validated framing | 65 bytes including leading zero report ID |
| Linux native hidraw | Exactly 64 unnumbered bytes; do not strip byte zero | Prefix the 64-byte payload with a zero report ID for a 65-byte write |
| Shared IF-603 driver | 64-byte payload beginning with its protocol marker | 64-byte protocol payload |
| Windows native HID (G535) | 20 bytes including report ID `11`; strip the ID byte | 20 bytes including report ID `11` |
| Linux native hidraw (G535) | Numbered frame; a short reply is zero-padded to the declared payload | Report ID `11` followed by a 19-byte payload |
| Shared G535 driver | 19-byte payload `FF 05 0D <mV hi> <mV lo> <state> 00…` | Same 19-byte payload after the report ID |

Malformed lengths, report IDs or schemas are rejected rather than repaired by guessing. Each native open creates a new `SessionIdentity` object. It is not a device-node string, persistent serial number or substitute for `PhysicalId`.

Windows report I/O owns exclusive handles and drains overlapped completion/cancellation before releasing resources. Linux uses a cooperative per-endpoint `flock`; unrelated hidraw programs can still compete. A Linux output syscall can wait for the kernel USB timeout even with nonblocking flags. The implementation keeps its descriptor and buffer alive until that call returns, accounts for elapsed time, and does not retry short/failed writes or pretend a user-space timeout cancelled the kernel operation.

## Serialize telemetry and settings operations

`PointerMonitor` owns its `IPeripheralDriver` on one worker. UI requests enter its queue; callers do not concurrently read the same transport. Apply requests freeze caller-owned arrays and snapshot identity before crossing the thread boundary.

Monitor events run on the worker. Subscribers must dispatch presentation work to the UI thread, not block the worker waiting for UI work. Snapshot presentation consumes the `SnapshotReceived` event, not an awaited request result as a second update: a newer notification can already have arrived when that task resumes.

`PeripheralRegistry` rejects overlapping model matches and mixed-model candidates instead of resolving them by registration order. The IF-603 selection policy prefers a single cable over receivers, rejects multiple cables, and rejects multiple receivers when no cable is selected. Opening a driver transfers ownership of its validated transport; failure during construction disposes that transport.

`HeadsetMonitor` is a second, independent worker. It probes the vendor collection first, sends the HID++ 1.0 charge query (`11 FF 05 0D`, 20-byte output report), and accepts the reply `11 FF 05 0D <mV> <state>`. State `01` is discharging and `03` is charging; millivolts map through the G535 knots (4175/3817/3766/3730/3664/3310 mV to 100/50/30/20/5/0 %) with linear interpolation, and a value below 3310 mV is not reported as a percentage. The two monitors share no handle, thread or failure domain: a mouse error cannot stall headset reads and vice versa.

The microphone must be captured by an application for passthrough to be audible; the headset does not monitor continuously. Mic passthrough (`04 1D <0–100>`) and auto-off (`05 2D <0|1|2|5|10|15|30>`) are write-only: the receiver echoes the applied byte but exposes no readback. Writes are queued to the headset worker and executed between reads, so they never interleave with a battery query; the client validates both ranges before queueing, and the UI labels the values as suggested defaults rather than current device state. When the headset is powered off, the receiver still answers with a HID++ error frame (`FF FF 05 0D <error>`). The driver recognizes it as an offline state immediately instead of waiting for the read timeout, and the monitor retries quietly until the headset returns. The receiver's consumer collection (`000C:0001`) declares Volume Decrement/Increment button usages (`00EA`/`00E9`) and emits them while the wheel turns; the app does not consume that collection, and no mute usage is declared.

`PointerMonitor` publishes a Bluetooth input-only connection when no control device can be opened, or when an open receiver control channel does not report the mouse online, and a matching BLE mouse collection is present. It carries the physical identity so the input tester can bind, but it creates no `IPeripheralDriver`, reads no vendor telemetry and clears the active model on Bluetooth disconnect. A cable or receiver that reports the mouse online takes precedence.

Receiver connectivity uses validated ED replies/events and connection generations; cached battery data is not proof that the mouse is online. Cable snapshots establish availability through successful firmware/settings/battery reads and do not issue receiver-only ED queries. The driver routes supported notifications independently of command replies while preserving receive order. Displayed DPI changes do not synthesize an editable settings packet.

## Preserve write safety across every layer

User consent and confirmation are UI responsibilities; the driver still independently checks identity, firmware and fresh state. Do not rely on a disabled button as the only protection against an unsafe write.

The production IF-603 Apply path:

1. Requires the registered model, matching transport, device path and physical identity. Linux additionally requires the exact still-open `SessionIdentity` from the editor snapshot.
2. Validates requested values and rechecks online state, firmware eligibility, connection generation and the complete fresh settings packet against the editor's starting snapshot.
3. Builds a transport-specific settings command while preserving unknown settings-body bytes. An unchanged request sends no settings command.
4. Saves an exact durable pre-write backup before mutation, then drains queued notifications. A changed DPI revision or connection lifecycle blocks the write. Receiver preflight checks ED; cable preflight re-reads settings.
5. Sends the settings command once and reads back the complete settings body. Only matching readback establishes success.
6. Reports an uncertain write with its backup context; it never automatically retries or blindly rolls back.

The approved firmware and cable/receiver envelopes live in [`Protocol.cs`](../src/DeviceCompanion/Devices/If603/Protocol.cs), not in a universal device codec. Linux's uninterrupted-session requirement is intentional: pausing live updates releases the control session, so the editor needs a new live snapshot before Apply. Windows retains guarded reacquisition for paused operation; do not impose Linux session equality indiscriminately on that path.

A settings backup is not firmware recovery. No firmware flashing, arbitrary command scanning or general backup-packet replay is part of this boundary.

## Keep input observation separate from mappings

[`IMouseObservationSource`](../src/DeviceCompanion/Input/IMouseObservationSource.cs) starts with a selected physical identity and emits normalized `MouseObservation` values plus explicit availability status. `InputTester` consumes observations; shared input state and projection logic should not depend on Win32 handles or Linux descriptors.

Windows observation uses Raw Input through an invisible message sink. Linux observation uses passive, device-scoped evdev, without grabbing devices or injecting events. [`EvdevDecoder`](../src/DeviceCompanion/Input/EvdevDecoder.cs) handles frame boundaries, partial native records, wheel units and lost synchronization. Button baselines restore knowledge without manufacturing press/release counts. Stop/reset/device changes invalidate partial observations rather than inventing missing releases.

Vendor DPI telemetry is a separate channel from mouse motion/button reports. The tester can keep presenting vendor DPI while raw input is unavailable; it must not report movement readiness in that condition. Windows host mappings pause while raw testing owns observation. Linux has no native mapping implementation to pause and must not claim otherwise.

The Windows low-level mapping hook is not device-specific: it applies to pointing devices generally. It must not be described as having the physical-device isolation of the input tester. Shared profile/state code does not make that Windows hook portable to Linux.

## Keep storage and localization shared where possible

[`AppPaths`](../src/DeviceCompanion/AppPaths.cs) resolves one persistent data root per process. Windows uses `%LOCALAPPDATA%/DeviceCompanion` and copy-only migration from `%LOCALAPPDATA%/HrebosCompanion`, then from the older `%LOCALAPPDATA%/Osiris`; the first source wins for duplicated files, existing destination files are never overwritten, and a marker commits only after every copy succeeds. Linux uses an absolute `XDG_DATA_HOME` root or `~/.local/share/DeviceCompanion` and copies a sibling `HrebosCompanion` directory the same way, without importing mounted Windows data automatically. Linux desktop autostart uses the config root; transient locks/sockets belong to private runtime storage, not persistent profile data.

Battery history records observed samples and continuity boundaries, not inferred earlier readings. Model IDs keep history attributable to the selected model. Diagnostics/support reporting is a separate allowlisted presentation, not a raw-packet export. Device paths, physical IDs and capture content must not leak into that support report simply because they are available to the driver.

[`Diagnostics.cs`](../src/DeviceCompanion/Diagnostics.cs) is a leveled, categorized session log in which any peripheral driver can emit `info`, `warning` or `error` under an open category (`kind`) and an open invariant reason slug. Category labels come from `Views.Diagnostics.Kind.<kind>` with a fallback, so a new driver adds events without touching the reporter. The in-memory timeline keeps the newest 500 entries and counts each drop; `warning` and `error` entries also update the last-failure summary. The Diagnostics page shows only warnings, errors and the single `startup` summary entry, while Preview/export and **Report a problem…** carry every level.

[`DiagnosticsJournal.cs`](../src/DeviceCompanion/DiagnosticsJournal.cs) appends the same exported event fields (never display text, exception messages or paths) to `diagnostics/session.jsonl`, rotates the previous file on start and keeps a `.session-open` marker while the process runs. A marker left behind on the next start flags an unclean previous session in the report; the exit path removes it after a final flush. Export must keep the privacy rule for every new field: no device paths, identifiers, firmware text, process/profile names, input activity or raw content; file inventories list relative names only.

Localization resources and invariant device/schema values remain separate. [`L.cs`](../src/DeviceCompanion/Localization/L.cs) initializes culture before work begins; non-GUI entry points do so without starting Avalonia. See [localization contribution guidance](development.md#contribute-localized-messages) for the files and tests required by a language change.

## Extend models only with evidence

The registry/driver contracts make in-repository model additions possible; they do not imply universal HID support or a drop-in external plug-in API. Current Windows and Linux enumeration filters explicitly recognize the IF-603 and G535 USB identities, and each transport revalidates the schema it belongs to. **Registering a new definition alone is not enough to make a different device discoverable.**

A model addition must address the complete path:

1. Establish exact USB bus/interface/usage/report identity and physical input grouping from that device. Shared branding or a family VID/PID is insufficient.
2. Add a model definition and driver with its own capabilities, limits, firmware policy and packet validation. Reuse an existing codec only where the device evidence establishes compatibility.
3. Register it explicitly and update the narrow platform enumeration/open checks and, where justified, Linux permission rules. Do not broaden discovery or permissions to all hidraw/input nodes.
4. Preserve ambiguity rejection, open-time revalidation and ownership transfer. Add cases for overlapping identities, multiple devices and node/session replacement.
5. Supply localized messages and capability-driven UI behavior. Keep unsupported functions unavailable rather than fabricating fallback implementations.
6. Add deterministic driver/transport cases for read ordering, invalid reports, stale snapshots, backup failures and uncertain writes. Hardware mutation requires its own justified firmware gate, consent, backup and complete readback policy.
7. Record authorized physical observations separately from scripted tests, including untested transports and values. Update the [capability ledger](CAPABILITIES.md) and [verification record](verification.md) without relabeling related-model evidence as a result for the new model.

Keep raw captures and research in their existing directories and link to them. In particular, the present Linux implementation's cross-compilation results must not be promoted to physical HID/evdev validation; the [verification record](verification.md) is the authority for that distinction.
