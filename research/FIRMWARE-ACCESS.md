# IF-603 firmware image access investigation

## Conclusion

**No firmware-image dump command, exact IF-603 update image, validated flashing procedure, or recovery/bootloader entry procedure was established.** This means **not found/unsupported by the current evidence**, not that the hardware is inherently impossible to read or update.

Reading the `55 03` version/build reply is established on the cable transport. It is **not reading the firmware image**. Reading/writing `0E`/`0F` settings is not a flash-image read/write API; a settings backup is not a firmware recovery backup. An updater downloading a vendor file is likewise not dumping the installed device firmware.

This pass was offline/static only: existing captures, public website reads, and inert JavaScript analysis. No vendor JavaScript was executed, no device commands were sent, and no bootloader, erase, flash, unknown-command scan, installer execution, or update-image download was attempted. Application code was not changed. Inspection date: 2026-12-02.

## Exact device evidence

Source: [complete cable inventory and fixed queries](wired-usb-check.json), with the receiver unplugged according to the capture scope. Cable identity is `A8A4:2255`; the separately recorded receiver identity is `A8A5:2255`.

All ten cable HID collections were inspected:

| Interface/collection | Usage page:usage | Input/output/feature bytes |
|---|---|---|
| MI00/01 | `0001:0002` mouse | 9 / 0 / 0 |
| MI00/02 | `000C:0001` consumer | 5 / 0 / 0 |
| MI00/03 | `0001:0080` system | 2 / 0 / 0 |
| MI00/04 | `FFA5:0088` vendor | 2 / 0 / 0 |
| MI01/01 | `0001:0006` keyboard | 9 / 2 / 0 |
| MI01/02 | `000C:0001` consumer | 3 / 0 / 0 |
| MI01/03 | `0001:0080` system | 2 / 0 / 0 |
| MI01/04 | `FF05:0002` vendor | 64 / 0 / 0 |
| MI01/05 | `FF06:0002` vendor | 64 / 64 / 0 |
| MI02 | `FF01:0010` configuration | 65 / 65 / 0 |

Lengths above are the captured Windows HID capabilities, not invented application-payload lengths. MI02 uses report ID zero with a 64-byte `55`/`AA` body and Windows' extra leading zero byte. The FF05/FF06 channels were previously associated with reports 10/11 in [protocol research](protocol-source-research.txt); this length inventory alone does not derive report IDs.

There is **no FFAB usage-page collection in this complete normal-mode cable inventory**. That does not rule out a different bootloader enumeration after an unknown transition. **FF06 is not identified as OTA**: bidirectional vendor HID capacity proves neither its command vocabulary nor a firmware purpose.

The cable `55 03` response contains `YJX.co.mouse`, binary bytes `AA 02 03`, ASCII `220`, and build-like strings `Nov  4 202510:53:55` and `May  6 202415:15:45`. Preserve the raw response: it is not a wholly printable version string and is not a firmware byte stream. Earlier receiver evidence contains different build text, so receiver and mouse must not be treated as interchangeable flash targets. A `55 04` identifier/descriptor read recorded elsewhere is also not an image dump.

## Official Hrebos model/support search

Primary sources checked:

- [Hrebos IF-603 Osíris product page](https://hrebos.com.br/produto/hrebos-premium-mouse-8000-dpi-osiris-preto/).
- [Hrebos keyboards/mice catalog](https://hrebos.com.br/product_types/tecladosemouses/).
- [Hrebos homepage](https://hrebos.com.br/).

Search-index results from the primary domain identify the product as IF-603, with descriptive copy also saying IF-603R, and advertise up to 8000 DPI. These retail strings do not identify PCB, MCU, bootloader, image format, or hardware revision.

Direct product-page acquisition failed with `ECONNRESET`; homepage and catalog acquisition returned HTTP 403. Searches for `Hrebos IF-603 Osiris driver firmware download`, exact-model `driver`, domain-scoped download/driver/firmware, and Hrebos firmware/download/drivers did not surface an exact-model firmware image, release manifest, updater, or recovery instructions. General support searches also matched unrelated physical phone supports and unrelated audio drivers; these are not evidence for this mouse.

**Limit:** a blocked page and bounded search results cannot establish that Hrebos publishes no download anywhere. No complete download directory or vendor support response was obtained. No guessed download URLs, third-party driver installers, or unrelated images were used. The outstanding primary-source requirement is a Hrebos-supplied exact IF-603 hardware/revision-to-image mapping and documented update/recovery procedure.

### Focused official-updater follow-up

A follow-up search covered Hrebos/Osíris with IF-603, IF-603R, IF-603PT and IF603 plus firmware/software/driver/download/manual terms, including the official domain and indexed manual references. Results again surfaced the official IF-603 product page and retail descriptions, but no downloadable updater, exact-model firmware file, release manifest or recovery instructions. No candidate executable was acquired or run; provenance/device compatibility therefore could not be validated for any updater.

The browser resolved the direct-access failure: the corporate web filter displayed an **Acesso Restrito** page and categorized `hrebos.com.br` as **Suspicious**. Static reads and the ordinary local HTTP client also received403. This is an access-policy limitation, not a claim that the manufacturer is malicious or has no downloads. No proxy/filter bypass was attempted. The third-party manuals directory also returned403/bot protection; its contents remain unverified.

The indexed official site lists `atendimento@hrebos.com.br`, telephone `+55 11 95989-2971`, and the [official contact form](https://hrebos.com.br/faleconosco). No message was submitted. The next actionable source is a manufacturer response identifying an IF-603 updater and separately confirming compatibility for wired mouse A8A4:2255 and receiver A8A5:2255, supported hardware revisions, current firmware/build identifiers, interrupted-update recovery, and whether firmware readback exists. A generic mouse configuration application is not sufficient proof of firmware-update support.

## Matching-transport shipped K-snake client

The live [x1a11.yjx2012.com landing page](https://x1a11.yjx2012.com/) identifies **K-snake X11**, not Hrebos IF-603. It links the same page bundle already preserved in `ksnake-page-response.txt`. This is a useful protocol-family comparison, not model compatibility certification.

### Acquired sources

URLs below are relative to `https://x1a11.yjx2012.com/_next/static/chunks/`:

| Source | UTF-8 bytes | SHA-256 |
|---|---:|---|
| `app/page-8b304dfc1e30859a.js` | 82,330 | `a89666eef4b6376c9fee27abf3adbc3743efc2c2b34416da7cea80592ffafaf1` |
| `703-75146d0e4411d030.js` | 227,726 | `118adc1ed1a20927f07ec362b6eaf3316ca9e77c9c4df573bdb1f72bb1eefde9` |
| `447-23e1431d7f23ce0a.js` | 77,217 | `6d8f267a1e1d1fca0ef35bae4b88176830ec36a07dc33397cccadf87464028ec` |
| `app/layout-90214978e3460ede.js` | 443 | `331d302a21b4e9d5d497d517cca992abee326153c9ae71d884ab5c42e3fc2224` |
| `249.bc3db8515e1858c6.js` | 4,286 | `745f6939eb5f8293a071f7c8219d28051b44b6479eab84dfb3774c8ff3e5a033` |
| `968.d6459d3fc8827d54.js` | 1,368 | `86a515523b02f9d76ad79f5dfde4b2b627188409730a3bae3ae3865dc2a9d410` |

The [webpack manifest](https://x1a11.yjx2012.com/_next/static/chunks/webpack-7ab5740ab8ac6242.js) maps dynamic chunk IDs 234/249 to Chinese/English translations and 968 to model defaults. The defaults name K-snake X11 V1 and contain button/DPI/light/report-rate settings, not a firmware image map. The two initially truncated supporting downloads were recovered from the reader's complete retained response artifacts before analysis/hash reporting.

### Firmware-relevant observations

- Main bundle `getVersionInfo` (zero-based JS character 7738) constructs `[0,85,3,...]`: report 0, payload `55 03`. It displays reply bytes 23–25 as three digits separated by dots. This consumes version metadata, not executable memory. Applying that short parser to IF-603 would discard substantial identity/build information.
- `getMacroData` (near character 11476) requests a fixed 4096-byte macro area using legacy report 6/command `0C`, in chunks up to 56 bytes, then takes reply slices starting at 8. That is not an arbitrary firmware-memory read API and is not validated on IF-603. No such command was sent.
- Adjacent `setMacroData` writes macro chunks with `55 0D` and commits with `55 10`. `resetMacroData` uses legacy `[6,15,4]`; `restoreFactorySettings` has an empty method body. These are not evidence of firmware erase, bootloader entry, or flashing.
- The page bundle contains no case-insensitive occurrences of `firmware`, `boot`, `upgrade`, `update`, `dump`, or `.fot`. Apparent `.bin` substring matches are `.bind`, not image URLs. Inspection of the supporting sources found no firmware image/update mapping; English `Flash` occurrences are lighting labels.
- No IF-603 image map, bootloader transition, firmware dump loop, or update transfer sequence was identified in the inspected sources. This is a bounded source finding, not proof that hidden/dynamic code or device firmware cannot support these functions.

### REA provenance and limits

REA analyzed the files as inert text; no bundle bootstrap or HID calls ran:

- Main page complete parent Evidence: `ev_ff6db7f77f52797b48c685486a46a7ce63dcd651cef760320c68b2532c1ff24b`. One JS file parsed, 82,330 bytes, zero parse failures; syntax examination complete.
- Five supporting files parent Evidence: `ev_2ee5d7a45c43373f72a72dff86a0bfb69a51217250f3560e6bda02594ed4e546`. Five files parsed, 311,040 bytes, zero parse failures; three examinations complete and two limited. Main page was inventoried but deliberately not reanalyzed in this second selection.

Both runs used `semantic_analysis: structure-only`; graph coverage is partial and semantic relationships were not established. The second run reports one application unknown and 72 semantic unknowns. The lexical/body observations above supplement that provenance; neither REA summary nor string absence proves global runtime absence. Framework bundles, Chinese translation, every possible route, and network-delivered content were not exhaustively analyzed.

A six-record, 1,749,613-byte REA evidence bundle was exported to `C:\Users\i446684\AppData\Local\Temp\if603-firmware-evidence.json`; acquired temporary sources are in `C:\Users\i446684\AppData\Local\Temp\if603-firmware-vz8d0pv4`. These temporary paths are session evidence, not durable repository dependencies. Main page source remains durably available in the existing repository envelope.

## Separate EWEADN OTA code is not an IF-603 updater

Existing [command inventory, OTA section](vendor-command-inventory.json) and [retained source snippets](vendor-static-evidence.json) describe the EWEADN client at:

https://eweadn1.yjx2012.com/_next/static/chunks/app/detail/page-808e150d106d20df.js

That prior static evidence records usage page **FFAB**, report **AB**, a seven-byte identification payload, version/info operations, update negotiation, and outbound firmware blocks/continuations. It also records an ambiguity where the client retries a different report-buffer framing. It does **not** establish the IF-603 `55` transport as that OTA protocol.

The explicit `.fot` map names EWEADN E7, E9, E11, E11 PRO, A6 and G2SE A. It has no explicit Hrebos IF-603 mapping in the retained map. Shared YJX origin, similar model names, a shared VID family, or a writable HID channel are insufficient to choose one of those images. This pass reviewed the existing inventory/snippets; it did not independently reanalyze the complete EWEADN deployment or fetch any `.fot` image.

The recorded OTA version request reads a version. The recorded file-fetch/update flow transfers a server image **to** the device. Neither is a device firmware-dump capability. No general firmware readback operation is established by that catalog. Do not send its identification/negotiation commands to IF-603 as a compatibility test.

## Capability decision and remaining requirements

| Question | Current answer |
|---|---|
| Can we read version/build metadata over cable? | Yes, existing `55 03` capture. |
| Can a settings backup restore erased firmware? | No evidence; settings bytes are not a firmware image. |
| Can we dump installed mouse or receiver firmware now? | No validated image-read procedure found. |
| Can we safely update exact IF-603 firmware now? | No exact image mapping, verified updater transport or recovery procedure found. |
| Is firmware update/readout impossible? | Unknown; current evidence cannot establish impossibility. |
| Is FF06 OTA? | Unknown; do not label or probe it as OTA. |
| Does lack of FFAB prove no bootloader? | No; inventory covers current normal-mode enumeration only. |

Safe next evidence acquisition is a vendor-provided updater/image/release manifest explicitly matching mouse and receiver hardware revisions, followed by static inspection without execution. Needed facts include supported USB IDs in each mode, MCU/flash layout, protected or encrypted regions, image integrity/signature rules, bootloader transition, erase/write/verify sequencing, interrupted-update recovery, and whether readback is supported or locked. An update-only bootloader may still provide no dump command.

PCB/MCU identification or debug-port investigation would be separate work requiring physical access and risk review; there is presently no basis to promise SWD/JTAG/ISP readout or bypass of read protection. Until stronger exact-model evidence exists, keep firmware operations absent from the companion and preserve raw version/settings evidence without marketing it as a full-device backup.
