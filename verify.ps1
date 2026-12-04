param([switch]$LiveRead, [switch]$HardwareRoundtrip, [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release', [switch]$NoBuild, [switch]$Coverage, [switch]$ValidateConfigs, [string]$ResultsDirectory)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'tools\build\sdk.ps1')
$dotnet = Get-CompanionDotNet
if ($ValidateConfigs) {
    Push-Location $PSScriptRoot
    try {
        & $dotnet build tests/DeviceCompanionVerify/DeviceCompanionVerify.csproj -p:DevicePlatform=Windows --configuration $Configuration --nologo
        if ($LASTEXITCODE -ne 0) { throw "Device config validation build failed ($LASTEXITCODE)." }
    } finally { Pop-Location }
    $verifier = Join-Path $PSScriptRoot "artifacts\bin\Windows\DeviceCompanionVerify\$Configuration\net10.0-windows\win-x64\DeviceCompanionVerify.exe"
    & $verifier --validate-device-configs (Join-Path $PSScriptRoot 'devices')
    exit $LASTEXITCODE
}
if ($Coverage -and ($LiveRead -or $HardwareRoundtrip)) { throw 'Coverage runs are nonhardware only.' }
if (!$ResultsDirectory) { $ResultsDirectory = Join-Path $PSScriptRoot 'artifacts/test-results/Windows' }
$ResultsDirectory = [IO.Path]::GetFullPath($ResultsDirectory)
New-Item -ItemType Directory -Path $ResultsDirectory -Force | Out-Null
foreach ($name in @('results.json', 'results.junit.xml', 'coverage.cobertura.xml')) {
    $report = Join-Path $ResultsDirectory $name
    if (Test-Path -LiteralPath $report) { Remove-Item -LiteralPath $report }
}
if (!$NoBuild) {
    Push-Location $PSScriptRoot
    try {
        & $dotnet build tests/DeviceCompanionVerify/DeviceCompanionVerify.csproj -p:DevicePlatform=Windows --configuration $Configuration --nologo
        if ($LASTEXITCODE -ne 0) { throw "Verification build failed ($LASTEXITCODE)." }
    } finally { Pop-Location }
}
$arguments = @('--results', $ResultsDirectory)
if ($LiveRead) { $arguments += '--live-read' }
if ($HardwareRoundtrip) {
    $answer = Read-Host 'This temporarily changes the hardware DPI stage, then restores it if readback succeeds. Type APPLY to continue'
    if ($answer -cne 'APPLY') { throw 'Hardware test cancelled.' }
    $arguments += '--hardware-roundtrip'
}
$verifier = Join-Path $PSScriptRoot "artifacts\bin\Windows\DeviceCompanionVerify\$Configuration\net10.0-windows\win-x64\DeviceCompanionVerify.exe"
if ($Coverage) {
    Push-Location $PSScriptRoot
    try {
        & $dotnet tool restore
        if ($LASTEXITCODE -ne 0) { throw 'Coverage tool restore failed.' }
        & $dotnet tool run dotnet-coverage -- collect --settings tests/coverage.config --output-format cobertura --output (Join-Path $ResultsDirectory 'coverage.cobertura.xml') $verifier @arguments
        if ($LASTEXITCODE -ne 0) { throw "Coverage verification failed ($LASTEXITCODE)." }
    } finally { Pop-Location }
} else {
    & $verifier @arguments
    if ($LASTEXITCODE -ne 0) { throw "Verification failed ($LASTEXITCODE)." }
}
$results = Get-Content -Raw (Join-Path $ResultsDirectory 'results.json') | ConvertFrom-Json
if ($results.Total -le 0 -or $results.Failed -ne 0) { throw 'Verifier did not report a successful nonempty run.' }
