#!/usr/bin/env bash
set -euo pipefail
here="$(dirname "$(readlink -f "$0")")"
[[ $EUID != 0 ]] || { echo 'Install for your normal desktop user, not root.' >&2; exit 1; }
[[ "$HOME" = /* && ! -L "$HOME" ]] || { echo 'A real absolute home directory is required.' >&2; exit 1; }
data="${XDG_DATA_HOME:-$HOME/.local/share}"
[[ "$data" = /* ]] || data="$HOME/.local/share"
destination="$HOME/.local/opt/DeviceCompanion"
launcher="$data/applications/device-companion.desktop"
icon="$data/icons/hicolor/scalable/apps/device-companion.svg"
marker="$destination/.device-install-manifest"
check_path() {
  local path="$1"
  while [[ "$path" != / && -n "$path" ]]; do
    [[ ! -L "$path" ]] || { printf 'Refusing symlink: %s\n' "$path" >&2; exit 1; }
    path="$(dirname "$path")"
  done
}
for path in "$destination" "$launcher" "$icon"; do check_path "$path"; done
case "${1:-install}" in
  uninstall)
    [[ -f "$marker" ]] || { echo 'No owned installation to remove.' >&2; exit 1; }
    while IFS= read -r file; do
      [[ "$file" != /* && "$file" != *..* && "$file" != *$'\n'* ]] || { echo 'Invalid install manifest.' >&2; exit 1; }
      check_path "$destination/$file"
    done < "$marker"
    while IFS= read -r file; do rm -f -- "$destination/$file"; done < "$marker"
    rm -f -- "$marker"
    if [[ -f "$launcher" ]] && grep -qx 'X-DeviceCompanion-Owned=true' "$launcher"; then rm -f -- "$launcher"; fi
    if [[ -f "$icon" && -f "$here/device-companion.svg" ]] && cmp -s "$icon" "$here/device-companion.svg"; then rm -f -- "$icon"; fi
    find "$destination" -depth -type d -empty -delete
    echo 'Application files removed. Settings, history, backups and autostart were preserved.'
    exit ;;
  install) ;;
  *) echo 'Usage: install-user.sh [install|uninstall]' >&2; exit 2 ;;
esac
[[ -x "$here/app/DeviceCompanion" ]] || { echo 'Published Linux application is missing.' >&2; exit 1; }
if [[ -d "$destination" && ! -f "$marker" ]]; then echo 'Existing unowned destination preserved.' >&2; exit 1; fi
if [[ -f "$launcher" ]] && ! grep -qx 'X-DeviceCompanion-Owned=true' "$launcher"; then echo 'Unowned desktop entry preserved.' >&2; exit 1; fi
if [[ -e "$icon" ]] && ! cmp -s "$icon" "$here/device-companion.svg"; then echo 'Different existing icon preserved.' >&2; exit 1; fi
mkdir -p "$destination" "$(dirname "$launcher")" "$(dirname "$icon")"
manifest="$(mktemp "$destination/.install-XXXXXX")"
trap 'rm -f -- "$manifest"' EXIT
while IFS= read -r -d '' source; do
  relative="${source#"$here/app/"}"
  [[ "$relative" != *$'\n'* && "$relative" != *..* ]] || { echo 'Unsafe package filename.' >&2; exit 1; }
  target="$destination/$relative"; check_path "$target"
  if [[ -e "$target" ]] && { [[ ! -f "$marker" ]] || ! grep -Fxq -- "$relative" "$marker"; }; then echo "Unowned file preserved: $target" >&2; exit 1; fi
  printf '%s\n' "$relative" >> "$manifest"
done < <(find "$here/app" -type f -print0)
# Retain old owned filenames in the manifest so uninstall remains complete after upgrades.
if [[ -f "$marker" ]]; then cat "$marker" >> "$manifest"; fi
sort -u "$manifest" -o "$manifest"; mv -f -- "$manifest" "$marker"
# Record ownership before copying so an interrupted first install can be retried.
while IFS= read -r -d '' source; do
  relative="${source#"$here/app/"}"
  target="$destination/$relative"; check_path "$target"
  mkdir -p "$(dirname "$target")"
  install -m 0644 "$source" "$target"
done < <(find "$here/app" -type f -print0)
chmod 0755 "$destination/DeviceCompanion"
exec_path="$destination/DeviceCompanion"
[[ "$exec_path" != *$'\n'* && "$exec_path" != *$'\r'* && "$exec_path" != *=* ]] || { echo 'Unsupported newline or equals sign in installation path.' >&2; exit 1; }
exec_path="${exec_path//\\/\\\\}"; exec_path="${exec_path//\"/\\\"}"; exec_path="${exec_path//\$/\\\$}"; exec_path="${exec_path//\`/\\\`}"; exec_path="${exec_path//%/%%}"
# Desktop Entry string escaping runs before Exec argument unquoting.
exec_path="${exec_path//\\/\\\\}"
temporary="$(mktemp "${launcher}.XXXXXX")"
while IFS= read -r line; do
  if [[ "$line" == Exec=* ]]; then printf 'Exec="%s"\n' "$exec_path"; else printf '%s\n' "$line"; fi
done < "$here/device-companion.desktop" > "$temporary"
chmod 0644 "$temporary"; mv -f -- "$temporary" "$launcher"
install -m 0644 "$here/device-companion.svg" "$icon"
printf 'Installed %s\nAutostart is not enabled. Device permissions require the separate administrator installer.\n' "$destination/DeviceCompanion"
