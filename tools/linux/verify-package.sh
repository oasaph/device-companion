#!/usr/bin/env bash
# Structural verification for the distribution installers: metadata, required paths,
# desktop entry, narrow device rules and byte-identical payloads.
set -euo pipefail
version="${1:-}"
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo 'Usage: verify-package.sh <major.minor.build>' >&2; exit 2; }
root="$(dirname "$(dirname "$(dirname "$(readlink -f "$0")")")")"
cd "$root"
deb="$root/artifacts/packages/DeviceCompanion-$version-linux-x64.deb"
rpm="$root/artifacts/packages/DeviceCompanion-$version-linux-x64.rpm"
[[ -f "$deb" && -f "$rpm" ]] || { echo 'Build the packages before verifying them.' >&2; exit 1; }
for tool in dpkg-deb rpm rpm2cpio cpio; do
  command -v "$tool" >/dev/null 2>&1 || { echo "Missing $tool; install dpkg, rpm and cpio." >&2; exit 1; }
done
work="$(mktemp -d "${TMPDIR:-/tmp}/device-companion-package-XXXXXX")"
trap 'rm -rf -- "$work"' EXIT
# Query package metadata without touching the host's RPM database.
rpmq() { rpm --dbpath "$work/rpmdb" -qp "$@"; }
install -d "$work/rpmdb"

check_field() {
  local actual="$1" expected="$2" label="$3"
  [[ "$actual" == "$expected" ]] || { echo "$label is '$actual', expected '$expected'." >&2; exit 1; }
  printf 'PASS: %s\n' "$label"
}

check_field "$(dpkg-deb --field "$deb" Package)" device-companion 'deb package name'
check_field "$(dpkg-deb --field "$deb" Version)" "$version" 'deb version'
check_field "$(dpkg-deb --field "$deb" Architecture)" amd64 'deb architecture'
dpkg-deb --field "$deb" Depends | grep -q 'libicu' || { echo 'deb is missing the ICU dependency.' >&2; exit 1; }
dpkg-deb --field "$deb" Depends | grep -q 'libudev1' || { echo 'deb is missing the libudev dependency.' >&2; exit 1; }
printf 'PASS: deb dependencies\n'
check_field "$(rpmq --qf '%{NAME}' "$rpm")" device-companion 'rpm package name'
check_field "$(rpmq --qf '%{VERSION}' "$rpm")" "$version" 'rpm version'
check_field "$(rpmq --qf '%{RELEASE}' "$rpm")" 1 'rpm release'
check_field "$(rpmq --qf '%{ARCH}' "$rpm")" x86_64 'rpm architecture'
rpmq --requires "$rpm" | grep -qx 'libicu' || { echo 'rpm is missing the ICU requirement.' >&2; exit 1; }
printf 'PASS: rpm dependencies\n'

install -d "$work/debroot" "$work/rpmroot"
dpkg-deb -x "$deb" "$work/debroot"
(cd "$work/rpmroot" && rpm2cpio "$rpm" | cpio -idm --quiet 2>/dev/null)
dpkg-deb --fsys-tarfile "$deb" | tar -t | sed 's|^\./||' | sort > "$work/deb.list"
rpmq -l "$rpm" | sed 's|^/||' | sort > "$work/rpm.list"

required=(
  'opt/device-companion/DeviceCompanion'
  'usr/bin/device-companion'
  'usr/share/applications/device-companion.desktop'
  'usr/share/icons/hicolor/scalable/apps/device-companion.svg'
  'usr/lib/udev/rules.d/70-device-companion.rules'
  'usr/share/doc/device-companion/LICENSE'
  'usr/share/doc/device-companion/THIRD-PARTY-NOTICES.md'
  'usr/share/doc/device-companion/SOURCE.md'
  'usr/share/doc/device-companion/copyright'
)
for path in "${required[@]}"; do
  grep -qxF "$path" "$work/deb.list" || { echo "deb is missing $path." >&2; exit 1; }
  grep -qxF "$path" "$work/rpm.list" || { echo "rpm is missing $path." >&2; exit 1; }
done
printf 'PASS: %d required paths in both packages\n' "${#required[@]}"

check_field "$(readlink "$work/debroot/usr/bin/device-companion")" /opt/device-companion/DeviceCompanion 'deb launcher symlink'
check_field "$(readlink "$work/rpmroot/usr/bin/device-companion")" /opt/device-companion/DeviceCompanion 'rpm launcher symlink'
grep -qx 'Exec=device-companion' "$work/debroot/usr/share/applications/device-companion.desktop" ||
  { echo 'deb desktop entry Exec is wrong.' >&2; exit 1; }
grep -qx 'X-DeviceCompanion-Owned=true' "$work/rpmroot/usr/share/applications/device-companion.desktop" ||
  { echo 'rpm desktop entry lost its ownership marker.' >&2; exit 1; }
sed 's/\r$//' packaging/linux/70-device-companion.rules | cmp -s - "$work/debroot/usr/lib/udev/rules.d/70-device-companion.rules" &&
  sed 's/\r$//' packaging/linux/70-device-companion.rules | cmp -s - "$work/rpmroot/usr/lib/udev/rules.d/70-device-companion.rules" ||
  { echo 'Device rules differ from the repository copy.' >&2; exit 1; }
printf 'PASS: launcher, desktop entry and device rules\n'

(cd "$work/debroot/opt/device-companion" && find . -type f -print0 | sort -z | xargs -0 sha256sum) > "$work/deb.app"
(cd "$work/rpmroot/opt/device-companion" && find . -type f -print0 | sort -z | xargs -0 sha256sum) > "$work/rpm.app"
cmp -s "$work/deb.app" "$work/rpm.app" || { echo 'deb and rpm payloads differ.' >&2; exit 1; }
printf 'PASS: %s identical app files in both payloads\n' "$(wc -l < "$work/deb.app")"
printf 'Verified %s and %s\n' "$deb" "$rpm"
