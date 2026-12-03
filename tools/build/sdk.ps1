$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'

function Get-CompanionDotNet {
    $local = Join-Path $env:USERPROFILE '.dotnet\dotnet.exe'
    if (Test-Path $local) { $env:DOTNET_ROOT = Split-Path $local -Parent; return $local }
    $command = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }
    throw 'Install the .NET SDK version in global.json, either on PATH or in %USERPROFILE%\.dotnet.'
}
