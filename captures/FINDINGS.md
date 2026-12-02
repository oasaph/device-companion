# IF-603 passive capture: 2026-12-02

Source: `passive-20261202-125303.tsv`; decoded `passive-20261202-125303.summary.json`.

83.220 seconds, 483 receiver-scoped Windows Raw Input mouse reports, 7 vendor reports, zero recorder-cap drops, zero reported read errors. The recorder opened interface 2 with GENERIC_READ only and exclusive sharing, preventing companion transactions while held. It sent no vendor command, feature report or injected input and registered no keyboard input. User physical DPI presses did change the device's stage.

## Confirmed DPI notification

Six interface-2 unsolicited reports appeared during the DPI-button phase. Removing Windows' leading zero report-ID byte:

`AA FA AE xx 0A 01 01 01 10 SS 02 00 ...`

- Payload byte 8 = `10`: observed DPI-event subtype.
- Payload byte 9 = stage `05, 06, 01, 02, 03, 04` in order.
- Payload byte 10 = `02`, consistent with previously queried polling code 2; it was not varied in this capture.
- Byte 3 varied `24,25,20,21,22,23` with stage; checksum/encoding semantics not established.
- Six complete events were received at 6912,7511,8154,8681,9244,9811 ms. These are host arrival times, not measured click-to-report latency.
- Last stage event = 4, corresponding to the previously read 2400 DPI table entry. No automatic restore command was sent.

This establishes the event-driven DPI path on this IF-603. A future listener must distinguish event subtypes and route query replies separately, rather than flushing the input queue every poll.

## Other vendor notification

At 24648 ms, another `AA FA AE` event appeared:

`AA FA AE 4F 38 01 01 01 D0 44 00 00 ...`

Payload byte 8 = `D0`, not a DPI event. Bytes 9/10 = 68/0 plausibly resemble battery/charge but are **not confirmed**. Never decode this as stage 68. Related vendor code also excludes D0 from DPI handling.

## Physical input evidence and gaps

- Back/X1: three down/up pairs in the instructed phase, raw button flags `0040` / `0080`.
- Forward/X2: one down (`0100`) in the phase; no complete sequence/release observed.
- Left: incomplete sequence (one down, two ups).
- Right: two complete down/up pairs, one in the click phase and one in movement phase.
- Wheel vertical/horizontal: no captured wheel events.
- Middle: no captured edges.
- Movement: 457 nonzero relative-motion reports across phases, including 332 in the instructed movement phase. Net totals are not distance/physical-CPI measurements.

Raw Input was deliberately foreground-only and VID/PID-filtered. There was a gap spanning the wheel/middle phases. Focus loss or action timing may explain missing events, but focus transitions were not logged, so the cause is unknown. Zero recorder drops does not establish complete Windows/device delivery. A bounded retry using receiver-filtered background Raw Input plus focus markers can resolve the missing controls without keyboard capture.

## Recommendation

Implement an event-driven vendor reader for `AA FA AE` subtype `10` DPI changes, retaining slower battery/settings reconciliation. Keep subtype `D0` raw until independently correlated. Do not infer onboard remapping or firmware access from these notifications.

## Background repeat: 12:56 UTC

Source: `passive-20261202-125647.tsv`; decoded `passive-20261202-125647.summary.json`.

83.124 seconds; **637 mouse reports, 9 vendor reports**, zero recorder-cap drops, zero reported errors. Raw Input used background INPUTSINK with the same receiver VID/PID filter. No keyboard registration, injected inputs, or vendor writes. The initial focus marker was inactive; no later focus transitions were logged. This repeat captures the missing controls but does not retroactively prove exactly where the first run lost focus.

| Input | Observed in instructed phase |
|---|---|
| Back/X1 | 3 complete down/up pairs |
| Forward/X2 | 3 complete down/up pairs; also one right-click pair in this phase |
| Vertical wheel | 4 positive +120 events, then 3 negative -120 events |
| Middle | 3 complete down/up pairs |
| Left | 2 complete down/up pairs |
| Right | 2 complete down/up pairs in click phase |
| Movement | 540 nonzero relative-motion reports in movement phase |

Eight DPI events reported **5→6→1→2→3→4→5→6**, all subtype `10`, all with byte10=`02`. This independently repeats the six-stage cycle but ends at **stage6**, corresponding to the existing **8000 DPI** table entry. No software restoration was performed; the user was informed that four physical DPI presses would return to stage4. Do not describe this repeat as six presses or restored to its initial stage.

One subtype `D0` event again carried bytes9/10=`44 00` (68/0). Battery/charge remains a hypothesis; repeating a value does not validate its semantics. No horizontal-wheel event was observed; horizontal-pan physical support remains unknown.

All five standard buttons plus vertical wheel and relative movement now have direct IF-603 input evidence. This supports host-side mappings and diagnostics, not onboard remapping or macro storage. DPI notification support is confirmed across both runs.

