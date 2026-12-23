# Android client

ShieldBreaker starts with a local touch test. Tap the four shapes in any order. A check mark identifies each pad that has responded. Repeating a tap does not increase the count. Rotate the tablet to keep testing the same set, or press **Reset** to start over.

The touch test stays local. Use **Test USB** separately with the [Windows test launcher](../scripts/README.md). **Protocol v1 OK** means the Host acknowledged this request. **No USB reply** means no valid response arrived. The label reports the last attempt and resets when the Activity stops.

Android requires the INTERNET permission for TCP. The [probe](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/UsbProbe.kt) connects only to 127.0.0.1 on port 38471. The [handshake](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/Handshake.kt) creates a fresh request ID and uses Gson in strict streaming mode to check the [v1 response](../contracts/README.md), including duplicate keys. It sends no pad commands, user data or credentials. A successful test does not establish a persistent session or peer identity.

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
