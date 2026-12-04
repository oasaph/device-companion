# Built-in device configs

`if603.json` and `g535.json` are the reviewed, embedded profiles for the two built-in devices. They are the source of truth for identity, category, capabilities, matching rules and UI ranges, and they ship inside the application binary (`DeviceCompanion.Devices.*` resources).

- The built-in configs are **not** read from the user data directory and cannot be overridden. A user descriptor that reuses a built-in ID is rejected.
- The protocol implementation stays compiled: `builtin.if603` selects the IF-603 codec, `builtin.g535` selects the G535 HID++ codec. The JSON never carries protocol bytes.
- Changing a built-in match, capability or range requires the matching codec, tests and verification limits to change in the same pull request.
- User descriptors do not belong here. They are read-only `descriptor.v1` files placed in the Device Companion data directory (`devices/`); see [docs/device-plugins.md](../docs/device-plugins.md).

Validate both files before opening a pull request:

```powershell
.\verify.ps1 -ValidateConfigs
```

```bash
bash verify-linux.sh --validate-configs
```

The validator is the same `DeviceConfigLoader.Parse` used at application startup, so a config that passes here cannot be rejected at runtime for schema reasons. Pull requests that touch this directory must also satisfy the device checklist in [`.github/pull_request_template.md`](../.github/pull_request_template.md).