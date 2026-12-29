param(
    [string]$Adb = 'adb',
    [string]$HostExecutable,
    [switch]$Authenticated
)

$ErrorActionPreference = 'Stop'
$endpoint = 'tcp:38471'
$project = Join-Path $PSScriptRoot '../host/ShieldBreaker.Host'
# A release package brings the Host ready to run. A source checkout builds it.
$packaged = Join-Path $PSScriptRoot '../host/ShieldBreaker.Host.exe'
if (!$HostExecutable -and (Test-Path -LiteralPath $packaged)) { $HostExecutable = $packaged }

function Get-ShieldBreakerUsbMapping {
    $list = & $Adb -d reverse --list
    if ($LASTEXITCODE -ne 0) { throw 'Connect one authorized USB device.' }
    $list | Where-Object { $_ -match '(^|\s)tcp:38471\s+\S+\s*$' }
}

if ($HostExecutable) {
    $HostExecutable = (Resolve-Path -LiteralPath $HostExecutable).Path
} else {
    dotnet build $project -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Host build failed.' }
}

if (Get-ShieldBreakerUsbMapping) { throw 'Device port 38471 is already mapped.' }
& $Adb -d reverse --no-rebind $endpoint $endpoint
if ($LASTEXITCODE -ne 0) { throw 'Could not create the USB mapping.' }
try {
    $mode = if ($Authenticated) { '--auth' } else { '--usb' }
    if ($Authenticated) {
        Write-Host 'Choose Connect > USB > Connect for a session or tap Verify for one check. Type host.exit to finish.'
    } else {
        Write-Host 'Tap Test USB in ShieldBreaker when the host is ready. Type host.exit to finish.'
    }
    if ($HostExecutable) {
        & $HostExecutable $mode
    } else {
        dotnet run --no-build -c Release --project $project -- $mode
    }
    if ($LASTEXITCODE -ne 0) { throw 'The USB host stopped with an error.' }
} finally {
    $mapping = Get-ShieldBreakerUsbMapping
    if ($mapping -match '(^|\s)tcp:38471\s+tcp:38471\s*$') {
        & $Adb -d reverse --remove $endpoint
        if ($LASTEXITCODE -ne 0 -or (Get-ShieldBreakerUsbMapping)) {
            throw 'Check adb -d reverse --list before starting another test.'
        }
    }
}
