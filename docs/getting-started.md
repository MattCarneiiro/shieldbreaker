# Get started

This guide takes you from nothing to your first action: you tap a button on the tablet and the PC answers.

ShieldBreaker has two parts. The **Host** runs on your Windows PC, behind an icon near the clock. The **app** runs on your SHIELD Tablet K1. In these docs, the **PC owner** is the person who uses the Host, and the **paired tablet** is the one tablet that the PC trusts.

You can install the [release package](#install-the-release) or [build from source](#build-from-source). After that, the steps are the same.

## What you need

- A Windows 11 PC.
- A SHIELD Tablet K1. The app needs Android 7.0 or later.
- A USB cable that carries data, not only power.
- [Android Platform-Tools](https://developer.android.com/tools/releases/platform-tools), which contain `adb`.

## Install the release

1. Download `ShieldBreaker-0.1.0.zip` and `ShieldBreaker-0.1.0.zip.sha256` from the [releases page](https://github.com/MattCarneiiro/shieldbreaker/releases).
2. Open PowerShell in the download folder. Compare the two values, which must be the same:

```powershell
(Get-FileHash .\ShieldBreaker-0.1.0.zip).Hash; Get-Content .\ShieldBreaker-0.1.0.zip.sha256
```

3. Tell Windows that you trust this file. Otherwise it blocks the scripts inside:

```powershell
Unblock-File .\ShieldBreaker-0.1.0.zip
```

4. Extract it and go to its folder:

```powershell
Expand-Archive .\ShieldBreaker-0.1.0.zip .; cd ShieldBreaker-0.1.0
```

Run every other command in this guide from this folder. Add the folder where you extracted Platform-Tools to the path, and allow local scripts in this window:

```powershell
$env:Path += ';C:\path\to\platform-tools'
```

```powershell
Set-ExecutionPolicy -Scope Process -ExecutionPolicy RemoteSigned
```

[Prepare the tablet](#prepare-the-tablet), then install the app:

```powershell
adb -d install -r app\ShieldBreaker-0.1.0.apk
```

Go on with [Start the program](#start-the-program).

## Build from source

You also need:

- [Git](https://git-scm.com/download/win).
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
- A JDK, version 17.
- The Android SDK with Platform 35 and Build Tools 35.0.0. Android Studio can install them.

The first build downloads more files, so the PC needs an internet connection.

Open PowerShell and go to the folder where you want the project. Run these commands:

```powershell
git clone https://github.com/MattCarneiiro/shieldbreaker.git
```

```powershell
cd shieldbreaker
```

Run every other command in this guide from this folder, the project folder.

### Tell PowerShell where the tools are

These settings last until you close the PowerShell window. Set them again in a new window.

Point `JAVA_HOME` at your JDK 17 folder. Replace the example path:

```powershell
$env:JAVA_HOME = 'C:\path\to\jdk-17'
```

Point `ANDROID_HOME` at the Android SDK. This is the usual folder of an Android Studio install:

```powershell
$env:ANDROID_HOME = "$env:LOCALAPPDATA\Android\Sdk"
```

Add `adb` to the path. The pairing and start scripts use it.

```powershell
$env:Path += ";$env:ANDROID_HOME\platform-tools"
```

Windows may refuse to run the scripts of this project. If it does, allow local scripts in this window only:

```powershell
Set-ExecutionPolicy -Scope Process -ExecutionPolicy RemoteSigned
```

Programs that you start from this window get the same policy. That includes the Host and the PowerShell scripts that it runs for you.

### Build and install the app

[Prepare the tablet](#prepare-the-tablet) first. Then build the app:

```powershell
.\client\gradlew.bat -p client assembleDebug
```

Install it on the tablet:

```powershell
adb -d install -r client\app\build\outputs\apk\debug\app-debug.apk
```

Go on with [Start the program](#start-the-program).

## Prepare the tablet

1. On the tablet, open **Settings → About tablet** and tap **Build number** seven times.
2. Open **Settings → Developer options** and turn on **USB debugging**.
3. Connect the tablet to the PC with the cable.
4. Accept the **Allow USB debugging** question on the tablet.
5. On the PC, check that the tablet is listed as `device`:

```powershell
adb devices
```

Use USB debugging only with a PC that you trust. Connect only one Android device while you follow this guide.

## Start the program

Open `ShieldBreaker.Desktop.exe` in the `host` folder of the release. From source, run this instead:

```powershell
dotnet run --project host/ShieldBreaker.Desktop
```

A window opens, and an icon shows near the clock.

## Pair the tablet

Pairing gives the PC and the tablet each other's identity. You do it once.

1. On the tablet, open **ShieldBreaker**.
2. Tap **Settings**, then **Pair with the PC**, then **Prepare**. Wait for **Ready to pair**.
3. On the PC, choose **Settings** in the window. The **Tablet** tab opens.
4. Choose **Pair**. If it says that **adb.exe was not found**, choose **Choose adb.exe...** and select it in your Platform-Tools folder. Then try again.

The tab says **The tablet is paired.** If it says something else, see [Pairing is refused](troubleshooting.md#pairing-is-refused).

Without the program, the script `.\scripts\Pair-USB.ps1` does the same for the [console Host](#use-the-console-instead).

## Connect

Close the settings. Wait for **Ready for the tablet on the cable.** in the window. On the tablet:

1. Go back with Android Back.
2. Tap **Connect** at the top.
3. Leave the PC address empty and tap **Connect**.

The header shows **USB · Connected**.

## Run your first action

Every action starts blocked. On the tablet, open **Settings**. **PC counter +1**, below **Checks**, shows **Blocked on the PC**. To allow it, open **Settings → Permissions** on the PC and turn on the switch of **counter.increment**, in the group **Tests of the connection**. Wait a few seconds for the button to unlock. Then tap **PC counter +1** on the tablet.

The tablet shows **PC counter · 1** and **Added 1 on the PC**. The PC did the work and sent the new value back. That is the whole idea: you allow something on the PC, then you use it from the tablet.

## Every day

- Drag what you want to see [onto the tablet](deck.md) in the Windows program. The tablet shows only that.
- Turn on **Settings → This PC → Start with Windows**. The program then starts when you sign in.
- The app connects by itself each time it is on the screen. Tap **Settings → Disconnect** to stop that.
- Set up your projects, tasks and slots in [Settings](program.md#settings).
- What you allowed stays allowed until you turn its switch off or choose **Block all**.
- When you update, replace the Windows program first and the app after it. A new app can't stay connected to an older Host.
- **Close** only hides the window. To stop the Host, right-click the icon and choose **Exit**.

[The Windows program](program.md) explains the window, Wi-Fi and what the program remembers.

## Use the console instead

The Host also runs in a PowerShell window, where you type [commands](console.md). There, every permission ends when the Host exits. Exit the program first. Then run one of these:

```powershell
.\scripts\Start-UsbTest.ps1 -Authenticated
```

```powershell
.\scripts\Start-WifiTest.ps1
```

Wait for **Authenticated USB ready on 127.0.0.1:38471.** or **Authenticated Wi-Fi ready**, then tap **Connect** on the tablet. Wi-Fi needs the address that the script shows, under **Settings → PC address**. Type `host.exit` to stop.

## Next

- [Choose what the tablet shows](deck.md)
- [Let the tablet act on the PC](pc-actions.md)
- [Documentation index](README.md)
