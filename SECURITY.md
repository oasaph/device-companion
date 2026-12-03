# Security policy

Device Companion runs on your computer and talks only to a locally attached mouse. It has no
account, no server component and no telemetry endpoint. This page covers the app, the MSI
installer and the packaged files those installers place on disk.

## Supported versions

**0.2.x** receives security fixes. Releases older than 0.2.0 are not maintained: upgrade to the
current [release](https://github.com/oasaph/device-companion/releases/latest) before reporting.

## Report a vulnerability

Use GitHub private vulnerability reporting:
[open a private advisory](https://github.com/oasaph/device-companion/security/advisories/new).

Do not open a public issue, and do not send email: the project has no security mailbox. A private
advisory keeps the report, the discussion and any fix private until an advisory is published.

## In scope

- The application and its device handling on the Windows build.
- The MSI installer, the Linux `.deb`, `.rpm` and `.tar.gz` packages, and the files they install.
- The settings-write path: a write reported as verified when readback did not match, a write that
  changes the mouse without confirmation, or a backup that cannot be restored.

## Out of scope

- The IF-603 firmware and the behavior of the physical mouse, including a device damaged by vendor
  or third-party software.
- Hrebos software and drivers. Report those to the manufacturer.
- Vulnerabilities in Avalonia, SkiaSharp, .NET or another upstream component: report them upstream
  first. If the bundled version here is affected and needs a pin or an upgrade, open an issue as
  well; [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) lists what ships.

## Settings writes

Settings writes are experimental and can change state stored on the mouse. A report that a write
damaged or bricked a device needs device evidence: the transport used, the firmware version, the
values written and the readback the app reported. Without that, the change can only be recorded as
an unverified report, because this project cannot reproduce a firmware failure from a description
alone.
