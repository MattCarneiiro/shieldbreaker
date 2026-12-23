# Android client

ShieldBreaker starts with a local touch test. Tap the four shapes in any order. A check mark identifies each pad that has responded. Repeating a tap does not increase the count. Rotate the tablet to keep testing the same set, or press **Reset** to start over.

The touch test stays local. Use **Test USB** separately with the [Windows test launcher](../scripts/README.md). **Protocol v1 OK** means the Host acknowledged this request. **No USB reply** means no valid response arrived. The label reports the last attempt and resets when the Activity stops.

**Identify** sends an [installation ID](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/InstallationIdentity.kt) to the local Host. A label such as **Device 1** identifies this installation during the current Host run. The app creates a random ID on first use and stores it privately outside backups. An update preserves it. Clearing app data or uninstalling removes it. **ID unavailable** means the app could not safely load or save the ID. The ordinary USB test never sends it.

Android requires the INTERNET permission for TCP. The [probe](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/UsbProbe.kt) connects only to 127.0.0.1 on port 38471. Each [request](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/ProbeRequest.kt) has a fresh ID. Gson checks the [v1 response](../contracts/README.md) in strict streaming mode. Use only a trusted development setup. Any process that receives the installation ID can copy it. Neither test authenticates a peer or sends pad commands.

## Pairing

**Pair USB → Prepare** creates a local signing key in Android Keystore. Complete [USB enrollment](../scripts/README.md) on Windows, then tap **Verify** with the authenticated listener running. [UsbPairing](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/UsbPairing.kt) checks the Host certificate against the enrolled fingerprint and supplies the client certificate. A successful response shows **Verified** for that attempt. **Not verified** covers missing credentials, a rejected peer, connection failure or a bad reply.

The app never switches a failed Verify attempt to plaintext. **Test USB** and **Identify** remain separate diagnostics. The random installation ID grants no access. Confirming **Forget** removes the local pairing key and stored pins. The installation ID is independent.

## Build

Use JDK 17, Android SDK Platform 35 and Build Tools 35.0.0. Set `JAVA_HOME` and `ANDROID_HOME` or open this directory in Android Studio. The wrapper selects Gradle 8.11.1. The first build downloads dependencies.

From the client directory on Windows, run

```powershell
.\gradlew.bat assembleDebug
.\gradlew.bat testDebugUnitTest lintDebug
```

On macOS or Linux use `./gradlew`. The debug APK is written to `app/build/outputs/apk/debug/app-debug.apk`. The app targets API 35 with a minimum of API 24 and uses platform Views and Kotlin. It has no native libraries.

## Code map

- [MainActivity](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/MainActivity.kt) tracks the set of pads tested and restores it after recreation. Closing and starting a fresh session clears the set.
- [PadButton](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/PadButton.kt) draws the pad, pressed state, focus outline and check mark. Each control exposes a button role and a text description.
- The [stacked layout](app/src/main/res/layout/test_panel.xml) and [wide layout](app/src/main/res/layout-w840dp-h480dp-land/test_panel.xml) share the same controls and behavior.
- [Activity tests](app/src/test/java/io/github/mattcarneiiro/shieldbreaker/MainActivityTest.kt) exercise simulated Android versions. [Layout tests](app/src/test/java/io/github/mattcarneiiro/shieldbreaker/TabletLayoutTest.kt) write reference renders under `app/build/reports/tablet/`.

[Project overview](../README.md)
