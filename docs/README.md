# Device Companion documentation

[Project overview](../README.md)

Start with the task you want to complete. User instructions describe the current application; technical references and historical evidence are kept separate.

## Use the app

| Your goal | Read |
| --- | --- |
| Install, connect and choose a language | [Get started](getting-started.md) |
| Monitor the mouse, change settings or configure Windows profiles | [User guide](user-guide.md) |
| Resolve missing readings, disabled Apply or access errors | [Troubleshooting](user-guide.md#troubleshoot-a-connection) |
| Understand what has actually been tested | [Verification status](verification.md) |

The Hrebos Osiris IF-603 mouse and the Logitech G535 headset are registered; each runs its own session, so both can report at once. The headset exposes battery and charging, plus write-only mic passthrough and auto-off settings. Linux is experimental and has not passed native runtime/physical-device verification. Hardware settings writes remain experimental on both platforms.

## Build and extend

- [Build and verify](development.md): prerequisites, commands, artifacts, tests and capture tooling.
- [Code of conduct](../CODE_OF_CONDUCT.md): community expectations and the private enforcement contact.
- [Linux distribution](linux-distribution.md): planned package-manager channels, their policy
  constraints and the order to add them; none is implemented yet.
- [Architecture and extensions](architecture.md): platform boundaries, device drivers, safety contracts and translations.
- [Documentation conventions](documentation-style.md): audience, organization and writing rules, with primary-source guidance.

## Consult technical evidence

- [IF-603 capability ledger](CAPABILITIES.md): verified protocol fields, candidate interpretations and unknown operations.
- [Historical UI review](UI-REVIEW.md): inspection findings and limits from earlier UI revisions, not a current accessibility certification.
- [Cable investigation](../research/WIRED-USB-FINDINGS.md): direct USB reads, input, DPI events and guarded stage writes.
- [Firmware access investigation](../research/FIRMWARE-ACCESS.md): updater search, source provenance and unresolved image/recovery support.
- [Undecoded fields](../research/UNDECODED-BYTES.md): source comparisons and interpretation limits.
- [Input captures](../captures/FINDINGS.md), [battery captures](../captures/BATTERY-FINDINGS.md) and [online/offline captures](../captures/ONLINE-FINDINGS.md).

Raw research artifacts remain under [`research/`](../research/) and recorded sessions under [`captures/`](../captures/). Their filenames and historical observations are evidence, not current product promises. Keeping them in place preserves analyzer paths and provenance links; `docs/` is the navigation point for maintained guides and technical explanations.
