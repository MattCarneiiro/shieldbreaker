# Developer scripts

## Pair and verify over USB

Use one trusted Windows PC and one USB-connected tablet with debugging already authorized. Use client 0.5.2, Android Platform Tools and .NET 10. Both scripts accept `-Adb` and `-HostExecutable` for explicit paths. The debug-only enrollment channel uses Android `run-as` for the ShieldBreaker package. Keep unrelated devices disconnected during setup.

1. Open **Pair USB** on the tablet and tap **Prepare**. Wait for **Ready to pair**.
2. From the repository root, run the first command once to exchange public certificate fingerprints. Run the second command whenever you want to verify the pairing.

```powershell
.\scripts\Pair-USB.ps1
.\scripts\Start-UsbTest.ps1 -Authenticated
```

3. Wait for **Authenticated USB ready**. Tap **Verify**. The tablet should show **Verified** and the Host should print **Paired USB peer authenticated.** This is one round trip. It grants no control over Windows.
4. Enter `host.exit` to remove the temporary mapping. The pairing remains available next time.

If setup was interrupted, reconnect the same tablet and repeat the enrollment command. A different saved peer is refused. To replace a pairing, stop the Host, run `dotnet run --project host/ShieldBreaker.Host -- --forget` on Windows and confirm **Pair USB → Forget** on Android. This deletes each local pairing key. Prepare and pair again on the intended devices.

## Verify over Wi-Fi

Complete USB pairing once, exit the USB Host and connect the tablet to a trusted Wi-Fi network that can reach the PC. The PC can use Ethernet. From the repository root, run

```powershell
.\scripts\Start-WifiTest.ps1
```

If the PC has multiple private addresses, pass the intended one with `-Address`. Use `-HostExecutable` for a standalone Host. Wait for **Authenticated Wi-Fi ready**, tap **Wi-Fi** on the tablet, enter the displayed PC address and tap **Verify**. Expect **Wi-Fi verified** and one **Paired Wi-Fi peer authenticated.** message. Type `host.exit` to stop listening.

The Wi-Fi check uses TCP 38472. It requires neither ADB nor a USB cable after enrollment. The launcher leaves firewall rules unchanged. If verification fails, check the selected network, routing, client isolation, the Windows inbound policy and the existing pairing. The app does not retry automatically.

## Check an unauthenticated USB round trip

Use one USB-connected, authorized Android device running the [debug client](../client/README.md), Android Platform Tools with `adb` on the path and a Windows PC with the .NET 10 SDK. From the repository root, run

```powershell
.\scripts\Start-UsbTest.ps1
```

For a standalone [Host](../host/README.md), supply `-HostExecutable` pointing at ShieldBreaker.Host.exe. Use `-Adb` for an explicit path to adb.exe.

1. Wait for **USB test ready**. The script creates a temporary mapping using `adb -d reverse --no-rebind tcp:38471 tcp:38471`. It refuses to overwrite an existing mapping.
2. Tap **Test USB** in client 0.5.2. Confirm **Protocol v1 OK** on the device and **Protocol v1 hello acknowledged.** in the console. This confirms one [handshake](../contracts/README.md). The touch pads remain local.
3. To send the random installation ID, tap **Identify** twice. With a fresh Host, expect **Device 1** both times. The Host reports the first sighting and then a repeat. Other installations get different numbers during this run.
4. Enter `host.exit` in the console. The script removes its mapping on normal exit. Another tap should show **No USB reply**.

If interrupted, inspect `adb -d reverse --list`. Remove a leftover mapping from this test with `adb -d reverse --remove tcp:38471` only after verifying which device and mapping are in use. Do not remove unrelated mappings.

The script does not install apps or enable wireless debugging. The diagnostic has no authentication. Keep it on a trusted development PC with a trusted tablet.

[Project overview](../README.md)
