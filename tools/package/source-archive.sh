#!/usr/bin/env bash
# Corresponding-source archive for a binary release; requires a version argument.
set -euo pipefail
[[ $# -eq 1 && "$1" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo 'Usage: source-archive.sh <major.minor.build>' >&2; exit 2; }
version="$1"
root="$(dirname "$(dirname "$(dirname "$(readlink -f "$0")")")")"
cd "$root"
mkdir -p artifacts/packages
archive="artifacts/packages/DeviceCompanion-$version-source.tar.gz"
# Tracked and untracked-but-not-ignored files only: build outputs never enter the archive.
git ls-files --cached --others --exclude-standard -z | tar --force-local --null -T - -czf "$archive"
required=(LICENSE THIRD-PARTY-NOTICES.md SOURCE.md CONTRIBUTING.md DCO src/DeviceCompanion/DeviceCompanion.csproj)
listing="$(tar --force-local -tzf "$archive")"
for path in "${required[@]}"; do
  grep -qxF -- "$path" <<<"$listing" || { echo "Source archive is missing $path" >&2; exit 1; }
done
printf '%s\n' "$archive"
