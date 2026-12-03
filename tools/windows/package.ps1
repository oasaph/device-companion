param(
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version = '1.0.0'
)
$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
. (Join-Path $repo 'tools/build/sdk.ps1')
$dotnet = Get-CompanionDotNet
$parts = $Version.Split('.')
if ([int]$parts[0] -gt 255 -or [int]$parts[1] -gt 255 -or [int]$parts[2] -gt 65535 -or
    (($parts | ForEach-Object { [int]$_ }) -join '.') -cne $Version) {
    throw 'Use canonical MSI major.minor.build: major/minor <=255, build <=65535, no leading zeros.'
}
if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) { throw 'Build the MSI on Windows.' }
$wixVersion = '5.0.2'
$toolRoot = Join-Path $repo "artifacts/tools/wix-$wixVersion"
$wix = Join-Path $toolRoot 'wix.exe'
$work = Join-Path $repo ('artifacts/installer/' + [Guid]::NewGuid().ToString('N'))
$publish = Join-Path $work 'publish'
$packages = Join-Path $repo 'artifacts/packages'
New-Item -ItemType Directory -Force -Path $work,$publish,$packages | Out-Null
Push-Location $repo
try {
    if (!(Test-Path -LiteralPath $wix)) {
        & $dotnet tool install wix --version $wixVersion --tool-path $toolRoot
        if ($LASTEXITCODE -ne 0) { throw 'Could not install the pinned WiX tool.' }
    }
    Push-Location $toolRoot
    try {
        $extension = Join-Path $toolRoot ".wix/extensions/WixToolset.UI.wixext/$wixVersion/wixext5/WixToolset.UI.wixext.dll"
        if (!(Test-Path -LiteralPath $extension)) {
            & $wix extension add "WixToolset.UI.wixext/$wixVersion"
            if ($LASTEXITCODE -ne 0) { throw 'Could not restore the pinned WiX UI extension.' }
        }
    } finally { Pop-Location }
    if (!(Test-Path -LiteralPath $extension)) { throw "WiX UI extension missing: $extension" }
    & $dotnet publish src/DeviceCompanion/DeviceCompanion.csproj -p:DevicePlatform=Windows -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=false -p:PublishTrimmed=false -p:DebugType=None -p:DebugSymbols=false -p:RestoreLockedMode=true "-p:Version=$Version" -o $publish --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Self-contained application publish failed.' }

    # AGPL and third-party notices ship as installed files; there is no click-through EULA.
    foreach ($legal in @('LICENSE','THIRD-PARTY-NOTICES.md','SOURCE.md')) {
        Copy-Item -LiteralPath (Join-Path $repo $legal) -Destination $publish -Force
    }

    # One file per component, HKCU key paths for per-user MSI repair. Hashes are path-based,
    # not content-based: component identity must remain stable across upgrades.
    function StableId([string]$text) {
        $sha = [Security.Cryptography.SHA256]::Create()
        try { return ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($text))).Replace('-', '').Substring(0,32)) }
        finally { $sha.Dispose() }
    }
    function EscapeXml([string]$value) { return [Security.SecurityElement]::Escape($value) }
    $files = @(Get-ChildItem -LiteralPath $publish -Recurse -File | Where-Object Extension -ne '.pdb' | Sort-Object FullName)
    foreach ($required in @('DeviceCompanion.exe','DeviceCompanion.dll','DeviceCompanion.deps.json','DeviceCompanion.runtimeconfig.json','coreclr.dll','hostfxr.dll','Avalonia.Controls.dll','libSkiaSharp.dll','LICENSE','THIRD-PARTY-NOTICES.md','SOURCE.md')) {
        if (!(Test-Path -LiteralPath (Join-Path $publish $required))) { throw "Incomplete payload: $required" }
    }
    $xml = [Text.StringBuilder]::new()
    [void]$xml.AppendLine('<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs"><Fragment>')
    $directories = @{ '' = 'INSTALLFOLDER' }
    foreach ($dir in @(Get-ChildItem -LiteralPath $publish -Directory -Recurse | Sort-Object FullName)) {
        $relative = $dir.FullName.Substring($publish.Length + 1)
        $parent = [IO.Path]::GetDirectoryName($relative)
        $id = 'D' + (StableId $relative.ToLowerInvariant())
        $directories[$relative] = $id
        [void]$xml.AppendLine(('<DirectoryRef Id="{0}"><Directory Id="{1}" Name="{2}" /></DirectoryRef>' -f $directories[$parent],$id,(EscapeXml $dir.Name)))
    }
    [void]$xml.AppendLine('<ComponentGroup Id="AppPayload">')
    $manifest = @()
    foreach ($file in $files) {
        $relative = $file.FullName.Substring($publish.Length + 1)
        $id = StableId $relative.ToLowerInvariant()
        $directory = $directories[[IO.Path]::GetDirectoryName($relative)]
        $componentGuid = ([Guid]::new((StableId ("DeviceCompanion:win-x64:file:" + $relative.ToLowerInvariant())))).ToString('B')
        [void]$xml.AppendLine(('<Component Id="C{0}" Guid="{3}" Directory="{1}"><File Id="F{0}" Source="{2}" /><RegistryValue Root="HKCU" Key="Software\DeviceCompanion\Installer\Files" Name="{0}" Type="integer" Value="1" KeyPath="yes" /></Component>' -f $id,$directory,(EscapeXml $file.FullName),$componentGuid))
        $manifest += [pscustomobject]@{ Path=$relative; Bytes=$file.Length; SHA256=(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash }
    }
    [void]$xml.AppendLine('<Component Id="PayloadDirectories" Guid="*" Directory="INSTALLFOLDER"><RegistryValue Root="HKCU" Key="Software\DeviceCompanion\Installer" Name="Directories" Type="integer" Value="1" KeyPath="yes" />')
    foreach ($id in @('ProgramsFolder') + @($directories.Values | Sort-Object)) {
        [void]$xml.AppendLine(('<RemoveFolder Id="Remove{0}" Directory="{0}" On="uninstall" />' -f $id))
    }
    [void]$xml.AppendLine('</Component></ComponentGroup></Fragment></Wix>')
    $payload = Join-Path $work 'Payload.wxs'
    [IO.File]::WriteAllText($payload, $xml.ToString(), [Text.UTF8Encoding]::new($false))
    # Rebuilding one version is maintenance, not a second installed product. Release changes
    # must bump one of the three MSI version fields; the upgrade family GUID never changes.
    $productCode = ([Guid]::new((StableId "DeviceCompanion:win-x64:$Version"))).ToString('B')
    $msi = Join-Path $packages "DeviceCompanion-$Version-win-x64.msi"
    & $wix build (Join-Path $repo 'packaging/windows/Package.wxs') $payload -arch x64 -ext $extension -culture en-US `
        -d "Version=$Version" -d "ProductCode=$productCode" -d "RepoRoot=$repo" -intermediatefolder (Join-Path $work 'wix') -pdbtype none -o $msi
    if ($LASTEXITCODE -ne 0) { throw 'WiX MSI build/validation failed.' }
    $manifest | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath "$msi.payload.json" -Encoding UTF8
    (Get-FileHash -LiteralPath $msi -Algorithm SHA256).Hash + '  ' + [IO.Path]::GetFileName($msi) | Set-Content -LiteralPath "$msi.sha256" -Encoding ASCII
    Write-Output "Created $msi ($((Get-Item -LiteralPath $msi).Length) bytes; $($files.Count) payload files)."
    $source = & (Join-Path $repo 'tools/package/source-archive.ps1') -Version $Version
    Write-Output "Created $source"
    Write-Output 'Unsigned per-user MSI. Exit Device Companion before install/upgrade/remove. No startup or hardware settings are changed.'
} finally { Pop-Location }
