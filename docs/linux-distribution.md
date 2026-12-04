# Linux distribution

[Documentation](README.md)

This page plans the Linux package-manager channels beyond the GitHub release. **None of it is
implemented.** Nothing here is a support claim: until a channel completes the checks in
[Verify a channel](#verify-a-channel), the release page remains the only distribution channel, and
Linux stays experimental in the [verification record](verification.md).

## What the release already ships

The `ubuntu-24.04` job in [`release.yml`](../.github/workflows/release.yml) publishes a
self-contained `linux-x64` app and packages it as `.tar.gz`, `.deb` and `.rpm`:
[`build-linux.sh`](../build-linux.sh) builds, [`tools/linux/package.sh`](../tools/linux/package.sh)
writes the user bundle and the corresponding-source archive,
[`tools/linux/package-native.sh`](../tools/linux/package-native.sh) writes the two installers and
[`tools/linux/verify-package.sh`](../tools/linux/verify-package.sh) checks metadata, required paths,
desktop entry, device rules and byte-identical payloads. The publish job writes `SHA256SUMS` over
every asset.

The installers put the app in `/opt/device-companion`, add the `/usr/bin/device-companion` symlink,
the desktop entry, the icon, the copyright file and
[`70-device-companion.rules`](../packaging/linux/70-device-companion.rules), which grants `uaccess`
only to interface 02 of the IF-603 and its receiver.

Known gaps, all recorded in [verification](verification.md): no package signature, no repository
metadata, no system-wide install and no pristine-distribution test. The `.deb` requires the X11,
EGL/GL, fontconfig and ICU libraries by name; the `.rpm` sets `AutoReqProv: no` and lists generic
distribution names instead of host sonames.

## Constraints that decide the order

- **Device access is a host rule, not an app capability.** The rule tags the hidraw and input nodes
  with `uaccess`; a Flatpak or Snap sandbox cannot install it. Any sandboxed channel must first show
  that the IF-603 control interface is reachable and writable inside the sandbox, or ship with an
  explicit access limitation.
- **Distribution archives and nixpkgs reject bundled runtimes.** The current artifacts are
  self-contained. Source-based channels must publish framework-dependent against the archive's
  `dotnet-runtime` for the pinned major, which means the archive must provide that runtime and SDK.
- **The SDK is pinned.** [`global.json`](../global.json) selects `10.0.404` with `latestPatch`, so a
  source build succeeds only where a 10.0.4xx SDK exists or is vendored.
- **Restore has no network.** Source builds must restore from vendored NuGet packages; there is no
  lock-file shortcut for a new runtime identifier.
- **The app id is currently a plain name.** Flathub requires a reverse-DNS application id, and the
  id propagates to the desktop file, icon lookup, window class and the autostart entry. Choose it
  before a channel ships, not after.
- **Repository channels own upgrades.** The app has no updater; a package-manager install must not
  fight a manually installed copy.

## Order

Each step adds one channel and reuses the work of the previous ones.

| Order | Channel | Why here |
| --- | --- | --- |
| 1 | AppImage | Reuses the self-contained publish; no policy review; documents the access limit |
| 2 | AUR (`-bin`) | Cheap, no review, users opt in explicitly |
| 3 | Application id and AppStream metainfo | Prerequisite for Flathub and software centers |
| 4 | nixpkgs | Source build without archive policy review; forces the unbundled build early |
| 5 | Flathub | Sandboxed; needs the id, metainfo and a proven device path |
| 6 | Ubuntu PPA | Source build for one distribution family, own signing key |
| 7 | Fedora COPR | Source build for the RPM family; checks the unbundling story |
| 8 | Distribution archives | Longest review; only after 4–7 prove the build |
| — | Snap | Deferred: no interface exposes `/dev/hidraw`; classic confinement needs store approval |

## 1. AppImage

1. Add `tools/linux/package-appimage.sh` that stages the existing
   `artifacts/publish/linux-x64/DeviceCompanion` directory with an `AppRun` that execs the app and
   sets `XDG_DATA_DIRS` to include the bundled `usr/share`, a `.desktop` file and the icon from
   [`packaging/linux`](../packaging/linux).
2. Build with `appimagetool`; write `DeviceCompanion-<version>-linux-x64.AppImage` next to the other
   assets and add it to the `release-linux` upload and to `SHA256SUMS`.
3. Verify with `--appimage-extract` that the app, entry and icon are present, then launch it on a
   pristine image with the device connected.
4. State the gap where users will meet it: an AppImage cannot install the udev rule, so device
   access still needs the administrator step from
   [`install-device-access.sh`](../tools/linux/install-device-access.sh). Link
   [getting started](getting-started.md#try-the-linux-build) from the download text.

## 2. AUR

1. Keep the template under `packaging/arch/PKGBUILD.in`; the AUR repository itself stays the
   published copy.
2. Use the `-bin` convention: download `DeviceCompanion-<version>-linux-x64.tar.gz`, verify
   `sha256sums`, install the app to `/opt/device-companion`, symlink `/usr/bin/device-companion`,
   and install the desktop entry, icon and rule from the bundle.
3. Map `depends` to Arch names: `libx11`, `libxext`, `libxrandr`, `libxi`, `libxcursor`, `libice`,
   `libsm`, `fontconfig`, `freetype2`, `libglvnd`, `icu`, `systemd-libs`.
4. Push the updated `PKGBUILD` and `.SRCINFO` per release, after the assets exist.

## 3. Application id and AppStream metainfo

1. Pick the id (for example `br.dev.asaph.DeviceCompanion`) and apply it once: desktop file name,
   icon name, autostart entry and the window class used for single-instance activation.
2. Add `packaging/linux/<id>.metainfo.xml` with summary, description, categories, screenshots and a
   `releases` entry; install it to `/usr/share/metainfo/` from
   [`package-native.sh`](../tools/linux/package-native.sh) and the user bundle.
3. Extend [`verify-package.sh`](../tools/linux/verify-package.sh) to validate the metainfo with
   `appstreamcli validate` and to keep the desktop file, icon and id consistent.
4. Treat the rename as a migration: an existing autostart entry and window-class match point at the
   old name, so document what a user must re-enable in **Preferences**.

## 4. nixpkgs

1. Add the package under `pkgs/by-name/de/device-companion/package.nix` using `buildDotnetModule`
   with the nixpkgs .NET 10 SDK attribute (confirm its name in the target revision) and
   `selfContainedBuild = false`.
2. Generate the NuGet dependency file with nixpkgs' `fetch-deps` helper and commit it next to the
   derivation; no network at build time.
3. Publish the app framework-dependent. Package the native libraries as `buildInputs`
   (`libx11`, `libxext`, `libxrandr`, `libxi`, `libxcursor`, `libice`, `libsm`, `fontconfig`,
   `freetype`, `libglvnd`, `icu`, `udev`) and wrap the binary, because Avalonia loads several of them
   through `dlopen` rather than the ELF dependency table.
4. Install the rule to `$out/lib/udev/rules.d/` and the desktop entry with `copyDesktopItems`; a
   NixOS user then adds the package to `services.udev.packages`, where `uaccess` works through
   logind ACLs.
5. Set `meta` (license, platforms, maintainers) and open the nixpkgs pull request. Document that
   other Nix installations must install the rule themselves.

## 5. Flathub

1. Create the `flathub/<id>` manifest against the current Freedesktop runtime and the .NET SDK
   extension for the pinned major.
2. Build from the git tag, not from the release archive, and vendor NuGet with
   `flatpak-dotnet-generator.py`; Flathub builds offline and reviews the manifest.
3. Finish arguments: Wayland and X11 sockets, `--share=ipc`, `--device=dri`, and `--device=all` for
   the hidraw control interface unless a narrower, verified option exists.
4. Prove device access inside the sandbox: read battery and settings, and perform one guarded write
   with the receiver or cable. Flathub cannot install the udev rule, so record whether `uaccess`
   matters at all inside the sandbox or the app needs a documented workaround.
5. Ship the metainfo and screenshots from step 3, submit the pull request and treat Flathub review
   as the gate.

## 6. Ubuntu PPA and 7. Fedora COPR

1. Add a Debian source tree (`debian/control`, `rules`, `changelog`, `copyright` from
   [`packaging/linux/device-companion.copyright`](../packaging/linux/device-companion.copyright))
   that builds from the source archive with `dotnet publish` and installs the same file layout as
   the current `.deb`.
2. For COPR, write a `.spec` that builds from source instead of repacking the publish tree, and
   require the distribution's `dotnet-runtime` package rather than bundling the runtime.
3. Confirm the real gate before promising a series: the archive must provide the pinned SDK (PPA) or
   the build must have network access and an approved SDK source (COPR). Record the answer in
   [verification](verification.md) for each series actually built.
4. Sign the artifacts and repository metadata with a GPG key whose public half is documented, and
   publish the key from the landing page.

## 8. Distribution archives

1. Debian and Ubuntu: open an ITP, prepare a DFSG source package, vendor NuGet, depend on the
   archive's `dotnet-runtime`, and find a sponsor. Keep the machine-readable `copyright` current.
2. Fedora and openSUSE: submit the review request with the same unbundled build; expect questions
   about the udev rule scope and the AGPL source offer.
3. Keep the rule exactly as scoped today; a rule that grants broader access will fail security
   review and weaken the product.
4. Update [verification](verification.md) only with environments actually installed and launched.

## Deferred: Snap

Snapd exposes USB devices but no interface for `/dev/hidraw`, and a classic-confinement snap needs
store approval and manual review. Revisit only after the Flatpak step proves how the control
interface behaves in a sandbox; do not ship a Snap that cannot configure the mouse.

## Shared prerequisites

Implement these once, before step 4:

- **Vendored restore.** A generated NuGet dependency set shared by nixpkgs, Flathub and the archive
  builds, with a documented regeneration command and a check that it covers the Linux runtime
  identifier.
- **Signing.** Package signatures and repository metadata signatures where a repository exists;
  `SHA256SUMS` remains the fallback for direct downloads.
- **Metainfo and id.** Step 3, applied to the release artifacts and both installers.
- **Release checklist.** Extend the release workflow rather than adding manual steps; every new asset
  enters `SHA256SUMS` and the `release-linux` upload.
- **Claim discipline.** [Getting started](getting-started.md), the root README and
  [verification](verification.md) name only channels that passed the checklist below.

## Verify a channel

A channel is documented as usable only after all of the following, on a pristine image of the target
distribution:

1. Install from the channel, without a local build or a copied folder.
2. Launch from the desktop entry and confirm the window class and icon resolve.
3. Connect the mouse over cable and receiver, and confirm readings, one guarded settings write and
   one live input observation without running the GUI as root.
4. Uninstall and confirm settings, history and backups survive, and that the rule and files are
   removed.
5. Record the environment, the package version and the result in [verification](verification.md).

## Out of scope

- No change to the Windows release flow.
- No new device protocol behavior, retry policy or settings-write path.
- No compatibility claim for a distribution that was not installed and launched.
- No auto-update service; package managers update packaged installs, and the manual update path stays
  documented for direct downloads.
