#!/usr/bin/env bash
set -euo pipefail
here="$(dirname "$(readlink -f "$0")")"
source="$here/70-hrebos-companion.rules"
[[ -f "$source" ]] || source="$here/../../packaging/linux/70-hrebos-companion.rules"
[[ $EUID == 0 ]] || { printf '%s\n' 'Run this installer with sudo; never run the companion as root.' >&2; exit 1; }
[[ -f "$source" ]] || { printf '%s\n' 'Device rules are missing.' >&2; exit 1; }
destination=/etc/udev/rules.d/70-hrebos-companion.rules
[[ ! -L "$destination" ]] || { printf '%s\n' 'Refusing to overwrite a rules symlink.' >&2; exit 1; }
if [[ -f "$destination" ]] && ! cmp -s "$source" "$destination"; then
  printf 'Existing different rules preserved at %s; review before replacing.\n' "$destination" >&2
  exit 1
fi
install -o root -g root -m 0644 "$source" "$destination"
udevadm control --reload-rules
printf '%s\n' 'Rules installed. Unplug/replug the supported device to apply access permissions.' 'WSL may lack a seat ACL grant; inspect the exact configuration node instead of granting broad device access.'
