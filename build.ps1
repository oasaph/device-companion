param([ValidateSet('Debug', 'Release')][string]$Configuration = 'Release', [switch]$NoDeploy)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'tools\build\sdk.ps1')
$dotnet = Get-CompanionDotNet
Push-Location $PSScriptRoot
try {
    & $dotnet build DeviceCompanion.sln -p:DevicePlatform=Windows --configuration $Configuration --nologo
    if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)." }
    if (!$NoDeploy) {
        $destination = Join-Path $PSScriptRoot 'bin'
        $deployed = @('DeviceCompanion', 'HrebosCompanion', 'OsirisCompanion') | ForEach-Object { Join-Path $destination ($_ + '.exe') }
        $running = Get-Process DeviceCompanion,HrebosCompanion,OsirisCompanion -ErrorAction SilentlyContinue | Where-Object { $_.Path -in $deployed }
        if ($running) { throw 'Build succeeded, but a deployed app generation is running. Choose tray Exit, then rerun build.ps1 to deploy; use -NoDeploy to build without replacing it.' }
        New-Item -ItemType Directory -Force -Path $destination | Out-Null
        foreach ($project in @('DeviceCompanion', 'BatteryCapture', 'OnlineCapture', 'PassiveCapture')) {
            $projectFile = if ($project -eq 'DeviceCompanion') { 'src\DeviceCompanion\DeviceCompanion.csproj' } else { "tools\capture\$project\$project.csproj" }
            $output = Join-Path $PSScriptRoot "artifacts\publish\$project"
            & $dotnet publish $projectFile -p:DevicePlatform=Windows --configuration $Configuration --runtime win-x64 --self-contained true --output $output --nologo
            if ($LASTEXITCODE -ne 0) { throw "Publish failed for $project ($LASTEXITCODE)." }
            Copy-Item (Join-Path $output '*') -Destination $destination -Recurse -Force
        }
        # Retire only superseded product binaries after every replacement has deployed.
        # Legacy user data remains untouched for migration and recovery.
        foreach ($generation in @('HrebosCompanion', 'OsirisCompanion')) {
            foreach ($extension in @('.exe', '.dll', '.deps.json', '.runtimeconfig.json', '.pdb')) {
                $oldPath = Join-Path $destination ($generation + $extension)
                if (Test-Path -LiteralPath $oldPath -PathType Leaf) { Remove-Item -LiteralPath $oldPath -Force }
            }
        }
        Write-Output "Deployed $destination\DeviceCompanion.exe"
    }
} finally { Pop-Location }
