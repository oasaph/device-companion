# IF-603 read/write discovery ledger

> **Historical protocol ledger, with subsequent findings through 2026-12-02.** The original discovery target was the Windows-connected receiver; tables retain that capture's bytes and observations. Later cable results are identified separately. A verified Windows device exchange is not Linux hardware validation.

For current platform validation and remaining gaps, see [Verification](verification.md). For everyday use, start at the [documentation index](README.md). This file is a research reference, not a list of promised product features. Original evidence filenames and numerical observations are retained for traceability.

## Scope and evidence levels

Target: user-confirmed Hrebos Osiris IF-603, receiver `A8A5:2255`, USB revision `0271`, firmware response `YJX.co.mouse271220Mar 20 202618:12:22Feb 20 202420:18:19`.

This inventories the observed USB/HID surface and researched YJX commands. It is **not proof of every firmware capability**. The Bluetooth LE HID mode was subsequently enumerated at the Windows device level: it exposes standard mouse, consumer and keyboard collections and no vendor control collection, so Bluetooth configuration remains unsupported. MCU firmware, bootloader, RF link, and physical board internals have not been inspected. No unknown-command sweeps or configuration writes were performed in the original discovery pass. Later [direct-cable tests](../research/WIRED-USB-FINDINGS.md) verified A8A4:2255 enumeration, fixed replies, all five mouse buttons, vertical wheel, X/Y input, realtime DPI events, and an authorized stage 3→2→3 write with exact settings-body restoration. The app enables guarded cable settings writes; wired ED/battery events and firmware image operations remain unsupported.

- **Verified read**: an actual IF-603 reply or Windows descriptor was captured.
- **Verified write**: selected DPI stage changed and restored on receiver and direct cable; not proof of every DPI/polling value, persistence, or firmware programming.
- **Candidate interpretation/write**: known in related YJX software; not established on this IF-603.
- **Unknown**: no supported decoder or usable reply; does not mean impossible.

Evidence files (bare filenames below are in [`../research/`](../research/); `tools/` and `captures/` paths are relative to the repository root):
- `mouse-evidence.json`: original reads, firmware identity, and stage-write/restoration result.
- `discovery-reads.json`: this pass's five explicit command requests and full replies.
- `discovery-hid.json`: complete present HID collection inventory and field capabilities. Interface 2 initially had a sharing violation; metadata retry succeeded without closing the companion.
- `tools/capture/discovery-read.ps1`: bounded reproduction script for those five queries. Sends documented query packets via an exclusive handle; does not modify settings. The 0x08 query is a related-device candidate, not a verified IF-603 button decoder.
- `discovery-keys-variant.json`: subsequent single OpenMouse-sourced `55 08 A5 0B 20` query. Its 32-byte body is also all `FF`; no usable button mapping was recovered.
- `protocol-source-research.txt`: pinned OpenMouse command/field catalog, exact symbols, source conflicts, and model-specific limits.
- `vendor-command-inventory.json`, `vendor-static-evidence.json`: shipped EWEADN web-client inventory, source URLs/SHA-256, and byte/character-located snippets. Static code only; not IF-603 behavior.

All byte offsets below refer to the **64-byte protocol payload**, including `AA` response marker at offset 0, excluding Windows' leading zero report-ID byte. Do not apply EWEADN's report-F0 sliced-buffer offsets without converting framing.

## 1. Verified device queries

| Data | Read request prefix | IF-603 observation | Write status |
|---|---|---|---|
| Firmware/platform/build text | `55 03` | ASCII text at 8..63, shown above | No established version/firmware write |
| USB identifier string | `55 04` | Embedded USB string descriptor at 8: length 42, type 3; UTF-16LE at 10..49: `D1K_251010b271_S72V1` | No established identifier write |
| Whole active settings block | `55 0E` | 56-byte body at 8..63; decoded and opaque fields below | Whole-profile `0F`; only active-stage mutation verified |
| Battery percentage | `55 30 A5 0B 2E 01 01 00 00 00` | Offset 8 = 69 in this capture | No charge-level write identified |
| Charging code | Same battery request | Offset 9 = 0; related decoder maps 0 not charging, 1 charging | No charge-control write identified |
| Candidate button table | `55 08 A5 0B 2C 00 00 00 00 00` | Reply header `AA 08 A5 00 2C 00 00 00`; offsets 8..51 are all `FF` | Not usable as a button map; do not send candidate `09` based on this reply |

Remaining battery reply bytes 10..63 were zero; their meaning is unknown. Receiving zero does not establish a named telemetry field. Identifier text matches the receiver identity already observed in Windows; uniqueness is not established. Related EWEADN code calls command 04 'version', while Claws calls it serial: the actual IF-603 bytes establish USB-string-descriptor structure, not a separately versioned component.

The alternate OpenMouse/K-snake `55 08 A5 0B 20` request was also sent once, after inspecting its source. Reply `AA 08 A5 00 20 00 00 00` contained 32 `FF` bytes at 8..39 and zero padding afterward. Two related-device read variants are therefore unreadable/sentinel on this IF-603 in this state. This still does not prove the device has no onboard remapping capability.

## 2. Full settings payload coverage

Every byte in the captured 64-byte settings reply is accounted for here, including undecoded ranges.

| Payload byte(s) | Captured value | Interpretation | Read/write confidence |
|---|---|---|---|
| 0 | `AA` | Response marker | Verified framing |
| 1 | `0E` | Settings command echo | Verified framing |
| 2..7 | `00 E4 38 00 00 00` | Byte3 matches sum(bytes4..63) modulo256 in all saved settings;38 is length-like; other header roles uncertain | Observed additive relationship, not universal checksum (battery-query replies are exceptions) |
| 8 | `00` | Unknown/reserved | Read raw; preserve on write |
| 9 | `01` | Candidate lighting-mode code | Read raw; model-specific mapping and physical effect unverified |
| 10 | `02` | Polling code, related mapping 1/2/3/4 = 125/250/500/1000 Hz | Verified read; write implemented but not hardware-tested for polling changes; not measured Hz |
| 11 | `06` | Number of enabled DPI stages | Read = six; changing count untested and deliberately blocked by companion |
| 12 | `04` | Active DPI stage, one-based | Read and stage 4→3→4 write/readback verified |
| 13..24 | Six uint16 little-endian values | 800, 1200, 1600, 2400, 4000, 8000 DPI | Verified table read; table-value mutation untested |
| 25..47 | All `00` | Undecoded/reserved in current investigation | Raw bytes readable; no established feature semantics |
| 48 | `00` | Candidate scroll-direction flag | Related-device interpretation only |
| 49 | `02` | Candidate lift-off-distance code | Do not equate code 2 with measured 2 mm |
| 50 | `01` | Candidate sensor/performance flag | Bit meanings and effects unverified |
| 51 | `0A` | Candidate key-response/debounce setting | Do not claim 10 ms without IF-603 evidence |
| 52 | `FF` | Candidate sleep-light field | 255 may be sentinel/unsupported; not a proven duration |
| 53 | `FF` | Candidate high-speed field | Not proof of enabled high-speed mode |
| 54 | `00` | Candidate high-nibble wakeup / low-nibble movement-light packing | Related-device interpretation only |
| 55..63 | All `00` | Undecoded/reserved/padding | Raw bytes readable; preserve |

Candidate tail names above come from EWEADN GS02 `read_config` / `write_config`, whose transport uses report ID F0 instead of this receiver's unnumbered 55/AA transport. Shared offsets are a research hypothesis, not a compatibility guarantee.

Receiver whole-settings write envelope: `55 0F AE 0A 2F 01 01 01`, followed by settings-body bytes 8..63. The separately verified cable envelope ends in `00`, not `01`; see [authorized cable writes](../research/WIRED-USB-FINDINGS.md#authorized-cable-settings-writes). Existing companion preserves the unknown bytes, backs up the old profile, rejects stale snapshots, writes once, then compares body readback. A successful stage change does **not** validate changes to every other field, flash persistence, wear characteristics, or recovery.

### Conflicting field interpretations

The pinned OpenMouse K-snake codec/driver adds important contradictions rather than resolving every tail byte:
- Lighting enum: K-snake calls 0 Off / 1 Wave / 2 Neon; GS02 calls 6 Off / 0 Wave / 1 Neon. The IF-603's value 1 has no verified effect name.
- Sleep-light byte 52: K-snake uses minutes; GS02 UI labels seconds/light dimming. IF-603 `FF` is not a defensible 255-minute or 255-second timeout.
- Sensor byte 50 is opaque in K-snake; GS02 UI labels whole values 0/1 as angle snapping. It does not establish sensor-register bit meanings or prove angle snapping enabled on this IF-603.
- Debounce/key-response byte 51: K-snake gives no units; GS02 labels milliseconds. Raw `0A` remains a candidate setting, not a measured 10 ms.
- Wake/move flags: K-snake reads byte 55 low/high nibbles but writes byte 54 high/low; GS02's mapping is symmetric at 54 after framing conversion. Neither discrepancy should be silently copied into IF-603 writes.
- K-snake whole-profile writer uses header byte 7 = 0; our verified IF-603 stage writer uses 1. Its generic writer also zeroes unknown fields. It is not a drop-in replacement.
- K-snake version decoder picks only ASCII bytes 23..25; on this firmware it would misleadingly display `2.2.0`, discarding the full platform/build identifier.

### Known related-family command inventory

This table is exhaustive for the inspected Claws/EWEADN Python/OpenMouse K-snake functions, not the unseen firmware. Candidate write packets were **not sent**. The separately inspected shipped EWEADN web client adds the distinct F0/OTA inventory below.

| Channel / command | Read or write | Data / limits in source | IF-603 status |
|---|---|---|---|
| Report 0, `55 03` | Read | Version/platform text | Verified full text |
| Report 0, `55 04` | Read | USB identifier / source label varies | Verified USB string descriptor |
| Report 0, `55 08 ... 20` or `... 2C` | Read | Eight 4-byte button slots in K-snake; GS02 decodes five slots | Both return all-FF bodies |
| Report 0, `55 09 ...` | Write | Button records: `[type, code1, code2, code3]` | Unverified; no usable starting map |
| Report 0, `55 0E ...` | Read | Whole settings block | Verified with minimal prefix |
| Report 0, `55 0F ...` | Write | Whole settings block | Only active-stage field change verified |
| Report 0, `55 21 ...` | Write | Immediate lighting mode at byte 10; K-snake also updates settings | Unverified; enum model-dependent |
| Report 0, `55 30 ...` | Read | Battery and charge code | Verified reply |
| Report 0, `55 50` | Read/probe in Claws | Byte 4 labeled 'likely polling index, unconfirmed' | Not sent: insufficient meaning/need |
| Report 0, `55 0D ...` | Write | Macro-memory chunk, source max 56 bytes into a 4096-byte address space | Unverified; not sent |
| Report 0, `55 10 ...` | Write | Macro commit | Unverified; not sent |
| Optional report 6, body `0C ...` | Read | Macro-memory chunk | Report 6 not declared here; not sent |
| Optional report 6, body `0F 04 ...` | Destructive write | Macro-store clear, not general factory reset | Not sent; do not confuse with report-0 settings 0F |
| Input report 0, `AA FA AE ...` | Unsolicited read | Subtype byte 8=`10`, stage at byte 9; byte 10 consistent with polling code | **Captured on IF-603:** six stages 5→6→1→2→3→4; subtype `D0` also seen and not decoded as DPI |
| Input report 0, `AA FA A5 ... D0` | Unsolicited read | Percentage at byte9, charge0/1 at byte10 | **Correlated on IF-603:** ten events, repeated dock cycles, eight exact query matches; two intermediate states not independently sampled. Earlier AE/D0 variant still unconfirmed |
| `55 ED 00 01 2E...` query / `AA ED AE...` event | Read / unsolicited | Payload8:2 online,1 offline in physical power-cycle test | Confirmed on→off→on,26 total query replies/no timeouts; receiver battery replies stayed cached while mouse off. See `captures/ONLINE-FINDINGS.md` |

K-snake code has a fallback attempting macro reads through report 0 with a different packet body; its own M2-NEX notes say reads are unreliable. This is not sufficient justification to transmit it to IF-603. Likewise, absent report 6 does not prove macro writes/storage impossible: related code uses report 0 for writes.

Candidate button-slot semantics: left, right, middle, back, forward, DPI, wheel up, wheel down. Candidate record types: `10` keyboard/modifiers; `20` mouse bitmask/disabled; `21` special DPI-cycle/scroll; `30` 16-bit consumer usage; `70` macro slot; `F0` vendor DPI+/DPI-/polling+. These are source-defined actions, not discovered IF-603 assignments.

Candidate macro data: 32 little-endian 16-bit slot pointers, then 4-byte steps containing a 16-bit delay, type/press/end flags, and key/button code; 4096-byte source limit. Loop/repeat binding bytes and hardware persistence remain unclear. No established IF-603 firmware flashing, general factory-reset, or profile-bank-selection command was found in these functions.

### Additional shipped vendor web-client evidence

Public EWEADN JavaScript uses **report ID F0 with 63 payload bytes**, not this receiver's unnumbered 64-byte 55/AA transport. Its `hid_write` sends array byte 0 as report ID and strips it from transmitted data. Offsets and command values below are not instructions for querying IF-603.

- `F0/52` reads product information; `F0/04` reads a version label. Neither meaning is established for IF-603. The actual IF-603 04 reply has USB identifier structure.
- `F0/08` uses another request length, `28` hex, and decodes five key records. The parent did not probe this model-specific third variant.
- `F0/09` writes/resets key mappings; `F0/0F` writes the profile; `F0/0D` writes macro chunks with checksum; `F0/10` follows macro writes as a commit candidate.
- Legacy report-6 macro reader/clear functions exist but had no caller in the inspected bundles. Their presence is not proof of usable macro readback.
- Notifications: command `FA` carries DPI and polling index; `ED` carries a mouse-status byte; `30` carries battery/charge; `13 E2` invokes a match callback. These vendor-client event formats are not established IF-603 formats. Separately captured IF-603 DPI, A5/D0 battery and ED online frames are documented above; they do not validate this client's F0 framing. No matching/pairing command was established.
- Vendor UI offers lighting enum 0..13 including solid colors, but that does not establish IF-603/dock RGB support. It labels sleep in minutes and LOD 3/1/2 as 0.7/1/2 mm for its own models.
- Advanced UI labels sensor bits `01` line correction, `10` ripple control, `20` motion sync; another UI calls bit `10` line correction. This internal contradiction is a further reason not to interpret IF-603 byte 50 as confirmed enabled features.
- Matching-transport X11 vendor page labels sensor bits differently: `01` Ripple Control, `10` Linear Correction, `20` Motion Sync. The bit-to-label trace is in `research/UNDECODED-BYTES.md`; IF-603 behavior remains unverified.
- Wake/move labels map high nibble to click/movement wake and low nibble to movement-light behavior on that client. Hardware effect on IF-603 remains unknown.
- 'Factory reset' in the React handler writes model-default configuration and buttons plus an untraced helper; the protocol class's reset method is empty. No dedicated factory-reset opcode, full erase, or recovery guarantee was established.

The same client includes a **separate OTA transport: usage page FFAB, report AB**, absent from this receiver's descriptor inventory. It has identity/version/capability reads, update negotiation, block transfer/continuation, and status notifications. Exact inner opcodes and framing ambiguities are in `vendor-command-inventory.json`. Explicit firmware-model mappings cover E7/E9/E11/E11 PRO/A6/G2SE A, not IF-603. No firmware was downloaded and no OTA commands were sent. Reports 10/11 on this receiver must not be relabeled OTA just because they are vendor-specific.

Primary shipped-source identities:
- Protocol bundle `7515-926d822392e4c189.js`, 68,780 bytes, SHA-256 `22e95b4a85dda732f175e2ddfc0fc16fcd6c401746bc3b6a7ccf690e0ad5a2e8`.
- Detail/OTA bundle `page-808e150d106d20df.js`, 134,484 bytes, SHA-256 `52ee3a171a79c71b6ec75fdb5d598006029095a345dfb811f75edb66cb7a7d83`.

## 3. Complete exposed HID collection surface

Input means device→host; output means host→device. Sizes are Windows HID buffer sizes, including a report-ID byte (zero placeholder for the unnumbered vendor collection). Descriptors are declarations, not proof that every event is physically emitted.

| USB interface / collection | Usage page / usage | Report ID | Input / output / feature bytes | Data exposed |
|---|---|---|---|---|
| 0 / 1 | Generic desktop `01/02` | 2 | 9 / 0 / 0 | Mouse: button usages 1–16; signed 16-bit relative X/Y; signed 8-bit wheel and AC Pan |
| 0 / 2 | Consumer `0C/01` | 3 | 5 / 0 / 0 | Consumer-control usages 1..0x514 |
| 0 / 3 | Generic desktop `01/80` | 4 | 2 / 0 / 0 | System power-down, sleep, wake-up usages |
| 0 / 4 | Vendor `FFA5/88` | 9 | 2 / 0 / 0 | Vendor input usages 1..255; semantics unknown |
| 1 / 1 | Generic desktop `01/06` | 1 | 9 / 2 / 0 | Keyboard modifier/key usages; output LED usages 1..3 (Num/Caps/Scroll lock), physical effect unknown |
| 1 / 2 | Consumer `0C/01` | 3 | 3 / 0 / 0 | Consumer-control usages 1..0x514 |
| 1 / 3 | Generic desktop `01/80` | 4 | 2 / 0 / 0 | System power-down, sleep, wake-up usages |
| 1 / 4 | Vendor `FF05/02` | 10 | 64 / 0 / 0 | Undecoded vendor input channel |
| 1 / 5 | Vendor `FF06/02` | 11 | 64 / 64 / 0 | Undecoded 63-byte vendor input/output payloads |
| 2 | Vendor `FF01/10` | 0 (unnumbered) | 65 / 65 / 0 | Established 64-byte YJX command channel |

X/Y logical range is -32768..32767; vertical wheel and horizontal pan are -127..127. Sixteen declared button usages do not imply sixteen physical buttons. Horizontal-pan declaration does not establish a tilt wheel. Keyboard/media declarations do not establish programmable onboard macros. No feature reports are declared in these ten collections; that does not rule out memory operations over ordinary output reports.

Device/OS metadata is also readable: VID/PID, USB revision, manufacturer/product strings, interface paths, PnP parents, driver provider/version/service, declared usages, report lengths and field sizes. These are not mouse sensor telemetry. Driver configuration is outside the device protocol inventory.

## 4. Unknown boundaries

No verified IF-603 access to raw sensor images, surface quality, temperature, battery voltage/current/health/capacity, RF signal strength, packet-loss counters, pairing slots/keys, onboard click counters, sensor/MCU registers, EEPROM/flash dump, bootloader recovery, or firmware erase/programming. None should be advertised as supported. The vendor channels with unknown semantics remain candidates for static software analysis or passive capture, not blind probing.

USB receiver control alone does not establish equivalent Bluetooth controls, wired transport support, or dock RGB access. Wired support was subsequently established by the separate [direct-cable tests](../research/WIRED-USB-FINDINGS.md), not inferred from the receiver. A later Windows evaluation switched the mouse to Bluetooth while the receiver remained enumerated: the BLE mouse collection became present and the input tester observed live movement and wheel counts through it. No configuration write was performed. A 2026-12-02 read-only GATT/HID probe showed only standard mouse, consumer and keyboard HID collections: the mouse has 9-byte input with no output/feature, the consumer 3-byte input with no output/feature, and the keyboard a 2-byte LED output. Its GATT services are Generic Access, Generic Attribute, Device Information and HID; **no Battery Service (`0x180F`)** or device vendor service was exposed. Windows's `BTHLEDevice\GenericATTService` (`02F00000-...-FE00`, provider Microsoft, `UmPass`) is not a mouse configuration channel. Bluetooth settings, DPI telemetry and battery therefore remain unsupported. A hidden firmware-specific vendor mode was not established; that would require new evidence rather than assumption. Hrebos model-specific programming documentation was not found in the bounded search; third-party listings are not protocol evidence.

## 5. Evidence-backed feature priorities

This is the historical discovery-stage priority list, not the current implementation backlog. Diagnostics/export, battery history and input testing subsequently shipped; their actual verification scope is recorded in [Verification](verification.md). Host-side mappings are Windows-only. Linux device and input backends are implemented but remain runtime/hardware-unverified. Candidate sensor/lighting and onboard-mapping interpretations below remain unvalidated.

1. **Read-only diagnostics/export:** firmware/identifier, raw profile with decoded/opaque distinction, declared interfaces, backup comparison. Immediately feasible with existing reads; redact identifier before sharing.
2. **Battery history and charge sessions:** device-reported percentage/charging history; estimates must be labeled. Do not promise health, voltage, or precise remaining runtime.
3. **Input diagnostics:** physical-button/wheel event map, observed report-arrival timing, click-chatter investigation. Requires deliberate bounded Raw Input recording; no claim that host timings measure sensor or radio latency.
4. **Event-driven notifications:** DPI `AA FA AE` subtype10 and battery `AA FA A5` subtypeD0 are confirmed and implemented. Battery event percentage/charging directly update the dashboard, tray ring and alerts; startup and slower query reconciliation remain. Evidence: `captures/BATTERY-FINDINGS.md`. The earlier AE/D0 envelope remains unconfirmed and is ignored.
5. **Sensor/lighting advanced panel:** only after model-specific captures establish meaning/ranges of settings bytes 9 and 48..54. Leave 0xFF sentinel-looking fields unchanged.
6. **Onboard button mapping:** blocked on a valid IF-603 mapping read/layout. Current all-FF reply does not justify enabling writes. Existing host-side mapping remains the safe option.

Two bounded passive captures confirmed DPI notifications. The background-input repeat also captured complete back, forward, middle, left and right button sequences, vertical scrolling (+120/-120 Windows wheel units), and relative movement. Horizontal-pan physical support remains unknown. See `captures/FINDINGS.md`. The repeat had eight DPI transitions ending at stage6/8000 DPI; no software restoration was sent. Unknown settings fields still require one-variable-at-a-time vendor-software captures or a verified firmware specification before new writes.

## Sources

- Local hardware evidence: `mouse-evidence.json`, `discovery-reads.json`, `discovery-hid.json`.
- Claws family commands: https://github.com/naevui/claws-mouse-linux/blob/master/clawsctl.py and https://github.com/naevui/claws-mouse-linux#protocol-notes
- EWEADN candidate fields: https://github.com/mimuruu/EWEADN-GS02-Pro-Control/blob/main/backend/hid.py
- PeriHub YJX cautions: https://github.com/hex-dump/perihub/blob/main/docs/protocols/yjx-mice.md
- OpenMouse pinned codec: https://github.com/OpenMouse-Project/mouse-protocol/blob/088b7dd644663602c53ca92027bb995fb3e65d79/src/ksnake/index.ts
- OpenMouse pinned driver: https://github.com/OpenMouse-Project/mouse-protocol/blob/088b7dd644663602c53ca92027bb995fb3e65d79/src/drivers/ksnake/hid.ts
- Shipped vendor protocol bundle: https://eweadn1.yjx2012.com/_next/static/chunks/7515-926d822392e4c189.js
- Shipped vendor detail/OTA bundle: https://eweadn1.yjx2012.com/_next/static/chunks/app/detail/page-808e150d106d20df.js

## Undecoded-byte follow-up

See [UNDECODED-BYTES.md](../research/UNDECODED-BYTES.md) and its reproducible offline evidence audit. Byte3's additive relationship matches36/36 non-battery-query observations, but0/34 battery-query replies. Only bytes3/12 varied in stored profiles. Newly inspected X11 source exposes a candidate `55 ED 00 01 2E...` online-status read, not yet sent to IF-603. No new hardware commands or writes were performed in that investigation.

Subsequent online-status test: ED read and AE-envelope ED notifications tracked physical power off/on. Battery responses continued while off, so receiver response must not be equated with mouse-online or fresh battery telemetry. ED handling is now integrated with offline history gaps, stale-telemetry labels, immediate wake reconciliation and online-gated hardware writes. New wake packets (`E6`, changing DPI notification byte10, transient AE/D0 percentage) remain undecoded in `captures/ONLINE-FINDINGS.md`.
