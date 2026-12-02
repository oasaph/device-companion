#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$(readlink -f "$0")")"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_GENERATE_ASPNET_CERTIFICATE=false
dotnet="${HREBOS_DOTNET:-dotnet}"
# Resolving within this directory enforces global.json's SDK and roll-forward policy.
"$dotnet" --version
"$dotnet" build tests/HrebosVerify/HrebosVerify.csproj -p:HrebosPlatform=Linux -c Release --nologo
"$dotnet" publish src/HrebosCompanion/HrebosCompanion.csproj -p:HrebosPlatform=Linux -c Release -r linux-x64 --self-contained true -p:PublishTrimmed=false -p:PublishSingleFile=false -o artifacts/publish/linux-x64/HrebosCompanion --nologo
printf '%s\n' 'Published artifacts/publish/linux-x64/HrebosCompanion/HrebosCompanion'
