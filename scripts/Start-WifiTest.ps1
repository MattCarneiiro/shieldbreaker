param(
    [string]$Address,
    [string]$HostExecutable
)

$ErrorActionPreference = 'Stop'
# Offer only addresses assigned to the PC. Do not discover other devices.
$available = @(
    Get-NetIPAddress -AddressFamily IPv4 -AddressState Preferred |
        Where-Object { !$_.SkipAsSource -and $_.IPAddress -match '^(10\.|192\.168\.|172\.(1[6-9]|2[0-9]|3[01])\.)' } |
        Select-Object -ExpandProperty IPAddress -Unique
)
if (!$Address -and $available.Count -eq 1) { $Address = $available[0] }
if (!$Address -or $Address -notin $available) {
    throw "Choose one local IPv4 address with -Address. Available addresses: $($available -join ', ')"
}
# A release package brings the Host ready to run. A source checkout builds it.
$packaged = Join-Path $PSScriptRoot '../host/ShieldBreaker.Host.exe'
if (!$HostExecutable -and (Test-Path -LiteralPath $packaged)) { $HostExecutable = $packaged }
if ($HostExecutable) {
    $HostExecutable = (Resolve-Path -LiteralPath $HostExecutable).Path
} else {
    $project = Join-Path $PSScriptRoot '../host/ShieldBreaker.Host'
    dotnet build $project -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Host build failed.' }
    $HostExecutable = Join-Path $project 'bin/Release/net10.0/ShieldBreaker.Host.exe'
}
Write-Host "Choose Connect > Wi-Fi, enter $Address and tap Connect or Verify once. Type host.exit here to stop."
& $HostExecutable --wifi $Address
if ($LASTEXITCODE -ne 0) { throw 'Wi-Fi verification unavailable. Check the pairing and local address.' }
