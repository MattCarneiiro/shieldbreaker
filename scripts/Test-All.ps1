<#
.SYNOPSIS
Runs the Host tests, then the Android tests with lint and the Dev APK.

.DESCRIPTION
Uses the installed .NET 10 SDK, JDK 17 and Android SDK. Each location comes from its parameter or its environment
variable. The script installs nothing. It exits with 1 when a step fails.

.PARAMETER Offline
Tells Gradle to use only what it already downloaded.
#>
[CmdletBinding()]
param(
    [string]$DotnetRoot = $env:DOTNET_ROOT,
    [string]$JavaHome = $env:JAVA_HOME,
    [string]$AndroidHome = $env:ANDROID_HOME,
    [switch]$Offline
)

$root = Split-Path -Parent $PSScriptRoot

if ($DotnetRoot) { $dotnet = Join-Path $DotnetRoot 'dotnet.exe' }
else { $dotnet = (Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1).Source }
if (-not $dotnet -or -not (Test-Path -LiteralPath $dotnet)) {
    Write-Host 'Missing the .NET 10 SDK. Set DOTNET_ROOT or pass -DotnetRoot.'
    exit 1
}
if (-not $JavaHome -and -not (Get-Command java -ErrorAction SilentlyContinue)) {
    Write-Host 'Missing JDK 17. Set JAVA_HOME or pass -JavaHome.'
    exit 1
}
if (-not $AndroidHome -and -not (Test-Path -LiteralPath (Join-Path $root 'client\local.properties'))) {
    Write-Host 'Missing the Android SDK. Set ANDROID_HOME or pass -AndroidHome.'
    exit 1
}

$previous = @{ DOTNET_ROOT = $env:DOTNET_ROOT; JAVA_HOME = $env:JAVA_HOME; ANDROID_HOME = $env:ANDROID_HOME }
if ($DotnetRoot) { $env:DOTNET_ROOT = $DotnetRoot }
if ($JavaHome) { $env:JAVA_HOME = $JavaHome }
if ($AndroidHome) { $env:ANDROID_HOME = $AndroidHome }

$failed = $false
$summary = @()
$results = Join-Path ([IO.Path]::GetTempPath()) ('shieldbreaker-tests-' + [Guid]::NewGuid().ToString('N'))
try {
    Write-Host 'Running the Host tests.'
    & $dotnet test (Join-Path $root 'host\ShieldBreaker.slnx') -c Release --nologo --logger trx --results-directory $results
    $hostExit = $LASTEXITCODE
    $total = 0; $passed = 0; $bad = 0
    Get-ChildItem -LiteralPath $results -Filter *.trx -ErrorAction SilentlyContinue | ForEach-Object {
        $counters = ([xml](Get-Content -LiteralPath $_.FullName -Raw)).TestRun.ResultSummary.Counters
        $total += [int]$counters.total; $passed += [int]$counters.passed; $bad += [int]$counters.failed
    }
    $summary += "Host tests: $total total, $passed passed, $bad failed."
    if ($hostExit -ne 0 -or $total -eq 0) { $failed = $true; $summary += 'Host step failed.' }

    Write-Host 'Running the Android tests, lint and the Dev APK build.'
    $reports = Join-Path $root 'client\app\build\test-results\testDebugUnitTest'
    # Old results must not count when the build stops before the tests.
    if (Test-Path -LiteralPath $reports) { Remove-Item -LiteralPath $reports -Recurse -Force }
    $tasks = @('testDebugUnitTest', 'lintDebug', 'assembleDev', '--continue')
    if ($Offline) { $tasks += '--offline' }
    Push-Location -LiteralPath (Join-Path $root 'client')
    try {
        & .\gradlew.bat @tasks
        $androidExit = $LASTEXITCODE
    }
    finally { Pop-Location }
    $total = 0; $bad = 0; $skipped = 0
    Get-ChildItem -LiteralPath $reports -Filter *.xml -ErrorAction SilentlyContinue | ForEach-Object {
        $suite = ([xml](Get-Content -LiteralPath $_.FullName -Raw)).testsuite
        $total += [int]$suite.tests; $bad += [int]$suite.failures + [int]$suite.errors; $skipped += [int]$suite.skipped
    }
    $summary += "Android tests: $total total, $($total - $bad - $skipped) passed, $bad failed."
    if ($androidExit -ne 0 -or $total -eq 0) { $failed = $true; $summary += 'Android tests, lint or the Dev APK failed.' }
    else { $summary += 'Android lint and Dev APK: passed.' }
}
finally {
    if (Test-Path -LiteralPath $results) { Remove-Item -LiteralPath $results -Recurse -Force }
    foreach ($name in $previous.Keys) { [Environment]::SetEnvironmentVariable($name, $previous[$name]) }
}

Write-Host ''
$summary | ForEach-Object { Write-Host $_ }
if ($failed) {
    Write-Host 'FAILED'
    exit 1
}
Write-Host 'PASSED'
exit 0
