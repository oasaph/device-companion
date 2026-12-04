# Device Companion documentation

[Project overview](../README.md)

Start with the task you want to complete. User instructions describe the current application; technical references and historical evidence are kept separate.

## Use the app

| Your goal | Read |
| --- | --- |
| Install, connect and choose a language | [Get started](getting-started.md) |
| Monitor devices, change settings, add read-only devices or configure Windows profiles | [User guide](user-guide.md) |
| Add battery/charging support for another HID device | [Device plugins](device-plugins.md) |
| Resolve missing readings, disabled Apply or access errors | [Troubleshooting](user-guide.md#troubleshoot-a-connection) |
| Understand what has actually been tested | [Verification status](verification.md) |

Device Companion is an open-source, local-first peripheral companion. The shell renders any admitted profile: the Hrebos Osiris IF-603 pointer and the Logitech G535 audio profile ship built in, and read-only `descriptor.v1` files add battery/charging for other HID devices. Each profile runs its own session, so devices report independently. Descriptors never write settings or observe input. Linux is experimental and has not passed native runtime/physical-device verification; hardware settings writes remain experimental on both platforms.

## Build and extend

- [Build and verify](development.md): prerequisites, commands, artifacts, tests, device-config validation and capture tooling.
- [Device plugins](device-plugins.md): the read-only descriptor schema, matching, limits and trust model.
- [Built-in device configs](../devices/README.md): the embedded profiles reviewed with their compiled codecs.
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
