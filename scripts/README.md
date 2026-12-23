# Developer scripts

## Check a USB round trip

Use one USB-connected, authorized Android device running the [debug client](../client/README.md), Android Platform Tools with `adb` on the path and a Windows PC with the .NET 10 SDK. From the repository root, run

```powershell
.\scripts\Start-UsbTest.ps1
```

For a standalone [Host](../host/README.md), supply `-HostExecutable` pointing at ShieldBreaker.Host.exe. Use `-Adb` for an explicit path to adb.exe.

1. Wait for **USB test ready**. The script creates a temporary mapping using `adb -d reverse --no-rebind tcp:38471 tcp:38471`. It refuses to overwrite an existing mapping.
2. Tap **Test USB** in client 0.4.0. Confirm **Protocol v1 OK** on the device and **Protocol v1 hello acknowledged.** in the console. This confirms one [handshake](../contracts/README.md). The touch pads remain local.
3. To send the random installation ID, tap **Identify** twice. With a fresh Host, expect **Device 1** both times. The Host reports the first sighting and then a repeat. Other installations get different numbers during this run.
4. Enter `host.exit` in the console. The script removes its mapping on normal exit. Another tap should show **No USB reply**.

If interrupted, inspect `adb -d reverse --list`. Remove a leftover mapping from this test with `adb -d reverse --remove tcp:38471` only after verifying which device and mapping are in use. Do not remove unrelated mappings.

The script does not install apps or enable wireless debugging. The diagnostic has no authentication. Keep it on a trusted development PC with a trusted tablet.

[Project overview](../README.md)
