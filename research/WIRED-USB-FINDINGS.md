# Direct USB cable test

User confirmed a data cable connected directly to the mouse and wireless receiver removed. Present-only Windows enumeration showed A8A4:2255 (`USB\\VID_A8A4&PID_2255\\YJX-251104V220`), with no A8A5:2255 receiver. This distinguishes actual cable enumeration from charging while communicating by radio.

## HID surface

`wired-usb-check.json` retains the complete inspected collection inventory and four query/reply payloads. Ten collections were observed, including MI_00/Col01 mouse (usage 01/02, 9-byte input) and MI_02 vendor FF01/0010 (65-byte input/output, no feature report). The vendor layout matches the established transport sizes. Metadata-only handles were used before opening the exact wired vendor collection exclusively for bounded queries.

## Fixed read-only queries

| Query | Result |
| --- | --- |
| Firmware `55 03` | Reply begins `YJX.co.mouse` but includes binary bytes `AA 02 03`, then `220Nov  4 202510:53:55May  6 202415:15:45`; not the receiver firmware identifier |
| Settings `55 0E` | Six stages 800/1200/1600/2400/4000/8000 DPI; active stage 3 (1600 DPI); polling code 3 (500 Hz configured) |
| Battery `55 30 A5 0B 2E 01 01 00 00 00` | Payload percentage 100, charge code 1; reported only, not independently verified charge |
| Online `55 ED 00 01 2E 00 00 00` | `AA ED 00 2E 2E 00 00 00 00…`; does not match validated receiver online envelope or known online/offline state codes |

Each query returned a full report within the two-second deadline. No configuration, lighting, firmware, or profile writes were sent. USB write transfers carried only these fixed query packets.

## Application compatibility

The companion selects A8A4:2255 cable or A8A5:2255 receiver with exact hardware-token matching and validates the selected device's HID capabilities. A single cable is preferred when opening; manual Refresh reselects. Cable firmware is decoded only for the captured binary family marker, and battery reads validate the captured cable envelope. Cable ED and battery events are not interpreted; validated cable DPI events use their own envelope. Only successful complete cable reads establish online status; failed reads invalidate telemetry. Guarded cable settings writes are now enabled for the exact observed firmware; receiver write and online checks remain required.

A separate passive Raw Input window targeted only the A8A4:2255 mouse and recorded aggregate movement/wheel/button observations to `wired-input-check.json`. It neither injected input nor suppressed normal actions.

## Physical input result

The 90-second cable-only observation captured 3,618 target reports, including 3,510 movement reports. Every mouse button (left/right/middle/back/forward) recorded seven downs and seven ups. Vertical wheel input recorded 14 positive and 16 negative reports (net delta -240). Absolute travel: X 3,085 and Y 1,901 raw counts; net X -221/Y -449. No device-name lookup errors and no excluded-device reports occurred. The matched path is the A8A4:2255 MI_00/Col01 mouse collection. All five buttons, vertical wheel directions and relative X/Y delivery therefore passed this isolated wired test. Horizontal wheel, DPI-stage notifications, unplug/replug recovery and wired writes were not exercised.

## Integrated app verification

Release solution build passed with zero warnings/errors. The executable regressions passed, including captured wired firmware/battery decoding, exact identity matching, cable-first selection, rejected cable ED framing, notification isolation and pre-I/O Apply guards, alongside existing receiver regressions. The live app transport returned `UsbCable`, battery 100%, stage 3 / 1600 DPI and polling code 3 (configured 500 Hz).

The self-contained app and capture utilities were deployed to `bin/`. Windows UI Automation verified cable-online status, manual refresh/reselection, the cable read-only explanation, disabled Apply and cable last-read DPI context in the input tester. Overview, Mouse settings and Input tester screenshots were inspected. No hardware configuration writes were sent. Physical cable unplug/replug, simultaneous live cable/receiver selection and new physical input gestures in the integrated tester were not exercised; the separate cable input capture above remains the physical-input evidence.

## Wired realtime DPI correction

`wired-dpi-events.json` records a 45-second cable capture with settings reads before and after, and no queries during the notification window. Six physical DPI changes emitted `AA FA 00 xx 0A 01 01 00 10 SS 03 ...` (Windows report-ID zero omitted), with stages 4→5→6→1→2→3. Initial and final settings both reported stage 3. This differs from the receiver's `AE` envelope and byte7=`01`; simply enabling the receiver decoder would still reject wired changes. Byte3 and trailing bytes are preserved in the evidence, not assigned speculative semantics.

The application validates the separate wired envelope and routes it through the existing receive-order DPI handling. Dashboard/tray and tester event counts update without a full settings query. Snapshot bytes remain unchanged by notifications. Offline events cannot re-establish connectivity; cable battery/ED events remain blocked. Regression coverage exercises the captured cycle, malformed/cross-transport frames, snapshot ordering and offline suppression.

Verification: Release build completed with zero warnings/errors and the regression runner passed. After deployment, Windows UI Automation observed six physical changes in the live tester: stage4/event1, stage5/event2, stage6/event3, stage1/event4, stage2/event5, stage3/event6, between 6.476 and 8.351 seconds into the observation. `wired-dpi-ui.json` retains those UI readings. The first 40-second UI attempt observed zero events; the subsequent 120-second window witnessed the complete cycle. A final screen capture was occluded by another window and is not visual proof. No software hardware-configuration writes or input injection were used.

## Authorized cable settings writes

The matching X11 shipped client explicitly selects A8A4:2255 USB and uses `55 0F AE 0A 2F 01 01 00`; its final header byte differs from the locally verified receiver `01`. The app uses `00` for cable only, preserving every settings body byte except requested DPI/polling/stage fields. Firmware writes are unrelated and not enabled.

Live verification on the IF-603 cable transport changed stage 3→2, confirmed the full requested body, restored stage 3, and confirmed original body bytes8–63 exactly. Battery remained reported100%; original polling code3 and six DPI values were preserved. Durable backups preceded both writes. Release build and executable regressions passed with zero compiler warnings/errors. No alternate packet variants, firmware/bootloader commands or uncertain-write retries were sent. This proves the stage-write path, not all DPI/polling choices or persistence after power cycling.

Apply rejects unknown/cross-transport snapshots, unrecognized firmware, changed settings and pending DPI events. Cable preflight reads firmware/settings/battery on the direct handle and rechecks settings immediately before writing; it does not send ED. Post-write firmware/settings/battery readback is mandatory. On uncertainty the app does not retry or roll back automatically.

The deployed UI was exercised through Windows UI Automation: cable fields and risk consent are enabled; Apply remains disabled before edits/consent; a local stage edit plus consent enabled Apply and opened the confirmation; Cancel returned without committing, and the edit/consent were restored. A restart exposed a pre-existing battery-history timestamp precision mismatch; the fix accepts at most1ms serialization loss, preserves history, and passed a fractional-duration reload regression. The app reopened successfully with the existing history.

Write-envelope source and exact excerpts: [cable-write-source/excerpts.json](cable-write-source/excerpts.json), backed by [REA evidence](cable-write-rea-evidence.json). Firmware-image findings are separate: [FIRMWARE-ACCESS.md](FIRMWARE-ACCESS.md).
