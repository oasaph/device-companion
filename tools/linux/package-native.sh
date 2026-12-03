#!/usr/bin/env bash
# Builds the distribution installers (.deb and .rpm) from the published Linux app.
# Requires dpkg-deb and rpmbuild; the payload is never rebuilt or downloaded here.
set -euo pipefail
version="${1:-}"
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo 'Usage: package-native.sh <major.minor.build>' >&2; exit 2; }
root="$(dirname "$(dirname "$(dirname "$(readlink -f "$0")")")")"
cd "$root"
app="artifacts/publish/linux-x64/DeviceCompanion"
[[ -x "$app/DeviceCompanion" ]] || { echo 'Run build-linux.sh before packaging.' >&2; exit 1; }
for tool in dpkg-deb rpmbuild; do
  command -v "$tool" >/dev/null 2>&1 || { echo "Missing $tool; install dpkg and rpm." >&2; exit 1; }
done
mkdir -p artifacts/packages
stage="$(mktemp -d "$root/artifacts/packages/.native-XXXXXX")"
trap 'rm -rf -- "$stage"' EXIT

# Shared filesystem tree for both package formats.
tree="$stage/tree"
doc="$tree/usr/share/doc/device-companion"
install -d "$tree/opt/device-companion" "$tree/usr/bin" "$tree/usr/share/applications" \
  "$tree/usr/share/icons/hicolor/scalable/apps" "$tree/usr/lib/udev/rules.d" "$doc"
cp -a "$app/." "$tree/opt/device-companion/"
# The AGPL text, third-party notices and source offer install with the application.
cp LICENSE THIRD-PARTY-NOTICES.md SOURCE.md "$tree/opt/device-companion/"
cp LICENSE THIRD-PARTY-NOTICES.md SOURCE.md "$doc/"
sed 's/\r$//' packaging/linux/device-companion.copyright > "$doc/copyright"
chmod 0755 "$tree/opt/device-companion/DeviceCompanion"
ln -s /opt/device-companion/DeviceCompanion "$tree/usr/bin/device-companion"
cp packaging/linux/device-companion.svg "$tree/usr/share/icons/hicolor/scalable/apps/"
sed 's/\r$//' packaging/linux/70-device-companion.rules > "$tree/usr/lib/udev/rules.d/70-device-companion.rules"
# The bundle rewrites Exec for the per-user install; system packages use the PATH symlink.
# Normalize line endings so a Windows checkout packages the same bytes as CI.
sed 's/\r$//' packaging/linux/device-companion.desktop |
  sed 's/^Exec=DeviceCompanion$/Exec=device-companion/' > "$tree/usr/share/applications/device-companion.desktop"
grep -qx 'Exec=device-companion' "$tree/usr/share/applications/device-companion.desktop" ||
  { echo 'Desktop entry Exec was not rewritten.' >&2; exit 1; }

# Debian package.
debroot="$stage/deb"
install -d "$debroot/DEBIAN"
cp -a "$tree/." "$debroot/"
installed_size="$(du -sk "$tree" | cut -f1)"
sed -e 's/\r$//' -e "s/@VERSION@/$version/" -e "s/@INSTALLED_SIZE@/$installed_size/" \
  packaging/linux/device-companion.deb-control.in > "$debroot/DEBIAN/control"
(cd "$debroot" && find . -type f ! -path './DEBIAN/*' -print0 | sort -z | xargs -0 -r md5sum |
  sed 's|  \./|  |') > "$debroot/DEBIAN/md5sums"
chmod 0644 "$debroot/DEBIAN/control" "$debroot/DEBIAN/md5sums"
dpkg-deb --root-owner-group -Zxz --build "$debroot" \
  "artifacts/packages/DeviceCompanion-$version-linux-x64.deb" >/dev/null

# RPM package built from the same tree.
rpmroot="$stage/rpm"
install -d "$rpmroot/SOURCES" "$rpmroot/SPECS"
cp -a "$tree" "$rpmroot/SOURCES/tree"
sed -e 's/\r$//' -e "s/@VERSION@/$version/" packaging/linux/device-companion.spec.in > "$rpmroot/SPECS/device-companion.spec"
rpmbuild --define "_topdir $rpmroot" -bb "$rpmroot/SPECS/device-companion.spec" >/dev/null
rpm_file="$(find "$rpmroot/RPMS" -type f -name '*.rpm' -print)"
[[ -n "$rpm_file" && "$(printf '%s\n' "$rpm_file" | wc -l)" -eq 1 ]] ||
  { echo 'rpmbuild did not produce exactly one package.' >&2; exit 1; }
cp "$rpm_file" "artifacts/packages/DeviceCompanion-$version-linux-x64.rpm"

printf 'Created %s\n' "artifacts/packages/DeviceCompanion-$version-linux-x64.deb" \
  "artifacts/packages/DeviceCompanion-$version-linux-x64.rpm"
