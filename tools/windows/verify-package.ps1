param(
    [Parameter(Mandatory=$true)][string]$Msi,
    [string]$PreviousMsi
)
$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$Msi = (Resolve-Path -LiteralPath $Msi).Path
if ($PreviousMsi) { $PreviousMsi = (Resolve-Path -LiteralPath $PreviousMsi).Path }
$target = Join-Path $env:LOCALAPPDATA 'Programs/DeviceCompanion'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'Device Companion/Device Companion.lnk'
if ((Test-Path -LiteralPath $target) -or (Test-Path -LiteralPath $shortcut)) {
    throw 'An installed app or shortcut already exists. Run this destructive installer smoke check in a clean test account.'
}
$logs = Join-Path $repo ('artifacts/installer-smoke/' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $logs -Force | Out-Null
$installer = New-Object -ComObject WindowsInstaller.Installer
function ProductCode([string]$path) {
    $db = $installer.OpenDatabase($path, 0)
    $view = $db.OpenView("SELECT ``Value`` FROM ``Property`` WHERE ``Property``='ProductCode'")
    try { [void]$view.Execute(); $record = $view.Fetch(); return ([Guid]$record.StringData(1)).ToString('B').ToUpperInvariant() }
    finally { [void]$view.Close(); [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($view); [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($db) }
}
function InstalledState([string]$code) {
    # Windows Installer caches product state in a long-lived client. Query in a fresh
    # process after each external msiexec transaction, not through the authoring COM object.
    $query = '$ProgressPreference="SilentlyContinue"; $i=New-Object -ComObject WindowsInstaller.Installer; $i.GetType().InvokeMember("ProductState",[Reflection.BindingFlags]::GetProperty,$null,$i,@("' + $code + '"))'
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($query))
    $state = & powershell.exe -NoProfile -EncodedCommand $encoded
    if ($LASTEXITCODE -ne 0) { throw 'Could not query installed MSI product state.' }
    if ([int]$state -eq -2) { throw "Invalid product code in state query: $code" }
    return [int]$state
}
function RunMsi([string]$operation, [string]$package, [string]$name, [int[]]$Allowed=@(0)) {
    $log = Join-Path $logs "$name.log"
    $process = Start-Process msiexec.exe -ArgumentList "$operation `"$package`" /qn /norestart /l*v `"$log`"" -PassThru -Wait
    if ($process.ExitCode -notin $Allowed) { throw "MSI $name failed: $($process.ExitCode). See $log" }
    Write-Output "PASS: $name (exit $($process.ExitCode))"
}
function VerifyPayload {
    $manifest = Get-Content -LiteralPath "$Msi.payload.json" -Raw | ConvertFrom-Json
    foreach ($entry in $manifest) {
        $path = Join-Path $target $entry.Path
        if (!(Test-Path -LiteralPath $path) -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $entry.SHA256) {
            throw "Installed payload mismatch: $($entry.Path)"
        }
    }
    # The AGPL text, third-party notices and source offer must be installed, not only referenced.
    foreach ($legal in @('LICENSE','THIRD-PARTY-NOTICES.md','SOURCE.md')) {
        if (!($manifest.Path -contains $legal) -or !(Test-Path -LiteralPath (Join-Path $target $legal))) {
            throw "Installed payload is missing $legal"
        }
    }
    $shell = New-Object -ComObject WScript.Shell
    try {
        $link = $shell.CreateShortcut($shortcut)
        if ($link.TargetPath -ne (Join-Path $target 'DeviceCompanion.exe')) { throw 'Start menu shortcut target mismatch.' }
    } finally { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell) }
    Write-Output "PASS: $($manifest.Count) installed file hashes, legal files and Start menu target"
}
$current = ProductCode $Msi
$previous = if ($PreviousMsi) { ProductCode $PreviousMsi } else { $null }
$installed = $null
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$startupBefore = (Get-ItemProperty -Path $runKey -Name DeviceCompanion -ErrorAction SilentlyContinue).DeviceCompanion
# This sentinel belongs to the smoke check, not to the app. Never replace user data.
$dataRoot = Join-Path $env:LOCALAPPDATA 'DeviceCompanion'
$dataExisted = Test-Path -LiteralPath $dataRoot
New-Item -ItemType Directory -Force -Path $dataRoot | Out-Null
$sentinel = Join-Path $dataRoot ('installer-smoke-' + [Guid]::NewGuid().ToString('N') + '.txt')
[IO.File]::WriteAllText($sentinel, 'Preserve user data during MSI lifecycle.')
try {
    if ($PreviousMsi) {
        $installed = $previous
        RunMsi '/i' $PreviousMsi 'install-previous'
    }
    $installed = $current
    RunMsi '/i' $Msi 'install-current'
    VerifyPayload
    if ($previous -and (InstalledState $previous) -ne -1) { throw 'Upgrade left old product registered.' }
    if ($PreviousMsi) {
        # The renamed product must remove the predecessor's folder and shortcut entirely.
        $legacyTarget = Join-Path $env:LOCALAPPDATA 'Programs/HrebosCompanion'
        $legacyShortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'Hrebos Companion/Hrebos Companion.lnk'
        if ((Test-Path -LiteralPath $legacyTarget) -or (Test-Path -LiteralPath $legacyShortcut)) {
            throw 'Upgrade left the predecessor install folder or shortcut behind.'
        }
    }
    if ($PreviousMsi) { RunMsi '/i' $PreviousMsi 'downgrade-blocked' @(1638,1603) }
    Remove-Item -LiteralPath (Join-Path $target 'DeviceCompanion.dll')
    RunMsi '/fa' $Msi 'repair-missing-file'
    VerifyPayload
    RunMsi '/x' $current 'uninstall'
    $installed = $null
    if ((Test-Path -LiteralPath $target) -or (Test-Path -LiteralPath $shortcut)) { throw 'Uninstall left installed files or shortcut.' }
    if (!(Test-Path -LiteralPath $sentinel)) { throw 'Uninstall removed user data.' }
    $startupAfter = (Get-ItemProperty -Path $runKey -Name DeviceCompanion -ErrorAction SilentlyContinue).DeviceCompanion
    if ($startupBefore -cne $startupAfter) { throw 'Installer changed app-managed startup.' }
    Write-Output "PASS: uninstall preserves user data and startup ownership. Logs: $logs"
} finally {
    if ($installed -and (InstalledState $installed) -eq 5) { RunMsi '/x' $installed 'cleanup' }
    if ($previous -and (InstalledState $previous) -eq 5) { RunMsi '/x' $previous 'cleanup-previous' }
    if (Test-Path -LiteralPath $sentinel) { Remove-Item -LiteralPath $sentinel }
    if (!$dataExisted -and !(Get-ChildItem -LiteralPath $dataRoot -Force)) { Remove-Item -LiteralPath $dataRoot }
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($installer)
}
