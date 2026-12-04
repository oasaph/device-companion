<!-- Title: type(scope): summary, e.g. fix(bluetooth): keep the input-only session alive -->
<!-- Describe the change and its verification. -->
## Summary

## Device support

<!-- Built-in device or config: list the config file and its codec. User descriptor: state that it is read-only and has no settings/input fields. -->

## Verification

<!-- Commands run, results observed, and anything still unverified. -->

## Checklist

- [ ] Every commit has a `Signed-off-by:` line (`git commit -s`); no commit was amended to drop it.
- [ ] First-party `.cs` files touched by this change start with the AGPL SPDX header.
- [ ] New or changed messages exist in both `en` and `pt-BR` localization resources.
- [ ] Dependency or asset changes keep `THIRD-PARTY-NOTICES.md` accurate.
- [ ] Documentation claims distinguish implemented, build-tested, runtime-tested and hardware-verified.
- [ ] `devices/*.json` passed `.\verify.ps1 -ValidateConfigs` (Windows) or `bash verify-linux.sh --validate-configs` (Linux).
- [ ] A `descriptor.v1` change declares no writes, no input observation and no executable code.
- [ ] A `builtin.*` config change has a matching compiled codec, tests and stated verification limits.
- [ ] `docs/device-plugins.md` or the user guide reflects any user-visible device behavior.
- [ ] No personal paths, serials or private descriptors are committed.
- [ ] I have read and agree to the [Code of Conduct](../CODE_OF_CONDUCT.md).
