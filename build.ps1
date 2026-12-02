param([ValidateSet('Debug', 'Release')][string]$Configuration = 'Release', [switch]$NoDeploy)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'tools\build\sdk.ps1')
$dotnet = Get-HrebosDotNet
Push-Location $PSScriptRoot
try {
    & $dotnet build HrebosCompanion.sln -p:HrebosPlatform=Windows --configuration $Configuration --nologo
    if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)." }
    if (!$NoDeploy) {
        $destination = Join-Path $PSScriptRoot 'bin'
        $running = Get-Process HrebosCompanion,OsirisCompanion -ErrorAction SilentlyContinue | Where-Object { $_.Path -in @((Join-Path $destination 'HrebosCompanion.exe'), (Join-Path $destination 'OsirisCompanion.exe')) }
        if ($running) { throw 'Build succeeded, but the deployed app is running. Choose tray Exit, then rerun build.ps1 to deploy; use -NoDeploy to build without replacing it.' }
        New-Item -ItemType Directory -Force -Path $destination | Out-Null
        foreach ($project in @('HrebosCompanion', 'BatteryCapture', 'OnlineCapture', 'PassiveCapture')) {
            $projectFile = if ($project -eq 'HrebosCompanion') { 'src\HrebosCompanion\HrebosCompanion.csproj' } else { "tools\capture\$project\$project.csproj" }
            $output = Join-Path $PSScriptRoot "artifacts\publish\$project"
            & $dotnet publish $projectFile -p:HrebosPlatform=Windows --configuration $Configuration --runtime win-x64 --self-contained true --output $output --nologo
            if ($LASTEXITCODE -ne 0) { throw "Publish failed for $project ($LASTEXITCODE)." }
            Copy-Item (Join-Path $output '*') -Destination $destination -Recurse -Force
        }
        # Retire only the old product binaries after every replacement has deployed.
        # Legacy user data remains untouched for migration and recovery.
        foreach ($obsolete in @('OsirisCompanion.exe', 'OsirisCompanion.dll', 'OsirisCompanion.deps.json', 'OsirisCompanion.runtimeconfig.json', 'OsirisCompanion.pdb')) {
            $oldPath = Join-Path $destination $obsolete
            if (Test-Path -LiteralPath $oldPath -PathType Leaf) { Remove-Item -LiteralPath $oldPath -Force }
        }
        Write-Output "Deployed $destination\HrebosCompanion.exe"
    }
} finally { Pop-Location }
