# Device plugins and JSON profiles

Device Companion treats every device as a profile. Two profiles ship built in — the HREBOS Osiris IF-603 pointer and the Logitech G535 headset — and you can add others with a JSON descriptor. This page defines the format, the limits and the trust model.

**v1 is read-only.** A descriptor can read battery and charging. It cannot change settings, observe input, run code or reach the network. The built-in profiles keep their compiled codecs and their existing verified write and input paths.

## Two kinds of config, one validator

| Kind | Location | Protocol | Can write settings | Can observe input |
| --- | --- | --- | --- | --- |
| Built-in profile | Embedded resource from `devices/*.json` | `builtin.if603`, `builtin.g535` | Yes (codec) | Yes (codec) |
| User descriptor | Device Companion data directory | `descriptor.v1` | No | No |

Application startup, the test suite and the CI gate all parse through `DeviceConfigLoader.Parse`. There is no second schema implementation to drift.

## Install a descriptor

| Platform | Directory |
| --- | --- |
| Windows | `%LOCALAPPDATA%\DeviceCompanion\devices` |
| Linux | `$XDG_DATA_HOME/DeviceCompanion/devices` (default `~/.local/share/DeviceCompanion/devices`) |

1. Open **Settings → Device support**.
2. Choose **Open devices folder**; the app creates the directory and opens it.
3. Add one or more `*.json` files.
4. Restart Device Companion.

There is no live reload. **Device support** lists every accepted descriptor and every rejected file with a friendly reason; the detailed reason code is written to **Diagnostics** at startup. Subdirectories are ignored, as are non-JSON files.

Limits per directory: at most **32** descriptor files, each at most **64 KiB**. Reparse points (symlinks) are rejected; oversized files are rejected without being read.

## Matching and admission

- A descriptor matches USB only, and exactly one declared rule must match every declared value: vendor ID, product ID, interface, usage page, usage, report ID and payload sizes. The physical path is not part of the identity.
- Built-in profiles are matched first. If a descriptor rule also matches an endpoint a built-in owns, the descriptor is ignored for that endpoint and a `plugin-shadowed` warning is written once.
- If two descriptors claim the same endpoint, neither opens it; a `plugin-ambiguous` warning is written.
- The first matching endpoint triggers the normal admission prompt. Accepting persists `plugin.<id>` in the accepted set; declining persists it in the declined set and the device is never opened. **Settings → Device access** can add a declined device later without the hardware being present.
- Removing a descriptor never deletes history, settings or admission decisions.

## Read protocol

Each poll enumerates HID endpoints, matches one endpoint, opens it, writes the declared `query` exactly once and reads replies for up to 1000 ms:

- A reply is accepted only when it starts with `prefix`.
- `raw = payload[percentByte]`; `value = (raw & percentMask) >> percentShift`; values above 100 or listed in `invalidPercent` are rejected.
- `raw = payload[chargingByte]`; `value = (raw & chargingMask) >> chargingShift`; only the two declared `chargingValues` are valid.
- A valid reply sets the connected state, battery percentage and charging flag. History, the tray gauge, low-battery alerts and the Settings panel follow automatically.
- A timeout, open failure or invalid reply marks the device offline, closes the handle, writes `plugin-read-failed` once per failure streak, and retries after 3 s. Recovery writes `plugin-recovered`.
- Live updates and the reconciliation interval control automatic polls.

## Schema, version 1

```json
{
  "schemaVersion": 1,
  "protocol": "descriptor.v1",
  "id": "acme.example-device",
  "displayName": "Acme Example Device",
  "manufacturer": "Acme",
  "category": "keyboard",
  "matches": [
    {
      "vendorId": 4660,
      "productId": 22136,
      "interface": 0,
      "usagePage": 65280,
      "usage": 1,
      "reportId": 0,
      "inputBytes": 8,
      "outputBytes": 8,
      "featureBytes": 0
    }
  ],
  "battery": {
    "query": "00A1010000000000",
    "prefix": "00A1",
    "percentByte": 4,
    "percentMask": 255,
    "percentShift": 0,
    "chargingByte": 5,
    "chargingMask": 3,
    "chargingShift": 0,
    "chargingValues": { "1": "discharging", "3": "charging" },
    "invalidPercent": [255]
  }
}
```

### Validation rules

| Field | Rule |
| --- | --- |
| file | top-level `*.json`, non-reparse-point, ≤ 64 KiB, ≤ 32 files |
| `schemaVersion` | exactly `1` |
| `protocol` | `descriptor.v1` for user files |
| `id` | `^[a-z0-9][a-z0-9.-]{2,47}$`; unique across built-ins and descriptors; persisted as `plugin.<id>` |
| built-in-only fields | `capabilities`, `inputMatches`, `pointer`, `audio`, match `transport` and match `priority` are rejected in user files |
| capabilities | descriptors always derive battery; the field is built-in only |
| `displayName`, `manufacturer` | non-empty, ≤ 80 characters |
| `category` | `pointer`, `audio`, `keyboard`, `controller` or `other` |
| `matches` | 1–8 USB entries; `interface`, `reportId` and `featureBytes` default to `0`; IDs 0–65535; payload sizes 0–64; every descriptor match must declare the same payload sizes |
| `battery.query` | hex with optional spaces, case-insensitive, exactly `outputBytes` bytes (1–64) |
| `battery.prefix` | 1–8 bytes, no longer than `inputBytes` |
| `percentByte`, `chargingByte` | `0 ≤ index < inputBytes` |
| `percentMask`, `chargingMask` | 1–255 |
| `percentShift`, `chargingShift` | 0–7, default `0` |
| `chargingValues` | exactly two entries, one `charging` and one `discharging`, byte keys `0`–`255` |
| `invalidPercent` | optional byte values, default `[255]` |
| unknown or duplicate fields | the file is rejected |

Built-in configs use the same schema with a different context: `protocol` must be `builtin.if603` or `builtin.g535`, and each protocol requires its own category, capability set, matches and options. See [`devices/README.md`](../devices/README.md).

## Security and trust

- Descriptors are data. The loader never resolves URLs, reads paths from the file, spawns processes, loads assemblies or writes outside its data directory.
- The declared query is still a HID output report. Install only descriptors you trust; a hostile file can send any report bytes the device accepts, even though it cannot run code or change application state directly.
- Descriptor file names and contents are excluded from support reports. Reports list device IDs, categories, connection state and battery values only.
- No settings writes, no input observation and no capability escalation exist in v1. A device that needs those features requires a built-in codec and a reviewed pull request.

## Troubleshooting

| Symptom | Check |
| --- | --- |
| The descriptor is not listed | It must be a top-level `.json` file in the devices folder, valid JSON, and pass the rules above. See **Device support** and the Diagnostics timeline for the reason code. |
| The device never appears | Vendor/product IDs, usage page/usage, report ID and payload sizes must match the HID interface exactly. A shadowed or ambiguous match is logged in Diagnostics. |
| Battery stays unknown | `prefix`, byte indices, masks, shifts and `chargingValues` must describe the actual reply. `plugin-read-failed` means no valid reply arrived within 1000 ms. |
| The device was declined | **Settings → Device access → Add**. |
| A change is not visible | Restart the application; descriptors load at startup. |

## Contribute a device

Two paths:

1. **Read-only descriptor** — add the JSON to the issue or a pull request, with the device name and IDs. No code executes, so it is reviewable as data.
2. **Built-in profile** — a new category with settings or input support needs a compiled codec, a config in `devices/`, tests, documentation and stated verification limits. Follow the device checklist in the pull request template.

Run the validator before opening a pull request:

```powershell
.\verify.ps1 -ValidateConfigs
```

```bash
bash verify-linux.sh --validate-configs
```

The same gate runs in CI for every pull request.