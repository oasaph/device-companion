# IF-603 D0 battery-event correlation

## Evidence and scope

Capture: `battery-20261202-131651.tsv`; analysis: `battery-20261202-131651.summary.json` and `.analysis.txt`.

210.199 seconds, 32 matched known battery-query replies, 42 total raw reports, no recorded read errors. Ten reports were unsolicited `AA FA A5 ... D0` notifications; 32 were `AA 30` battery-query replies. Each phase began with ten query-free seconds. Queries subsequently ran approximately every five seconds, independent of notification arrival. Only the established battery query was transmitted; no configuration commands. The companion listener was paused through its actual UI.

The original live counter and end line say `d0=0`: that counter incorrectly required envelope `AE`, seen in earlier passive captures. All raw frames were saved. Corrected offline analysis accepts the observed `A5` variant and identifies ten events. This is an analysis correction, not an altered capture. The acquisition source was corrected for subsequent runs.

An earlier session `battery-20261202-131046.tsv` never started and contains no battery evidence. Receiver-lock startup errors now include native error details and use a bounded retry only for Windows sharing/lock violations.

## Observed frame

Offsets exclude Windows' leading zero report-ID byte; payload length is 64.

`AA FA A5 xx 38 01 01 00 D0 PP CC 00 ...`

| Offset | Observation / interpretation |
|---|---|
| 0..2 | `AA FA A5` event envelope in this experiment |
| 3 | Varied; checksum/encoding not established |
| 4..7 | `38 01 01 00` throughout these ten frames |
| 8 | `D0` notification subtype |
| 9 (`PP`) | Device-reported battery percentage; correlated values 69,70,76,77 |
| 10 (`CC`) | Charge state: 0 off charge, 1 charging |
| 11..63 | Zero in observed frames; not assigned semantics |

Reference query: `55 30 A5 0B 2E 01 01 00 00 00`; reply percentage at payload8, charge at payload9. Notification offsets are one byte later and must not be confused with query offsets.

## Correlation results

| Event time (s) | D0 percent / charge | Subsequent same-phase query | Interpretation |
|---|---|---|---|
| 0.643 | 70 / 0 | 70 / 0 | Match; before any query |
| 2.212 | 70 / 1 | 70 / 0 | Intermediate state, not independently sampled |
| 8.152 | 70 / 0 | 70 / 0 | Match; before any query |
| 32.900 | 70 / 1 | 70 / 1 | First dock-on transition; query-free phase window |
| 61.041 | 76 / 1 | 76 / 1 | Percentage change corroborated |
| 92.299 | 76 / 0 | 76 / 0 | First dock-off transition; query-free phase window |
| 121.438 | 69 / 0 | 69 / 0 | Percentage change corroborated |
| 138.828 | 69 / 1 | 69 / 1 | Second dock-on transition; query-free phase window |
| 181.837 | 77 / 1 | 77 / 0 | Intermediate state ~550ms before charge-off event |
| 182.387 | 77 / 0 | 77 / 0 | Second dock-off transition; query-free phase window |

Eight of ten events match neighboring query readings exactly. The two remaining events precede another event before any query samples that state; they are neither independently validated nor evidence of a decoder mismatch. Phase markers are displayed instructions, not independent dock-contact sensors. Repeated charge transitions plus query correlation support the meaning of the two fields for the observed `A5` envelope.

The three events preceding the first query and repeated transitions in query-free windows establish unsolicited reporting, not merely alternate formatting of query responses. They do not establish behavior after reboot, under every power mode, or at every battery level. Percentage is the firmware estimate: jumps while charging/discharging do not measure actual capacity, health or charge gained.

## Safe implementation boundary

Evidence now supports event-driven **reported percentage and charging** for the captured `AA FA A5`, subtype `D0`, 64-byte payload, with percent0..100 and charge0/1 validation. Retain slower query reconciliation for missed events, startup, reconnection and untested states.

Earlier `AA FA AE ... D0 44 00` frames remain a related-envelope hypothesis: they carried plausible68/0 but were not independently paired with queries or charging transitions. Do not silently promote every `AA FA` / `D0` frame to battery data. Keep the DPI `AE/10` decoder separate.

The later integration now decodes the validated A5/D0 battery events, updates the tray/dashboard in receive order, and retains slower query reconciliation. AE/D0 remains ignored. Live updates was explicitly re-enabled at the user's request; the historical capture itself made no configuration writes.
