param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [Parameter(Mandatory)][string]$Msi,
    [string]$Out = 'artifacts/winget',
    [string]$RepositoryUrl = 'https://github.com/oasaph/device-companion'
)
# Generates the three WinGet manifests for a released MSI from the templates in
# packaging/windows/winget, validates them with the local winget client and
# packs them for the submission workflow. No network access is required.
$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$installer = [IO.Path]::GetFullPath($Msi)
if (!(Test-Path -LiteralPath $installer)) { throw "Installer not found: $installer" }
$fileName = Split-Path -Leaf $installer
if ($fileName -cne "DeviceCompanion-$Version-win-x64.msi") {
    throw "Installer name '$fileName' does not match DeviceCompanion-$Version-win-x64.msi."
}
$sha256 = (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash
$url = "$RepositoryUrl/releases/download/v$Version/$fileName"
$templates = Join-Path $repo 'packaging/windows/winget'
$sources = @(Get-ChildItem -LiteralPath $templates -Filter '*.in')
if ($sources.Count -eq 0) { throw "No manifest templates in $templates." }
$target = Join-Path $repo (Join-Path $Out $Version)
New-Item -ItemType Directory -Force -Path $target | Out-Null
foreach ($source in $sources) {
    $text = Get-Content -LiteralPath $source.FullName -Raw
    $text = $text.Replace("`r`n", "`n")
    $text = $text.Replace('@VERSION@', $Version).Replace('@URL@', $url).Replace('@SHA256@', $sha256)
    if ($text -match '@(VERSION|URL|SHA256)@') { throw "Unreplaced placeholder in $($source.Name)." }
    $path = Join-Path $target ($source.Name -replace '\.in$', '')
    Set-Content -LiteralPath $path -Value $text -NoNewline -Encoding utf8NoBOM
}
$winget = Get-Command winget -CommandType Application -ErrorAction SilentlyContinue
if ($winget) {
    & $winget.Source validate --manifest $target
    if ($LASTEXITCODE -ne 0) { throw "winget validate --manifest failed for $target." }
} else {
    Write-Warning 'winget is not installed; skipped winget validate --manifest.'
}
$zip = Join-Path (Join-Path $repo $Out) "DeviceCompanion-$Version-winget-manifests.zip"
Compress-Archive -Path (Join-Path $target '*') -DestinationPath $zip -Force
"Manifests: $target"
"SHA-256:   $sha256"
"Archive:   $zip"
