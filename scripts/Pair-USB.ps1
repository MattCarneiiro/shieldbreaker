param(
    [string]$Adb = 'adb',
    [string]$HostExecutable,
    [switch]$Dev
)

$ErrorActionPreference = 'Stop'
$package = 'io.github.mattcarneiiro.shieldbreaker'
if ($Dev) { $package += '.dev' }
$project = Join-Path $PSScriptRoot '../host/ShieldBreaker.Host'
# A release package brings the Host ready to run. A source checkout builds it.
$packaged = Join-Path $PSScriptRoot '../host/ShieldBreaker.Host.exe'
if (!$HostExecutable -and (Test-Path -LiteralPath $packaged)) { $HostExecutable = $packaged }
if ($HostExecutable) {
    $HostExecutable = (Resolve-Path -LiteralPath $HostExecutable).Path
} else {
    dotnet build $project -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Host build failed.' }
    $HostExecutable = Join-Path $project 'bin/Release/net10.0/ShieldBreaker.Host.exe'
}

# A single trusted, authorized USB debug connection is the enrollment channel.
$clientPin = & $Adb -d shell "run-as $package cat no_backup/sb-client.pin"
if ($LASTEXITCODE -ne 0 -or $clientPin -isnot [string] -or $clientPin -cnotmatch '^[A-F0-9]{64}$') {
    throw 'Connect one trusted tablet and select Pair USB > Prepare in the app.'
}
$saved = & $Adb -d shell "run-as $package sh -c 'if test -e no_backup/sb-host.pin; then cat no_backup/sb-host.pin; else echo EMPTY; fi'"
if ($LASTEXITCODE -ne 0 -or $saved -isnot [string] -or $saved -cnotmatch '^(EMPTY|[A-F0-9]{64})$') {
    throw 'Cannot inspect the saved Host pin.'
}
if ($saved -cne 'EMPTY' -and !(Test-Path (Join-Path $env:LOCALAPPDATA 'ShieldBreaker/USB/pairing.json'))) {
    throw 'The tablet already has a Host. Verify or forget the old pairing first.'
}
$hostPin = $clientPin | & $HostExecutable --pair
if ($LASTEXITCODE -ne 0 -or $hostPin -isnot [string] -or $hostPin -cnotmatch '^[A-F0-9]{64}$') {
    throw 'Enrollment refused. Close the active Host and check the existing pairing.'
}
if ($saved -ceq 'EMPTY') {
    & $Adb -d shell "run-as $package sh -c 'umask 077; set -C; echo $hostPin > no_backup/sb-host.pin'"
    if ($LASTEXITCODE -ne 0) { throw 'Host pin write failed. Reconnect the same tablet and retry.' }
}
$actual = & $Adb -d shell "run-as $package cat no_backup/sb-host.pin"
if ($LASTEXITCODE -ne 0 -or $actual -isnot [string] -or $actual -cne $hostPin) {
    throw 'Host pin mismatch. Existing trust was not replaced.'
}
Write-Host 'Pins enrolled. Start the authenticated USB listener and tap Verify.'
