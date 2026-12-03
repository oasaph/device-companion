param(
    [Parameter(Mandatory=$true)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version
)
$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$packages = Join-Path $repo 'artifacts/packages'
New-Item -ItemType Directory -Force -Path $packages | Out-Null
Push-Location $repo
try {
    $tracked = @(& git ls-files --cached --others --exclude-standard)
    if ($LASTEXITCODE -ne 0) { throw 'Could not enumerate repository files for the source archive.' }
    $relative = @($tracked | Where-Object { $_ } | ForEach-Object { $_.Replace('/', [IO.Path]::DirectorySeparatorChar) })
    if (!($relative -contains 'LICENSE')) { throw 'The source file list is empty or missing LICENSE.' }
    $staging = Join-Path ([IO.Path]::GetTempPath()) ('device-companion-source-' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $staging | Out-Null
    try {
        foreach ($path in $relative) {
            $target = Join-Path $staging $path
            New-Item -ItemType Directory -Force -Path (Split-Path $target -Parent) | Out-Null
            Copy-Item -LiteralPath (Join-Path $repo $path) -Destination $target -Force
        }
        $archive = Join-Path $packages "DeviceCompanion-$Version-source.zip"
        if (Test-Path -LiteralPath $archive) { Remove-Item -LiteralPath $archive }
        Compress-Archive -Path (Join-Path $staging '*') -DestinationPath $archive -CompressionLevel Optimal
    } finally { Remove-Item -LiteralPath $staging -Recurse -Force }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        $names = @($zip.Entries | ForEach-Object { $_.FullName.Replace('\', '/') })
        foreach ($required in @('LICENSE','THIRD-PARTY-NOTICES.md','SOURCE.md','CONTRIBUTING.md','DCO','src/DeviceCompanion/DeviceCompanion.csproj')) {
            if (!($names -contains $required)) { throw "Source archive is missing $required" }
        }
    } finally { $zip.Dispose() }
    Write-Output $archive
} finally { Pop-Location }
