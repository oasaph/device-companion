#!/usr/bin/env bash
set -euo pipefail
version="${1:-}"
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo 'Usage: package.sh <major.minor.build>' >&2; exit 2; }
root="$(dirname "$(dirname "$(dirname "$(readlink -f "$0")")")")"
cd "$root"
name="DeviceCompanion-$version-linux-x64"
app="$root/artifacts/publish/linux-x64/DeviceCompanion"
[[ -f "$app/DeviceCompanion" ]] || { echo 'Run build-linux.sh before packaging.' >&2; exit 1; }
mkdir -p artifacts/packages
stage="$(mktemp -d "$root/artifacts/packages/.stage-XXXXXX")"
trap 'rm -rf -- "$stage"' EXIT
package="$stage/$name"
mkdir -p "$package"
cp -a "$app" "$package/app"
chmod 0755 "$package/app/DeviceCompanion"
# The AGPL text, third-party notices and source offer install with the application.
cp LICENSE THIRD-PARTY-NOTICES.md SOURCE.md "$package/app/"
cp tools/linux/install-user.sh tools/linux/install-device-access.sh "$package/"
cp packaging/linux/70-device-companion.rules packaging/linux/device-companion.desktop packaging/linux/device-companion.svg "$package/"
chmod 0755 "$package/install-user.sh" "$package/install-device-access.sh"
# Explicit archive modes also work on Windows-mounted filesystems without Unix mode bits.
archive="$stage/$name.tar"
tar --force-local --sort=name --owner=0 --group=0 --numeric-owner --mode='u+rw,go+r,a+X' --exclude="$name/app/DeviceCompanion" --exclude="$name/install-user.sh" --exclude="$name/install-device-access.sh" -cf "$archive" -C "$stage" "$name"
tar --force-local --owner=0 --group=0 --numeric-owner --mode=0755 -rf "$archive" -C "$stage" "$name/app/DeviceCompanion" "$name/install-user.sh" "$name/install-device-access.sh"
gzip -c "$archive" > "artifacts/packages/DeviceCompanion-$version-linux-x64.tar.gz"
printf 'Created %s\n' "artifacts/packages/DeviceCompanion-$version-linux-x64.tar.gz"
bash tools/package/source-archive.sh "$version"
