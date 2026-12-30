# Developer scripts

## Build the release package

`Build-Release.ps1` makes `artifacts/ShieldBreaker-<version>.zip` with its SHA-256 file. The ZIP holds the Host with its own .NET runtime, the app and the pairing and start scripts. It needs the same tools as a build from source and a checkout without changes. It publishes nothing.

```powershell
.\scripts\Build-Release.ps1
```

The version is `versionName` in `client/app/build.gradle`. Raise `versionCode` for every package. The app is a debug build, because pairing over USB uses `run-as`. It is signed with the debug key of the PC that builds it, so build each package on the same PC and keep a private copy of that key.

## Pair and verify over USB

Use one trusted Windows PC and one USB-connected tablet with debugging already authorized. Use matching Host and client builds, Android Platform Tools and .NET 10. Both USB scripts accept `-Adb` and `-HostExecutable` for explicit paths. The debug-only enrollment channel uses Android `run-as` for the ShieldBreaker package. Keep unrelated devices disconnected during setup.

1. Open **Settings → Pair with the PC** on the tablet and tap **Prepare**. Wait for **Ready to pair**.
   For the side-by-side **ShieldBreaker Dev** installation, prepare in that app and pass `-Dev` to `Pair-USB.ps1`. This selects the Dev package's pairing records. The Host launcher is the same for both variants.
2. From the repository root, run the first command once to exchange public certificate fingerprints. Run the second command whenever you want to verify the pairing.

```powershell
.\scripts\Pair-USB.ps1
.\scripts\Start-UsbTest.ps1 -Authenticated
```

3. Wait for **Authenticated USB ready**. Tap **Verify**. The tablet should show **Verified** and the Host should print **Paired USB peer authenticated.** This is one round trip. It grants no control over Windows.
4. Enter `host.exit` to remove the temporary mapping. The pairing remains available next time.

If setup was interrupted, reconnect the same tablet and repeat the enrollment command. A different saved peer is refused. To replace a pairing, stop the Host, run `.\host\ShieldBreaker.Host.exe --forget` from the release, or `dotnet run --project host/ShieldBreaker.Host -- --forget` from source, on Windows and confirm **Settings → Pair with the PC → Forget** on Android. This deletes each local pairing key. Prepare and pair again on the intended devices.

## Verify over Wi-Fi

Complete USB pairing once, exit the USB Host and connect the tablet to a trusted Wi-Fi network that can reach the PC. The PC can use Ethernet. From the repository root, run

```powershell
.\scripts\Start-WifiTest.ps1
```

If the PC has multiple private addresses, pass the intended one with `-Address`. Use `-HostExecutable` for a standalone Host. Wait for **Authenticated Wi-Fi ready**, open **Settings → PC address** on the tablet, enter the displayed PC address and tap **Verify once**. Expect **Wi-Fi verified** and one **Paired Wi-Fi peer authenticated.** message. Type `host.exit` to stop listening.

The Wi-Fi check uses TCP 38472. It requires neither ADB nor a USB cable after enrollment. The launcher leaves firewall rules unchanged. If verification fails, check the selected network, routing, client isolation, the Windows inbound policy and the existing pairing.

## Compare connection states

Run either authenticated launcher. Type `host.connection` before connecting. The Host should be waiting on the selected transport. Run **Verify once** from the tablet. Check for the result below the header while the header remains **Disconnected** and the Host keeps waiting.

Start a session with **Connect**. The header should show the chosen transport and **Connected**. Type `host.connection` again to confirm the same transport. Tap **Disconnect**, wait for **Paired session closed.** and check that the Host returns to waiting.

## Check synchronized uptime

Use matching builds. After connecting, compare **Host uptime** on the tablet with `host.uptime` in the console. Wait through another five-second refresh. The tablet reports the most recent received sample, so the values can differ by several seconds. After the restart below, check that the old sample disappears during reconnection and the new Host starts with a fresh uptime. Disconnect and confirm that the sample clears.

## Check automatic reconnection

1. Start either authenticated launcher above. For Wi-Fi, enter the displayed address under **Settings → PC address**. Tap **Connect**. Wait for **Connected** and **Paired session opened.**
2. Type `host.exit`. Keep the tablet screen open until it shows **Reconnecting…**. Restart the same launcher with the same options. The USB launcher recreates its own reverse mapping.
3. Wait for **Connected** without tapping again. After repeated failures the app waits up to 30 seconds between attempts. Tap **Disconnect** and check for **Paired session closed.** Enter `host.exit` to finish.

## Check an unauthenticated USB round trip

Use one USB-connected, authorized Android device running the [debug client](../client/README.md), Android Platform Tools with `adb` on the path and a Windows PC with the .NET 10 SDK. From the repository root, run

```powershell
.\scripts\Start-UsbTest.ps1
```

For a standalone [Host](../host/README.md), supply `-HostExecutable` pointing at ShieldBreaker.Host.exe. Use `-Adb` for an explicit path to adb.exe.

1. Wait for **USB test ready**. The script creates a temporary mapping using `adb -d reverse --no-rebind tcp:38471 tcp:38471`. It refuses to overwrite an existing mapping.
2. Tap **Settings → Test USB**. Confirm **Protocol v1 OK** on the device and **Protocol v1 hello acknowledged.** in the console. This confirms one [handshake](../contracts/README.md). The touch pads remain local.
3. To send the random installation ID, tap **Identify** twice. With a fresh Host, expect **Device 1** both times. The Host reports the first sighting and then a repeat. Other installations get different numbers during this run.
4. Enter `host.exit` in the console. The script removes its mapping on normal exit. Another tap should show **No USB reply**.

If interrupted, inspect `adb -d reverse --list`. Remove a leftover mapping from this test with `adb -d reverse --remove tcp:38471` only after verifying which device and mapping are in use. Do not remove unrelated mappings.

The script does not install apps or enable wireless debugging. The diagnostic has no authentication. Keep it on a trusted development PC with a trusted tablet.

## Run all tests

From the repository root, run the Host tests, then the Android tests with lint and the Dev APK build.

```powershell
.\scripts\Test-All.ps1
```

The script needs the .NET 10 SDK, JDK 17 and the Android SDK. It reads `DOTNET_ROOT`, `JAVA_HOME` and `ANDROID_HOME`, or takes `-DotnetRoot`, `-JavaHome` and `-AndroidHome`. Pass `-Offline` to keep Gradle off the network. It prints the totals and exits with 1 when a step fails. It needs no tablet. See [what the tests cover](../tests/README.md).

[Project overview](../README.md)
