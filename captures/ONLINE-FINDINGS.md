# IF-603 online status experiment

Source: `online-20261202-140318.tsv`; offline summary: `online-20261202-140318.summary.json`.

80.185-second guided awake → physical OFF → receiver-mode ON experiment. Receiver remained enumerated throughout. Sent only source-backed `55 ED 00 01 2E 00 00 00 ...` status reads and the known `55 30 A5 0B 2E 01 01 00 00 00 ...` battery reads. 26 matched replies, 33 total reports, zero timeouts or I/O errors. Companion Live updates was paused through the real checkbox and restored to true after capture. No configuration writes.

Offsets below exclude Windows' leading zero report-ID placeholder. Timed phase prompts are not exact switch-actuation timestamps; initial old-state replies immediately after prompts are expected.

## Confirmed query state

| Phase | ED query response P8=2 | ED query response P8=1 | Battery-query values |
|---|---:|---:|---|
| Initially on | 6 | 0 | 68%, charge0 (1 reply) |
| Off prompt / power-off | 1 | 5 | 68%, charge0 (3 replies) |
| On prompt / power-on | 7 | 1 | 68%, charge0 (2 replies) |

`AA ED 00 03 01 00 00 00 02 00 ...` correlates with mouse on/online.

`AA ED 00 02 01 00 00 00 01 00 ...` correlates with mouse switched off/not online.

This supports query payload byte8 **2=online,1=offline** for the tested receiver power cycle. Other values remain unknown, not automatically false. Ordinary idle sleep, Bluetooth selection and out-of-range behavior were not tested.

**Critical:** battery queries continue to return a plausible value with the physical mouse off. A successful battery read establishes receiver response, not fresh mouse telemetry or mouse connectivity. The app currently uses receiver/query success as connection feedback and should be improved separately using ED state.

## Unsolicited online transitions

Two additional `ED` frames were not matched to an outstanding query:

- 27.099s: `AA ED AE 05 01 01 01 01 01 00 ...` → offline.
- 52.553s: `AA ED AE 06 01 01 01 01 02 00 ...` → online.

Their envelope differs from query responses: P2=AE and P5..7=01. P8 retains the same state. Both satisfy the observed additive check P3=sum(P4..63) mod256. This establishes a candidate event-driven online-state path correlated once in each direction; initial ED query and periodic reconciliation should remain if integrated. Do not treat all ED frames as query replies solely because the opcode matches.

## Additional wake packets retained undecoded

The on transition emitted two `AA E6` packets (~52.524/52.526s), followed by ED online and a DPI notification. No E6 request was sent. Their P4=14 and P5..6 are ASCII `ID`, with mixed ASCII/binary body and differences at P19/P24. Their exact purpose is unknown; identity/radio telemetry are hypotheses, not a decoded identifier, RSSI or pairing credential.

DPI wake notification:
`AA FA AE 24 0A 01 01 01 10 04 03 ...`

Stage remains4, but P10=03 differs from earlier P10=02. It is still only a polling-code candidate: no full settings query was taken in this test, so do not claim the polling rate changed or mutate configuration.

AE/D0 wake notifications followed:
- 53.147s: percentage-like P9=80, P10=0.
- 53.915s: P9=68, P10=0.

Subsequent known battery queries returned68/0. This adds evidence that AE/D0 may carry battery information but also exposes a transient80 before68. There is no paired charging transition for this envelope, so the production decoder remains unchanged (A5/D0 only).

These wake-specific E6 frames also mean the prior offline additive-check result was only scoped to its earlier corpus; checksum-like headers must be reevaluated per new packet family rather than universally enforced.

## Next application change

Distinguish **receiver missing**, **receiver present / mouse offline**, and **mouse online**. Initialize with a verified ED query, route AE-envelope ED notifications independently from query replies, and mark cached battery as last known while offline. Do not erase history or record cached off-state battery as new physical measurements. Sleep/out-of-range semantics need separate observation.

Subsequent app integration passed a live power-off/on check: offline notification reached UI, hardware Apply and fresh telemetry were disabled, manual offline refresh returned no snapshot, battery-history sample count did not increase from cached/late battery data, and wake automatically refreshed full settings. Unsaved hardware edits survived. Missing-receiver/access-error presentation was tested separately without physically unplugging the receiver. No configuration writes were sent.
