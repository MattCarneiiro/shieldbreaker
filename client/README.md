# Android client

ShieldBreaker starts with a local touch test. Tap the four shapes in any order. A check mark identifies each pad that has responded. Repeating a tap does not increase the count. Rotate the tablet to keep testing the same set, or press **Reset** to start over.

The connection label stays **Disconnected**. The client sends no commands, requests no permissions and uses no network or USB transport. A completed test means the four controls received input in this session. It does not establish touchscreen health or PC connectivity.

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
