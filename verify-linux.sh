#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$(readlink -f "$0")")"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_GENERATE_ASPNET_CERTIFICATE=false
dotnet="${DEVICE_DOTNET:-dotnet}"
args=()
coverage=false
hardware=false
validate_configs=false
results="$PWD/artifacts/test-results/Linux"
while (($#)); do
  arg="$1"; shift
  case "$arg" in
    --coverage) coverage=true ;;
    --validate-configs) validate_configs=true ;;
    --results)
      (($#)) && [[ "$1" != --* ]] || { echo '--results needs a directory.' >&2; exit 2; }
      results="$(realpath -m -- "$1")"; shift ;;
    --live-read) hardware=true; args+=("$arg") ;;
    --hardware-roundtrip)
      hardware=true
      printf '%s\n' 'This temporarily changes the hardware DPI stage, verifies it, then restores only after successful readback.'
      read -r -p 'Type APPLY to continue: ' answer
      [[ "$answer" == APPLY ]] || { printf '%s\n' 'Hardware test cancelled.' >&2; exit 1; }
      args+=("$arg") ;;
    *) printf 'Unknown argument: %s\n' "$arg" >&2; exit 2 ;;
  esac
done
if $coverage && $hardware; then echo 'Coverage runs are nonhardware only.' >&2; exit 2; fi
if $validate_configs; then
  "$dotnet" build tests/DeviceCompanionVerify/DeviceCompanionVerify.csproj -p:DevicePlatform=Linux -c Release --nologo
  verifier=artifacts/bin/Linux/DeviceCompanionVerify/Release/net10.0/linux-x64/DeviceCompanionVerify.dll
  exec "$dotnet" "$verifier" --validate-device-configs devices
fi
mkdir -p "$results"
rm -f -- "$results/results.json" "$results/results.junit.xml" "$results/coverage.cobertura.xml"
args+=(--results "$results")
"$dotnet" --version
"$dotnet" build tests/DeviceCompanionVerify/DeviceCompanionVerify.csproj -p:DevicePlatform=Linux -c Release --nologo
verifier=artifacts/bin/Linux/DeviceCompanionVerify/Release/net10.0/linux-x64/DeviceCompanionVerify.dll
if $coverage; then
  "$dotnet" tool restore
  "$dotnet" tool run dotnet-coverage -- collect --settings tests/coverage.config --output-format cobertura --output "$results/coverage.cobertura.xml" "$dotnet" "$verifier" "${args[@]}"
else
  "$dotnet" "$verifier" "${args[@]}"
fi
# The runner's exit status is authoritative; reports must also exist for CI consumers.
[[ -s "$results/results.json" && -s "$results/results.junit.xml" ]]
