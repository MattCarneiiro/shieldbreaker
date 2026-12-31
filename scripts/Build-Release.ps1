<#
.SYNOPSIS
Builds the release package: the Windows program and the console Host with their own .NET runtime, the app and the
start scripts in one ZIP file.

.DESCRIPTION
The version comes from versionName in client/app/build.gradle. The script publishes nothing and writes only to the
artifacts folder. It needs a clean checkout, so that the package matches a commit. Use the PC that signed the earlier
packages, because Android updates an app only when the signing key is the same.

.PARAMETER Offline
Tells Gradle to use only what it already downloaded.

.PARAMETER AllowChanges
Builds from a checkout with changes, for a trial package.
#>
[CmdletBinding()]
param(
    [string]$DotnetRoot = $env:DOTNET_ROOT,
    [string]$JavaHome = $env:JAVA_HOME,
    [string]$AndroidHome = $env:ANDROID_HOME,
    [switch]$Offline,
    [switch]$AllowChanges
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dotnet = if ($DotnetRoot) { Join-Path $DotnetRoot 'dotnet.exe' } else { 'dotnet' }
$gradle = Get-Content -LiteralPath (Join-Path $root 'client/app/build.gradle') -Raw
if ($gradle -notmatch "versionName '(\d+\.\d+\.\d+)'") { throw 'No version was found in client/app/build.gradle.' }
$version = $Matches[1]

$changes = git -C $root status --porcelain
if ($LASTEXITCODE -ne 0) { throw 'Git could not read this checkout.' }
if ($changes -and !$AllowChanges) { throw 'Commit your changes first, or pass -AllowChanges for a trial package.' }

$name = "ShieldBreaker-$version"
$artifacts = Join-Path $root 'artifacts'
$package = Join-Path $artifacts $name
$zip = "$package.zip"
foreach ($old in $package, $zip, "$zip.sha256") {
    if (Test-Path -LiteralPath $old) { Remove-Item -LiteralPath $old -Recurse -Force }
}
foreach ($folder in 'host', 'app', 'scripts') {
    New-Item -ItemType Directory -Path (Join-Path $package $folder) -Force | Out-Null
}

# The program and the console Host go to the same folder. The console Host comes last, because publishing the
# program also copies files of the Host project that it references.
foreach ($project in 'ShieldBreaker.Desktop', 'ShieldBreaker.Host') {
    & $dotnet publish (Join-Path $root "host/$project") -c Release -r win-x64 --self-contained `
        -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=none "-p:Version=$version" --nologo -o (Join-Path $package 'host')
    if ($LASTEXITCODE -ne 0) { throw "The build of $project failed." }
}
# Left over from the reference. Each executable carries its own.
Remove-Item -LiteralPath (Join-Path $package 'host/ShieldBreaker.Host.runtimeconfig.json') -ErrorAction SilentlyContinue

$previous = @{ JAVA_HOME = $env:JAVA_HOME; ANDROID_HOME = $env:ANDROID_HOME }
if ($JavaHome) { $env:JAVA_HOME = $JavaHome }
if ($AndroidHome) { $env:ANDROID_HOME = $AndroidHome }
# Pairing reads the public key of the app with run-as, which Android allows only for a debug build.
$tasks = @('assembleDebug', '-q')
if ($Offline) { $tasks += '--offline' }
Push-Location -LiteralPath (Join-Path $root 'client')
try {
    & .\gradlew.bat @tasks
    if ($LASTEXITCODE -ne 0) { throw 'The app build failed.' }
}
finally {
    Pop-Location
    foreach ($key in $previous.Keys) { [Environment]::SetEnvironmentVariable($key, $previous[$key]) }
}
Copy-Item -LiteralPath (Join-Path $root 'client/app/build/outputs/apk/debug/app-debug.apk') `
    -Destination (Join-Path $package "app/$name.apk")

foreach ($script in 'Pair-USB.ps1', 'Start-UsbTest.ps1', 'Start-WifiTest.ps1') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $script) -Destination (Join-Path $package 'scripts')
}
foreach ($file in 'LICENSE', 'NOTICE') {
    Copy-Item -LiteralPath (Join-Path $root $file) -Destination (Join-Path $package "$file.txt")
}
Copy-Item -LiteralPath (Join-Path $root 'design/font/OFL.txt') -Destination (Join-Path $package 'FONT-LICENSE.txt')
@"
ShieldBreaker $version

Follow the guide to install, pair and connect:
https://github.com/MattCarneiiro/shieldbreaker/blob/v$version/docs/getting-started.md

What this version does and what it does not:
https://github.com/MattCarneiiro/shieldbreaker/blob/v$version/docs/release-$version.md
"@ | Set-Content -LiteralPath (Join-Path $package 'README.txt') -Encoding Ascii

Compress-Archive -LiteralPath $package -DestinationPath $zip
$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
"$hash  $name.zip" | Set-Content -LiteralPath "$zip.sha256" -Encoding Ascii
Write-Host "Package: $zip"
Write-Host "SHA-256: $hash"
