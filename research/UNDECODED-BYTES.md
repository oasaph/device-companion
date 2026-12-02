# IF-603 undecoded bytes: evidence update

## Scope

Offline analysis of existing IF-603 captures, three existing pre-write backups, retained vendor evidence, and newly inspected public K-snake X11 vendor JavaScript. No device commands, configuration writes, installations, or firmware downloads were performed. Companion behavior is unchanged.

Offsets are zero-based within the 64-byte 55/AA payload, excluding Windows' leading zero report-ID placeholder.

Reproduction from the repository root: `python tools/analysis/analyze-undecoded.py`. Detailed observations and source snippets: `undecoded-byte-evidence.json`. The source envelope is preserved in `ksnake-page-response.txt`; only the original JS after the reader separator is hashed.

## 1. Byte 3: additive-check byte, with a critical exception

The relationship

`P[3] == (sum(P[4:64]) & 0xFF)`

holds for all 36 captured observations outside command30 in the inspected corpus. This includes 26 unsolicited events with 15 distinct payloads, settings at two stages, version text, identifier and both FF-filled key-table variants.

| Reply command | Observations | Distinct payloads | Additive matches |
|---|---:|---:|---:|
| 03 version | 2 | 1 | 2 |
| 04 identifier | 1 | 1 | 1 |
| 08 key-table query | 2 | 2 | 2 |
| 0E settings | 5 | 2 | 5 |
| FA unsolicited notification | 26 | 15 | 26 |
| 30 battery query | 34 | 7 | **0** |

Counts include repeated captured data; they are not all independent experiments. Zero suffixes mean the evidence cannot distinguish summing all remaining bytes from summing a meaningful prefix followed by zero padding. No corrupt-packet injection was performed: this establishes an exact observed relationship, not proof that firmware enforces it.

### Controlled differential already present

The original authorized stage change produced two settings replies differing only at:
- Byte12: stage4→3.
- Byte3: `E4→E3`.

All other 62 bytes remained identical. The later stage4 backup returned `E4`. This is stronger evidence for a data-dependent additive check than simply spotting a pattern in one packet.

DPI events reduce to `P[3] = 0x1F + stage` for the captured polling code2 and fixed header. Battery A5/D0 events reduce to `P[3] = (0x0A + percentage + charging) mod256`; the AE/D0 event with its different header produces `0x0B + percentage + charging`. These are consequences of the full sum, not independent formulas to hard-code.

### Why not enforce this everywhere?

Every captured battery-query response has byte3=`0B`, even when percentage/charging changes. Their sums range through other values. The known working outbound settings packet also uses a constant `0A` at byte3, not the observed receive checksum. Therefore:
- Do not add a universal checksum gate to all replies.
- Do not rewrite settings-write header byte3 based on this inference.
- A command-specific observational integrity check could be added later, but this investigation does not alter the app.

The related EWEADN macro writer explicitly computes `sum(count,address,reserved,data) & 255` for a different command/transport. This supports an additive-check convention, not blanket compatibility.

## 2. Header bytes: what is established and what is not

| Offset | Observation | Conclusion |
|---|---|---|
| 0 | 55 on requests; AA on replies | Direction marker established for this transport |
| 1 | Echoed query opcode; FA on notifications | Command/event discriminator |
| 2 | 00, A5 or AE depending packet family | Envelope discriminator; NOT read/write direction: A5/AE both occur in incoming events |
| 3 | Additive relationship above, except command30 | Command-specific check/header field |
| 4 | 38 version/settings/battery events; 2A identifier;20/2C key-table bodies;0A DPI event | Often length-like, **not proven universal length** |
| 5..7 | 00/01 family-dependent | Unknown flags/address/routing fields; insufficient independent variation |
| 8 in FA | 10 DPI; D0 battery | Validated subtype roles |
| 9..10 in FA | Stage+candidate rate, or battery%+charge | Subtype-dependent values; never decode by offsets alone |

Length caveat: the DPI event has byte4=`0A`, yet the meaningful polling-code candidate sits at payload10. Battery query replies also use0A while the matching request uses2E. This prevents assuming one global 'byte4 bytes after header' structure.

Both key-table replies are structurally self-consistent: body length32/44 entirely FF, matching length-like byte4 and additive sum yielding zero. They are not random garbage or truncated transport packets. They remain unusable as mappings; 'empty/uninitialized', 'unsupported region' or a model-specific address/query mismatch are unresolved explanations.

## 3. Full settings variation boundary

Across five stored settings observations (two distinct payloads), **only bytes3 and12 vary**. Byte8, byte9, bytes25..47 and bytes48..63 never independently varied. The backups cover stage changes, not controlled lighting/sensor changes.

| Region | IF-603 value | Strongest current statement |
|---|---|---|
| 8 | 00 | Writer explicitly fills zero in related vendor code; meaning unknown |
| 9 | 01 | Named light mode in vendor code; model-specific effect enumeration |
| 25..47 | all00 | Unused by inspected X11 config encoder/decoder; no evidence for RGB, Y-axis DPI or extra profiles |
| 48 | 00 | Related code names scroll direction; IF-603 physical/write semantics untested |
| 49 | 02 | Related code names LOD; not a measured2mm |
| 50 | 01 | Sensor flags in related code; exact bit names conflict |
| 51 | 0A | `key_respond`; no adjustment handler in inspected X11 page; milliseconds not established on IF-603 |
| 52 | FF | `sleep_light`; X11 offers1,3,5,10,20,30,60 minutes; FF outside those choices, unknown sentinel/default |
| 53 | FF | `highspeed_mode` merely carried by X11 serializer; not established enabled or safe-mode state |
| 54 | 00 | X11 writes packed wake/movement-light here |
| 55 | 00 | X11 reads wake/movement-light here with reversed nibble positions—source asymmetry |
| 56..63 | all00 | Undecoded/reserved/padding; preserve, not writable feature storage |

Zeros prove observed values, not lack of firmware support. The X11 writer allocates a new zero array and never assigns25..47; do not replace the companion's preserve-unknown-bytes approach with it.

## 4. Stronger vendor trace and contradictions

Newly acquired matching-transport source:
https://x1a11.yjx2012.com/_next/static/chunks/app/page-8b304dfc1e30859a.js

82,330 UTF-8 bytes; SHA-256 `a89666eef4b6376c9fee27abf3adbc3743efc2c2b34416da7cea80592ffafaf1`.

Its transport strips the first report-ID element then sends report0 with64 bytes starting55. This is closer than the F0 EWEADN transport, but remains another retail model, not an IF-603 specification. Source never executed or connected to hardware.

### Sensor bits resolved within that specific client

The JS binds bit1 to translation616, bit16 to617, bit32 to618. Its dynamically linked English translation supplies:
-616 = Ripple Control.
-617 = Linear Correction.
-618 = Motion Sync.

Source: https://x1a11.yjx2012.com/_next/static/chunks/249.bc3db8515e1858c6.js

Therefore X11 maps **01=ripple,10=linear correction,20=motion sync**. The EWEADN advanced client maps **01=linear correction,10=ripple,20=motion sync**, and its lighting UI uses yet another label for10. Shared bit20 is still only a candidate on IF-603. Do not turn IF-603 raw01 into an enabled-feature claim.

### Sleep and wake

X11's sleep handler writes1/3/5/10/20/30/60, with minute labels. Its read function uses payload55 low-nibble wake and high-nibble movement-light; its write uses payload54 high-nibble wake and low-nibble movement-light. Confirmed directly in shipped JS, not just copied third-party comments. This could be a client bug or firmware asymmetry; current IF-603 zeros cannot discriminate it.

The translation contains 'Button Delay Response (ms)' and 'Game Safe Mode', but their keys638/650 are not invoked as controls in this inspected page. Text presence alone is not proof of an implemented setting.

### UI colors are not wire fields

The X11 model-default chunk contains six hex RGB colors for the DPI UI, but the config writer serializes only the numeric DPI values. These colors do not explain IF-603 bytes25..47 and do not establish programmable LED colors.

Model defaults: https://x1a11.yjx2012.com/_next/static/chunks/968.d6459d3fc8827d54.js

### Newly found online-status read candidate

`getDeviceOnline()` builds report0 payload:
`55 ED 00 01 2E 00 00 00 ...` (zero-filled remainder).

It interprets reply payload8==2 as online. The event listener likewise recognizes incoming `AA ED` and tests byte8==2. This command was absent from the earlier third-party codec inventory. **Not sent to IF-603 in this pass.** It is a useful next source-backed read-only experiment for awake/asleep/off state, with uncertainty retained for model compatibility.

### Battery envelope corroboration, not expanded validation

The X11 event listener recognizes any AA/FA plus subtypeD0 as battery9/charge10 without testing byte2. This supports a common semantic intent for AE/D0 and A5/D0, but only A5/D0 has been correlated across IF-603 charging transitions. The companion's conservative envelope boundary remains unchanged.

## 5. Next experiments, ordered by safety and discrimination

1. **Online status:** send only the explicit source-backed ED read while mouse awake, then compare against a user-controlled power-off/wake cycle. Record whether the receiver responds when the mouse is off. Do not infer absence from timeout alone.
2. **Physical lighting control, if present:** baseline0E read, user presses only the mouse/dock's existing light control, then0E read. Difference at9 would link it to physical lighting; no change would not prove software lighting impossible. Keep dock vs mouse distinct.
3. **Passive dormant vendor inputs:** observe the already declared vendor reports9/10/11 while physical controls are exercised; read-only, scoped and timed. No writes to those channels.
4. **Settings-tail writes only after explicit approval:** full-profile backup; alter exactly one known candidate field; readback; independently observe physical behavior; restore; confirm restoration. Candidate byte48 scroll inversion is easier to observe than sensor smoothing, but still not justified without user approval and recovery planning.
5. **Do not probe zero regions or FF sentinels with writes.** No validated address layout, recovery path or benefit justifies that yet.

No UI controls or firmware claims should be added for the uncertain tail bytes until those experiments establish observable IF-603 behavior.
