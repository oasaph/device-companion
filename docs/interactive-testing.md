# Interactive testing runbook

[Documentation](README.md) · [Build and capture tools](development.md) · [Recorded verification](verification.md)

Use this guide to repeat the supervised physical-mouse experiments and live desktop checks used while developing Device Companion. It describes a method, not a claim that every scenario below has passed. Current results and limitations belong in [Verification](verification.md); packet-level conclusions belong in the [capability ledger](CAPABILITIES.md).

The established interactive environment was Windows x64 with the Osiris IF-603, PowerShell, Windows UI Automation, and the repository's capture utilities. Linux native UI/HID verification remains a separate, unverified environment. Run command examples from the repository root.

## Strategy: separate the layers of proof

| Question | Appropriate evidence | What it does not prove |
| --- | --- | --- |
| Does the decoder/state machine handle an input? | Deterministic verifier, captured fixtures, labeled synthetic faults | Real device delivery or kernel behavior |
| Did the physical mouse send the report? | Device-scoped capture with timestamps, identity and physical-action notes | That the application displayed it correctly |
| Did the application react correctly? | Live UI state before/after, diagnostics, actual screenshot | Physical input when the stimulus was injected or simulated |
| Is an event unsolicited? | Event arriving in a documented query-free window | Behavior under every firmware/power mode |
| Did a setting change safely? | Authorized write, durable backup, complete readback, verified restoration | Other values, persistence after power cycle, firmware recovery |
| Does distribution work? | MSI install/upgrade/repair/uninstall plus installed-app launch | Clean-machine support when tested only on a development host |

Start with the cheapest evidence that answers the question. Use hardware only for claims that require it. Change one variable per experiment: a button, charge state, connection state, transport, language, or window size. Do not combine docking, power switching and DPI changes into one untraceable gesture sequence.

Use the same loop throughout:

1. State a falsifiable expectation and the observation that would refute it.
2. Record the baseline and prepare recovery.
3. Arm the observer; confirm it really started.
4. Ask the operator for one specific action, or let the capture tool display its next timed instruction.
5. Observe the report and/or visible result; do not infer success from the action being requested.
6. Save evidence, classify the result, then restore the initial state deliberately.

## Divide responsibility between operator and automation

**Operator:** identifies the physical mouse, confirms the transport, performs clicks/DPI/dock/power/cable actions, approves settings writes, and reports missed or extra actions. Have a second pointing device or usable keyboard before disconnecting or forwarding the primary mouse.

**Automation:** builds the intended binary, discovers exact processes/devices, starts bounded captures, announces readiness, reads UI state, records evidence, checks invariants and releases resources. It must not invent physical actions, rewrite application state to manufacture a pass, or silently enable mappings/startup.

Before starting, agree on:

- The exact scenario, transport, duration and expected actions.
- Whether this is passive capture, fixed read queries, host-input injection, or an explicitly authorized hardware write.
- How to stop: cancel/close the capture window or use the app's **Exit**, then wait for handle cleanup.
- What must be restored: live updates, language, mappings, startup, transport and physical DPI stage.

A useful prompt is: “Recorder ready. During the DPI phase, press the physical DPI button six times about two seconds apart. Do not change charge state. Tell me if you press an extra time.” Do not start a timed window while the operator is still preparing. Report an extra press as an extra press, not as a test failure to conceal.

## Prepare a reproducible session

1. Record OS, app version/build, executable path/hash, locale, window size, display scale, model, transport, firmware and the starting stage/settings. Do not export raw device paths/container IDs in public support reports.
2. Run the relevant deterministic checks before risking device changes:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\verify.ps1
   ```

3. If the code changed, exit the deployed app through **Preferences → Exit** or tray **Exit**, then build/deploy:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
   ```

   Closing the Windows main window normally hides it to the tray; it does not release the reader. Do not replace a running executable or force-kill it during a hardware transaction.
4. Create a unique evidence directory for this run:

   ```powershell
   $run = Join-Path (Get-Location) ('artifacts/interactive/' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
   New-Item -ItemType Directory -Path $run | Out-Null
   Get-FileHash .\bin\DeviceCompanion.exe -Algorithm SHA256 |
       Format-List | Out-File (Join-Path $run 'binary.txt')
   Get-Process DeviceCompanion -ErrorAction SilentlyContinue |
       Select-Object Id, Path, MainWindowHandle |
       Out-File (Join-Path $run 'process-before.txt')
   ```

5. For a standalone capture/verifier, exit the companion or pause **Live updates** through its actual Preferences control. **Pause view updates** on the history page only freezes presentation; recording continues and it does not release the HID reader. Close competing vendor utilities. Run one acquisition tool at a time.
6. For integrated UI tests, do the reverse: close standalone captures, then enable the app's intended observation path. Keep mappings disabled unless mappings are the subject of the test.
7. Use a blank/disposable window for physical button tests. Read-only capture does not suppress input: side buttons, clicks and wheels can still navigate, close or edit other applications.

Never use GUI elevation to hide device permission or ownership problems. A sharing violation is a reason to find the competing reader, not to remove exclusivity or retry indefinitely.

## Tools and their roles

| Tool | Use |
| --- | --- |
| `verify.ps1` | Regression runner; `-LiveRead` adds real queries; `-HardwareRoundtrip` is separately prompted |
| `bin/PassiveCapture.exe` | Receiver-scoped Raw Input and passive vendor reports; no configuration/output commands or input injection |
| `bin/BatteryCapture.exe` | Guided charge transitions; fixed battery queries plus unsolicited reports |
| `bin/OnlineCapture.exe` | Guided receiver-mode physical OFF/ON experiment; fixed online/battery queries |
| `tools/capture/discovery-read.ps1` | Fixed discovery reads through the public read-only capture facade |
| `tools/analysis/analyze-*.py` | Offline interpretation of saved captures, without reopening the device |
| PowerShell + `UIAutomationClient`/`UIAutomationTypes` | Discover controls, invoke native patterns, inspect accessible names and state |
| `winapp ui`, if installed | Optional UI Automation frontend; inspect, invoke, wait, screenshot and input actions |
| Actual desktop/window capture | Evidence of the visible deployed UI, including popups and occlusion |
| Avalonia headless renderer | Reproducible synthetic-data/layout checks; not proof of the live desktop or physical mouse |
| `tools/windows/verify-package.ps1` | MSI lifecycle check in a clean test account; no app launch or hardware I/O |

The capture utilities are built/deployed by `build.ps1`, not shipped inside the MSI. The receiver recipes below must not be reused as cable recipes. Inspect current tool prompts/source when changing a procedure; do not assume old ad hoc scripts still exist.

## Perform the physical experiments

### Receiver buttons, wheel, movement and DPI

Launch `bin/PassiveCapture.exe`, verify receiver selection, then use its **Start** control when the operator is ready. The maintained recorder uses background `INPUTSINK` with receiver filtering; it does not register keyboard input. With multiple similar receivers, isolate the intended receiver rather than assuming the capture filter establishes unique physical identity.

The current [source](../tools/capture/PassiveCapture.cs) runs for 83 seconds:

| Elapsed window | Operator action |
| --- | --- |
| 0–5 s | Still baseline; no buttons |
| 5–23 s | Six physical DPI presses, about two seconds apart |
| 23–33 s | Back button: three complete presses/releases |
| 33–43 s | Forward button: three complete presses/releases |
| 43–53 s | Wheel up three notches, pause, down three |
| 53–63 s | Middle button: three complete presses/releases |
| 63–73 s | Left twice, then right twice, over safe blank space |
| 73–83 s | Gentle horizontal and vertical movement |

Require both down and up edges for a completed button pair; record actual counts and wheel signs. The DPI stage sequence must agree with the observed starting stage and actual press count. Six presses are a requested cycle, not proof of restoration. Confirm the ending stage before claiming it returned to the baseline; do not send an unapproved software write to correct extra physical presses.

The first historical foreground-only capture missed controls. The background repeat recovered them, but did not retroactively prove exactly when focus was lost. Preserve partial runs and explain missing observations rather than treating zero capture drops as proof of complete delivery. See [passive findings](../captures/FINDINGS.md).

### Battery and charge-event correlation

For this recipe, retain the receiver and use the powered charging dock so charging does not silently switch the test to direct USB. Launch `bin/BatteryCapture.exe`; the [current prompts](../tools/capture/BatteryCapture.cs) run off-charge → charging → off-charge → charging → off-charge over 210 seconds, with boundaries at 30, 90, 135, 180 and 210 seconds.

Each phase starts with ten query-free seconds, followed by battery queries approximately every five seconds. That separation is essential: an event before any query supports unsolicited behavior. Queries are independent of event arrival; do not immediately query on every event and call the result passive proof.

Compare raw event values with neighboring queries in the same stable state. If another transition happens before the next query, mark the intermediate event **not independently sampled**, not automatically correct or wrong. Prompts mark instructions, not exact electrical dock contact.

Keep frame families separate. Historical `A5/D0` charge/percentage correlation does not establish all `AE/D0` variants. Percentages are device estimates, not measured charge capacity or battery health. Preserve raw frames even if the live counter/decoder is wrong; the original battery capture was successfully reanalyzed this way. See [battery findings](../captures/BATTERY-FINDINGS.md).

### Receiver online/offline state

Launch `bin/OnlineCapture.exe` with the mouse awake, off charge and in receiver mode. Keep the USB receiver connected throughout. The [current sequence](../tools/capture/OnlineCapture.cs) is 20 seconds ON, 30 seconds physically OFF, then 30 seconds ON in the original 2.4 GHz mode.

Correlate ED responses/notifications with the operator's switch actions. A timeout is an I/O observation, not proof of offline state. A successful battery query is not proof the mouse is online: the receiver historically returned cached battery values while the physical mouse was off.

After the standalone capture releases its handle, repeat the state transition in the real app and inspect:

- Offline/stale presentation and disabled hardware Apply.
- No new battery-history samples attributed to cached offline readings.
- Unsaved hardware edits remain intact.
- Wake triggers fresh reconciliation before current readings/settings become usable again.

Use Diagnostics and a frozen/exported history range to support UI observations. Do not infer “no history samples” from a flat line alone. Receiver removal, radio range, idle sleep and Bluetooth are separate experiments; the power-switch result proves none of them. See [online findings](../captures/ONLINE-FINDINGS.md).

### Direct USB cable

Physically remove the receiver and connect a USB **data** cable. Re-enumerate and verify `A8A4:2255`; a plugged charging cable alongside `A8A5:2255` does not establish cable communication.

Use `verify.ps1 -LiveRead` for the established cable read path, then test the actual app's Input tester/DPI behavior. Do not force the receiver capture programs to accept cable or send receiver ED queries as a generic liveness check. Cable and receiver notification/write framing differ.

The historical isolated cable capture and later live DPI observations establish different things. Record physical input delivery, live display, disconnect/reconnect, and guarded writes as separate outcomes. Existing cable evidence is linked from [the cable investigation](../research/WIRED-USB-FINDINGS.md); it is not a maintained one-command cable recorder.

### Guarded settings roundtrip

**Separate approval is required. This changes device settings and may persist on the mouse. Do not run it merely to check an installer or UI.** Confirm the exact transport, known firmware, starting settings and backup location. Release other readers first.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\verify.ps1 -HardwareRoundtrip
```

The wrapper requires typing `APPLY`; do not bypass it by directly invoking the verifier's write flag. The production path backs up settings, changes to an adjacent stage, verifies complete readback, then restores only after successful verification. Require equality of the restored settings body, not only a matching stage label.

If output, acknowledgement, deadline or readback is uncertain: stop, retain the backup and report the current readable state. Do not retry or blindly restore. No firmware flashing, reset, command scan, or guessed settings-field writes belong in this workflow.

## Inspect the real application, not a substitute

### Discover controls and use semantic actions

Historically, PowerShell UI Automation was used directly; `winapp` was not available on PATH in the later chart/installer sessions. Discover it before choosing that frontend. If available, begin with `winapp ui --help`, then inspect the exact app/window. Use its current command help rather than assuming a version's flags.

This PowerShell example only reads the current app's controls:

```powershell
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$apps = @(Get-Process DeviceCompanion -ErrorAction Stop)
if ($apps.Count -ne 1) { throw 'Select the intended process explicitly.' }
$app = $apps[0]
$app.Refresh()
if ($app.MainWindowHandle -eq 0) { throw 'Open the app from its tray or Start menu first.' }
$root = [System.Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
$root.FindAll([System.Windows.Automation.TreeScope]::Descendants,
    [System.Windows.Automation.Condition]::TrueCondition) |
    ForEach-Object {
        [pscustomobject]@{
            Name = $_.Current.Name
            Id = $_.Current.AutomationId
            Type = $_.Current.ControlType.ProgrammaticName
            Enabled = $_.Current.IsEnabled
            Offscreen = $_.Current.IsOffscreen
        }
    }
```

Prefer discovered AutomationId, then exact accessible name plus control type. Labels and buttons may share names. Names change with locale; IDs can change across builds. Re-resolve controls after navigation/restart. Use supported `InvokePattern`, `TogglePattern`, `SelectionPattern` and related patterns, then read back the actual state. Do not toggle an already-correct preference or mutate its JSON file instead of exercising the UI.

For hover, physical input and keyboard routing, semantic invocation is insufficient. Use an unlocked interactive desktop, foreground the exact intended window, then move the pointer/send keys and inspect the result. Pointer coordinates are a last resort derived from current element bounds, never hard-coded from an earlier screenshot. Synthetic host input proves that delivery path, not device-scoped Raw Input from the IF-603.

### Wait for state, not arbitrary time

`Start-Process` and `WaitForInputIdle` do not guarantee a nonzero main HWND or a ready page. Wait with a deadline for the intended process/window/control and its usable state. An installer may first show a preparation window with the same process ID. Check the ready **Next** control rather than capturing its first window.

After an action, wait for the expected observable transition: selected page, changed reading, toggle state, tooltip, disabled Apply, file created, or process exit. A bounded render-settling delay can assist capture, but is not the success assertion. On timeout, retain the current UI tree/error and stop that scenario; do not loop indefinitely or silently substitute another window.

### Require genuine visual evidence

- Capture the actual visible app/window with `winapp ui screenshot` when available, or a small PowerShell `System.Drawing.Graphics.CopyFromScreen` helper.
- For screen-region capture, verify foreground ownership immediately before capture and derive the rectangle from the actual window. A foreground request alone is not proof it succeeded.
- A tooltip can extend outside the main-window rectangle. Capture the popup or an appropriately scoped desktop region so its full contents remain readable. Review for unrelated/sensitive information before sharing.
- Open and inspect the saved image. Black captures, occluded windows, clipped popups and stale frames are failed visual evidence even when the capture command exits successfully.
- Record viewport/window size and display scaling. Recheck the affected page in English and Portuguese and at normal/narrow widths; earlier runs used approximately 1060 px and 460 px windows.
- Keep headless synthetic-data renders separately labeled. They are useful for empty/singleton/dense history and known charge cycles, but are not a live screenshot or proof of hardware events.

Accessible names and successful UIA invocation are not full screen-reader, keyboard, contrast or high-DPI certification. Report which checks actually ran.

### Use focused live scenarios

| Surface | Exercise | Required observation |
| --- | --- | --- |
| Overview/DPI | Physical stage presses in a declared window | Stage changes in receive order; use diagnostics to establish query-free behavior rather than assuming it |
| Input tester | Reset, known physical gestures, leave/reopen page | Selected-device counters change; leaving releases capture; unrelated pointer events are not counted as device proof |
| Battery history | Hover, select, Previous/Next, Escape, range change | Exact raw timestamp/value/state; hover does not replace pinned selection; gaps have no inferred observations |
| Smoothed chart | Known noisy series, gap and charge-state boundary | Display-only smoothing; raw inspection/CSV unchanged; charging/discharging labels and colors agree |
| Preferences | Change language, restart, restore original choice | Saved choice and actual translated layout; no accidental mapping/startup changes |
| Lifecycle | Close-to-tray, reopen, second launch, Exit | One owner process; second launch activates it; explicit Exit releases resources |
| Mappings | Disposable target window and explicit opt-in | Expected key/scroll event at the intended target, no stuck keys; restore mapping state afterward |

Do not use a real document/browser tab for destructive shortcut tests such as Ctrl+W. An injected Ctrl+W test is not evidence of a physical side-button/shift-layer gesture.

## Analyze and preserve the evidence

Wait for the capture's completion/cleanup, then identify the exact new TSV path. Do not casually choose “the newest file” if other sessions can write concurrently. Analyze that completed file:

```powershell
# Substitute the exact filenames reported by this run.
python tools/analysis/analyze-capture.py captures/passive-YYYYMMDD-HHMMSS.tsv
python tools/analysis/analyze-battery.py captures/battery-YYYYMMDD-HHMMSS.tsv
python tools/analysis/analyze-online.py captures/online-YYYYMMDD-HHMMSS.tsv
```

These examples are filename templates, not existing files. The analyzers write/replace adjacent summaries. Preserve raw TSVs and prior summaries when revising an interpretation. The discovery script overwrites `research/discovery-reads.json`; archive that file before an intentional rerun. It requires PowerShell Core on .NET 10, as documented in [Development](development.md#capture-device-evidence-deliberately).

Capture TSV `report_rx` rows retain a 65-byte zero-prefixed serialization; protocol/discovery payload offsets use 64 bytes without that prefix. Never relabel Windows Raw Input records as native Linux evdev data. Host arrival times and prompt timestamps do not measure physical actuation latency.

For every claim retain:

- Exact binary/environment/device/transport identity and allowed actions.
- Baseline, expected result, actual operator actions and deviations.
- Raw capture, derived summary, relevant screenshot/UI state and diagnostic counters.
- Result: **pass**, **fail**, **inconclusive**, or **blocked**, with the narrow reason.
- Interpretation versus unknowns, including unsampled intermediate states.
- Cleanup result and final user-visible settings/device state.

A compact report template:

```text
Scenario / question:
Date, OS, binary path + SHA-256, locale, viewport + scale:
Model, transport, firmware, initial settings:
Authorization: passive / read-query / host injection / hardware write:
Observer ready at; physical actions and timing deviations:
Expected observation:
Observed result and evidence paths:
Pass / fail / inconclusive / blocked:
Not established by this run:
Cleanup and final state:
```

## Stop and recover deliberately

Stop on wrong/ambiguous device identity, unsupported firmware/schema, unexpected output, uncertain write, lost target focus before injected input, permission/ownership failure, or evidence that cannot answer the question. Preserve the failed observation before changing the setup.

A new run should change the relevant cause: release the competing handle, select the right device, correct a UI locator, or narrow an action window. Do not repeatedly perform the same failed experiment just to seek a passing result. The earlier foreground/background capture change is an example of a justified repeat; changing a decoder over an unchanged raw capture is offline analysis, not another hardware observation.

Finish in this order:

1. Stop acquisition; wait for normal process/handle cleanup. Do not close resources under an in-flight write.
2. Release any synthetic held keys/buttons and remove test hooks. Restore mappings and preferences only to the operator's recorded choice.
3. Restore physical connection/power/stage deliberately. Verify it; distinguish manual physical restoration from a verified software roundtrip.
4. Restore the companion's prior live-update state and reopen the expected app if it was previously running.
5. Keep raw evidence and relevant logs. Remove only throwaway helpers/test sentinels you created; never blanket-delete captures, backups or user data.
6. Record remaining limitations, unexpected side effects and any recovery still needed.

## Apply the method to installers and Linux

For MSI reproduction, use [the maintained packaging smoke procedure](development.md#build-the-windows-installer) in a clean test account. It changes installed files/registration; it is not a read-only check. The verifier tests install, optional upgrade/downgrade, exact payload hashes, shortcut target, repair and uninstall while preserving user data/startup. Inspect the real setup wizard separately. Launching an installed app requires closing the portable instance first, otherwise single-instance activation can make a portable window look like proof of installed execution. Never treat MSI success or a development-machine launch as pristine-machine/signing validation.

For Linux, retain the same evidence layers but use actual Linux tools/processes and a genuine Linux input source. A Windows cross-build or WSLg pointer event does not prove hidraw/evdev operation. The inspected WSL kernel lacked evdev. Missing prerequisites are **blocked**, not a reason to substitute another mouse decoder, run the GUI as root, replace the kernel, or claim a physical input pass.

USB forwarding is a separate supervised operation requiring an alternate pointer and explicit setup permission. Record the exact observed device/bus ID, stop Windows readers first, use only scoped device permissions, and always stop Linux readers, revoke temporary access and return USB ownership to Windows in cleanup. Use the current [Linux limitations and verification requirements](verification.md#blocked-native-verification), not historical Windows evidence, as the starting point.

Documentation validation: local links/heading targets and PowerShell example syntax were checked without executing the examples. No new hardware or UI test result is implied by this runbook.
