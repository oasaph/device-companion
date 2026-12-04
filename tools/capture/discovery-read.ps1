#Requires -PSEdition Core
#Requires -Version 7.6
# Read-only YJX discovery. No arbitrary command argument and no configuration writes.
$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
if ([Environment]::Version.Major -lt 10) { throw 'Run with PowerShell on .NET 10 or later (pwsh), not Windows PowerShell.' }
[void][Reflection.Assembly]::LoadFrom((Join-Path $repositoryRoot 'bin\DeviceCompanion.dll'))
[DeviceCompanion.If603CaptureSession]::ConfigureCulture('system')
$device = $null
# Pause Live updates in Preferences before acquiring the exclusive receiver handle.
for ($i=0; $i -lt 12; $i++) {
    try { $device = New-Object DeviceCompanion.If603CaptureSession; break }
    catch { if ($i -eq 11) { throw }; Start-Sleep -Milliseconds 100 }
}
$rows = @()
try {
    if ($device.Transport -ne [DeviceCompanion.PointerTransport]::WirelessReceiver) { throw 'This discovery script is receiver-only. Disconnect the mouse cable and connect its receiver.' }
    $queries = @(
        @{Name='version'; Query=[DeviceCompanion.If603ReadQuery]::Firmware; Bytes=[byte[]](0x55,0x03); Source='Previously verified IF-603 read'},
        @{Name='settings'; Query=[DeviceCompanion.If603ReadQuery]::Settings; Bytes=[byte[]](0x55,0x0e); Source='Previously verified IF-603 read'},
        @{Name='battery'; Query=[DeviceCompanion.If603ReadQuery]::Battery; Bytes=[byte[]](0x55,0x30,0xa5,0x0b,0x2e,1,1,0,0,0); Source='Previously verified IF-603 read'},
        @{Name='identifier_04'; Query=[DeviceCompanion.If603ReadQuery]::Identifier; Bytes=[byte[]](0x55,0x04); Source='Claws README calls this serial (UTF-16LE); EWEADN calls it version'},
        @{Name='button_table_08'; Query=[DeviceCompanion.If603ReadQuery]::ButtonTable; Bytes=[byte[]](0x55,0x08,0xa5,0x0b,0x2c,0,0,0,0,0); Source='EWEADN read_keys; related protocol command, semantics not assumed for IF-603'}
    )
    foreach ($query in $queries) {
        $row = [ordered]@{name=$query.Name; request=([BitConverter]::ToString($query.Bytes).Replace('-',' ')); source=$query.Source; observed_utc=[DateTime]::UtcNow.ToString('o')}
        try {
            $reply = $device.Query($query.Query, 2000)
            $row.response_payload = [BitConverter]::ToString($reply).Replace('-',' ')
            $row.payload_length = $reply.Length
            $row.status = 'matched_reply'
        } catch {
            $row.status='error_or_timeout'
            $row.error=$_.Exception.GetBaseException().Message
        }
        $rows += [pscustomobject]$row
    }
} finally { if($device){$device.Dispose()} }
$output = [ordered]@{
    scope='Five explicit version/settings/battery/identifier/button-table queries; no configuration writes or command scanning'
    framing='Response payload includes AA marker at byte0; excludes Windows zero report-ID byte'
    queries=$rows
}
$path = Join-Path $repositoryRoot 'research\discovery-reads.json'
$output | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $path -Encoding UTF8
$rows | Select-Object name,status,response_payload,error | ConvertTo-Json -Depth 4
