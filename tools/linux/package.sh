#!/usr/bin/env bash
set -euo pipefail
root="$(dirname "$(dirname "$(dirname "$(readlink -f "$0")")")")"
cd "$root"
app="$root/artifacts/publish/linux-x64/HrebosCompanion"
[[ -f "$app/HrebosCompanion" ]] || { echo 'Run build-linux.sh before packaging.' >&2; exit 1; }
mkdir -p artifacts/packages
stage="$(mktemp -d "$root/artifacts/packages/.stage-XXXXXX")"
trap 'rm -rf -- "$stage"' EXIT
mkdir "$stage/HrebosCompanion-linux-x64"
package="$stage/HrebosCompanion-linux-x64"
cp -a "$app" "$package/app"
chmod 0755 "$package/app/HrebosCompanion"
cp tools/linux/install-user.sh tools/linux/install-device-access.sh "$package/"
cp packaging/linux/70-hrebos-companion.rules packaging/linux/hrebos-companion.desktop packaging/linux/hrebos-companion.svg "$package/"
chmod 0755 "$package/install-user.sh" "$package/install-device-access.sh"
# Explicit archive modes also work on Windows-mounted filesystems without Unix mode bits.
archive="$stage/HrebosCompanion-linux-x64.tar"
tar --sort=name --owner=0 --group=0 --numeric-owner --mode='u+rw,go+r,a+X' --exclude='HrebosCompanion-linux-x64/app/HrebosCompanion' --exclude='HrebosCompanion-linux-x64/install-user.sh' --exclude='HrebosCompanion-linux-x64/install-device-access.sh' -cf "$archive" -C "$stage" HrebosCompanion-linux-x64
tar --owner=0 --group=0 --numeric-owner --mode=0755 -rf "$archive" -C "$stage" HrebosCompanion-linux-x64/app/HrebosCompanion HrebosCompanion-linux-x64/install-user.sh HrebosCompanion-linux-x64/install-device-access.sh
gzip -c "$archive" > artifacts/packages/HrebosCompanion-linux-x64.tar.gz
printf '%s\n' 'Created artifacts/packages/HrebosCompanion-linux-x64.tar.gz'
