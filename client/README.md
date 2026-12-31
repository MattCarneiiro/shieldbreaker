# Android client

## The screen

The tablet shows the pieces that the owner of the PC put on its screen in ShieldBreaker on Windows, and nothing else. There is no editor on the tablet. A piece is a key for the PC, a program, a tool or something live, such as the clock. The pieces share the whole screen, so one piece fills it. A screen with many pieces scrolls.

The tablet asks the PC for the screen every second while it is on it. A change that arrives under your finger is shown after you lift it. The last screen is kept in private app storage, and it shows dimmed while the PC is away. Pages of the screen appear as tabs above the pieces.

A piece whose permission the PC blocks shows a lock. Tap it to read which permission it needs and to ask the PC for it. **Settings** in the header pairs and verifies the tablet, holds the PC address and the theme, and has the local checks: Test USB, Identify, Touch test and the PC counter. While connected, disconnect before running a USB diagnostic or changing pairing. Android Back returns from a tool to the screen. Rotation keeps the tool that is open.

Pages that an older version saved on the tablet are not shown and not deleted.

## Look

The drawings and colors come from [design](../design/shapes.json). Change them there and run `python design/build.py`, which writes the drawables, the colors and the Windows icon. [DesignTest](app/src/test/java/io/github/mattcarneiiro/shieldbreaker/DesignTest.kt) finds a change on only one side.

- [Shard](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/Shard.kt) makes the shape of a piece, and [Glass](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/Glass.kt) draws its material and its light. It works on Android 7 with plain gradients.
- A touch lights the piece in the same frame. A piece that waits for the PC keeps a moving edge until the answer arrives. Nothing is drawn while nothing changes.
- Without animations in the Android settings, every state appears at once.

## A second PC

To keep a separate tablet installation for a second development PC, build with `gradlew.bat assembleDev`. Install `app/build/outputs/apk/dev/app-dev.apk` and open **ShieldBreaker Dev**. This variant has its own Android application ID and pairing data. For its USB enrollment, use `Pair-USB.ps1 -Dev` on the second PC. Each PC can subsequently update its own installation using the same signing key.

## Pages that follow the PC

With a [profile configuration](../host/README.md#contextual-pages) on the Host, the tablet shows the page of its screen that has the name of the profile in front. A page that you tap stays until the PC reports another profile.

## Projects

In a paired session with the matching Host, tap the **Project** piece to see the available workspace names. Tap a name to select it. Tap the piece again to view the checked selection or choose **Clear selection**. A tool that works on a project asks for one when none is selected. The app remembers the selection and selects the same project after the next connection. If the PC no longer offers it, no project is selected. **Clear selection** also forgets it.

Projects come from the workspace list registered on the PC. Their paths stay there. Selecting a project opens no files and runs no actions.

After selecting a project, the **Project** piece names its branch. Tap the **Review code** piece for the Git status. The Host reports the current branch, detached HEAD or a branch with no commits, and the counts of staged, unstaged, untracked and conflicted entries. **Refresh** reads the current status again. It uses the local working tree and Git installation on the PC. File names and paths stay on the Host.

**View changes** appears when tracked files have staged or unstaged changes. With the `git.diff` grant, it lists them and shows the diff of the file you tap. **Back** returns to the list and then to the status. [GitChangesTool](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/GitChangesTool.kt) keeps nothing after the screens close.

## Developer tools

Each tool is a piece of the screen. A tool needs a paired session, and it waits while another request is waiting for the PC.

## Open in VS Code

Select a project, then tap the **Open in VS Code** piece to open its folder in Visual Studio Code on the PC. The PC owner must first run `dev.allow vscode.open` in the Host console. A short notice names the project that VS Code is opening. A dialog explains when no project is selected, VS Code isn't installed or Windows couldn't start it. [Host requirements](../host/README.md#open-the-selected-project-in-vs-code)

## Docker containers

In a paired session, tap the **Docker containers** piece to see the containers on the PC, with their image and state. Running containers come first. **Refresh** reads the list again. A long list is cut and says so. **Blocked on the PC** means that the Host needs `dev.allow docker.read`. [Host Docker settings](../host/README.md#list-docker-containers)

Tap a container to see its details and actions. A created or stopped container offers **Start**, and a running one offers **Stop** and **Restart**. Each action asks for confirmation with the container name. After it is requested, the PC runs it in the background, so tap **Refresh** to see the new state. The tablet never sends it again by itself. Actions need `dev.allow docker.control` on the Host. [Host container control](../host/README.md#start-stop-and-restart-docker-containers)

## Run a task

The PC owner lists commands for each project on the matching Host and allows them with `dev.allow task.run`. Select a project, then tap the **Run a task** piece. Choose a name and confirm with **Run**. The tablet sends only that name. A status dialog shows whether the run is still going or how it ended, and **Refresh** asks again. **Last result** in the list reopens the latest run of this project. **Output** opens the [run output](#run-output). A lost reply is never retried, so check **Last result** before running again. [Host task setup](../host/README.md#run-configured-tasks)

## Run tests

With `dev.allow test.run` on the Host, tap the **Run tests** piece to start one of the tests listed for the selected project. It works like [Run a task](#run-a-task), and the result reads **Passed** or **Failed** with the exit code and duration.

## Run builds

With `dev.allow build.run` on the Host, tap the **Run a build** piece to start one of the builds listed for the selected project. It works like [Run a task](#run-a-task), and the result reads **Passed** or **Failed** with the exit code and duration.

## Run output

Tap the **Run output** piece, or **Output** in a result dialog, to follow what the latest run in the selected project prints. New text arrives about once a second until the run ends. The view follows the end of the text. Scroll up to read earlier lines, and back down to follow again. The tablet shows only the last part of a long output, marks missing text and keeps nothing after you close the dialog. The Host needs `dev.allow log.read`. [Host output details](../host/README.md#read-the-output-on-the-tablet)

## WSL

In a paired session, tap the **WSL** piece to see the distributions installed on the PC. Each entry shows **Running** or **Stopped**, WSL 1 or 2, and **Default**. **Refresh** reads the list again. Tap a distribution and confirm with **Open** to open a terminal for it on the PC. This starts the distribution. The terminal opens in the selected project's folder, or in the Linux home folder. The Host needs `dev.allow wsl.read` for the list and `dev.allow wsl.open` for the terminal. [Host WSL details](../host/README.md#wsl-distributions)

## Local servers

Use the matching Host with a [local server list](../host/README.md#monitor-local-servers). the **Local servers** piece shows each server with **Up**, **Unhealthy** or **Down** in words, and the latency for the first two. The dialog checks again every five seconds while it is open and updates in place. **Refresh** checks immediately. **Close**, Android Back, a lost connection or leaving the app stops the checks.

Servers are registered on the PC, and an empty dialog says so. The tablet receives names, states and latencies, not ports or paths. It can't start or stop a server. An older Host closes the connection on this request, so update the Host first.

## AI agents

Select a project, tap the **Agents** piece and then **Work with an agent** to see the agents that the PC owner configured. An agent is marked as not available when the Host can't start its program. The Host needs `dev.allow agent.read`. [Host agent setup](../host/README.md#ai-agents)

Tap an agent and **Continue a saved session** to see up to 10 of its conversations in the project, with their last change. Choose one and confirm. The Host also needs `dev.allow agent.prompt`. A conversation that is already open keeps its session. The session screen then opens. An older Host closes the connection on this request.

Choose an agent and tap **New session** to write the first prompt. The text has up to 500 characters, and the counter turns amber above that. **Send** delivers it once. When the PC refuses it or the tablet can't send it, the text stays in the field. The tablet keeps unsent text in memory until the PC accepts it or the app stops. Earlier sessions stay. The Host needs `dev.allow agent.prompt`.

After **Send**, the session screen follows what the agent does. Your prompts, the agent's messages, its activities, notes from the Host and errors each have their own prefix. The screen asks for news while it is open, follows the end of the text while you are there and keeps up to 24,000 characters in memory. **Prompt** writes the next prompt and returns to the screen.

A line above the text says what the agent does, and **Prompt** works only while the agent is idle. The screen asks every second while the agent starts, works or waits for an approval, every three seconds while it is idle and no longer after the session ended. Choose **Current session** at an agent to open this screen again. Without a session, it offers a new one.

**Changes** lists the files that the agent changed in this session, newest first, with the kind of each change and its added and removed lines. Tap a file to read its diff. Added lines start with `+` and removed ones with `-`, also in color, and long lines scroll sideways. **Back** returns to the list and then to the session. Only the edits that the agent reports appear, so changes made by terminal commands or by other programs are missing. This is not a Git diff: it has no line numbers for Claude Code, and you can't undo or edit anything. The Host needs `dev.allow agent.read`. An older Host closes the connection on this request.

**Stop** asks the agent to end its turn, without a confirmation. It works while the agent works or waits for an approval and shows **Stopping…** until the turn ends. Changes that the agent already made stay. The Host needs `dev.allow agent.cancel`. Without it, the blocked message replaces the screen.

**Agents** lists the sessions of every project, the one used latest first, with the agent, the project, the start of the first prompt, the state and how many of the four run. **Open** shows the session screen. For a session of another project, the tablet asks before it switches the project. **End session** asks for confirmation, then removes the session and closes its program on the PC. The saved conversation is not deleted. A session that is starting, working or waiting can't be ended: stop it first. The list needs `dev.allow agent.read`, and ending needs `dev.allow agent.cancel`. Two sessions that may write in the same project can change the same file.

While the tablet is connected, a banner over the header says that an agent finished, failed, ended on its own or needs an approval, for example **Codex in Demo finished.**, and counts the sessions with news. Tap it to open the session, with a question first when the session is in another project. **Dismiss** removes all notices. The banner lies over the header, so no piece moves while you use it, and it does not appear for the session on the screen. When you disconnect, it hides so that **Connect** is free, and it returns with the next connection. It is not an Android notification: there is no sound and no new permission. What happens while the app is closed appears when you connect again, as long as the Host keeps running. The Host needs `dev.allow agent.read`. A Host without notices closes the connection on the question, so the app stops asking after two attempts until you disconnect.

While the agent waits for an approval, **Review request** appears under the state. It shows the oldest request: its title and everything that it would do, in one scrolling text. **Allow** becomes available after you have seen the end of the text. **Decline** works at once. **Later**, Android Back and a tap outside send nothing, and the request keeps waiting. Taps are ignored while another app covers the screen.

After an answer, the session screen returns and offers the next request. An answer is sent once, for the request on the screen only. A request that was not answered within 5 minutes is declined by the PC. The Host needs `dev.allow agent.approve`. Without it, the PC declines every request, and an answer shows the blocked message.

## Keys, programs and live pieces

A key runs one action on the PC: a media key, **Ctrl+A**, **Ctrl+F**, **Open Notepad**, **Open Calculator**, one of **This PC**, or a numbered target, script or macro. Each needs its own permission on the Windows Host. Putting a piece on the screen at the PC allows it, and removing the last piece that uses a permission blocks it again.

For keyboard shortcuts, bring the intended app to the foreground before tapping. **Sent** means Windows accepted the key events for delivery. The effect depends on the foreground app. [Host shortcut commands](../host/README.md#keyboard-shortcuts)

The media keys control the PC, not the tablet. [Host media commands](../host/README.md#media-and-volume-keys)

**Launch requested** means Windows accepted the request to start Notepad or Calculator. [Host application commands](../host/README.md#open-windows-applications)

A program piece opens a program of the PC by its short ID. The tablet never gets a path.

A numbered target, script or macro has the name that the PC gives it. The owner sets it up on the Windows Host, and the tablet never sends or stores a path, arguments, script text or steps. **Script started** and **Macro started** mean that the PC is running it. [Targets](../host/README.md#open-files-and-folders), [scripts](../host/README.md#run-authorized-scripts) and [macros](../host/README.md#run-sequential-macros)

The live pieces are **Clock**, **Connection**, **Host uptime** and **PC load**. **PC load** needs `pc.status` and is read only while it is on the screen.

## Themes

Tap **Settings → Theme** and choose **Original** or **High contrast**. The palette changes at once and is restored when the app reopens. An update keeps the theme that an older version saved.

## Touch test

Choose **Settings → Touch test**. Each pad has its own counter. Tap Triangle three times and it shows **3 taps**. The progress bar still reads **Pads tested · 1/4** because you have tried one of the four shapes. A check mark appears on the first tap.

Hold and release a pad to count once. Drag well outside its bounds before releasing to cancel. You can also focus a pad and press Enter or use an accessibility click. Rotation preserves the counts. **Reset** clears all four counters and the progress bar.

## Control the PC counter

Use the [Host](../host/README.md#try-action-permissions) with execution feedback support. After pairing, start the authenticated Host and [stay connected](#stay-connected). Open **Settings** to use the counter.

1. Tap **PC counter +1**. The PC blocks the request until you type `action.allow counter.increment` in its console.
2. Tap again. On a fresh Host, look for **PC counter · 1** on the tablet and `Counter: 1` on the PC.
3. **Reset PC counter** requires `action.allow counter.reset`. The **Reset** next to the local progress bar only clears pad counts.
4. Type `action.revoke counter.increment` to block further increments immediately. Use **Disconnect** to return to diagnostics.

## Read the result

All PC controls pause while waiting for a reply. The result below the pieces describes the last tap. Changes made later at the PC only appear after another successful tablet action.

| Message | What to do |
| --- | --- |
| PC counter | Read the value after the action. A successful reset shows zero. |
| Blocked | Run the displayed grant command in the Host console if you want to allow that action. |
| Result unknown | Check the Host console before tapping again. The PC may have already run the action. |
| Duplicate | The Host skipped a repeated request. Check the original outcome on the PC. |
| Action limit reached | Restart the Host and grant the actions you need again. |

Reconnection never resends an action. Leaving or rotating the screen ends the session, and the next one starts empty. If Android restores a pending action after rotation, the tablet shows the uncertainty warning without sending another request.

## Fullscreen

The panel opens in fullscreen. Swipe inward from a system bar edge to reveal the Android controls temporarily. To keep them visible, tap **Exit fullscreen** in the upper-right corner. Tap **Enter fullscreen** to hide them again.

The choice survives rotation and applies again after you dismiss a dialog. A fresh launch without saved Activity state starts in fullscreen. The app leaves the device's sleep settings and Android navigation controls available. Changing the display mode keeps the checked pads and connection intact. Rotation still recreates the Activity, which ends a live session and starts a new one.

## Local checks

The touch test stays local. Use **Test USB** separately with the [Windows test launcher](../scripts/README.md). **Protocol v1 OK** means the Host acknowledged this request. **No USB reply** means no valid response arrived. The label reports the last attempt and resets when the Activity stops.

**Identify** sends an [installation ID](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/InstallationIdentity.kt) to the local Host. A label such as **Device 1** identifies this installation during the current Host run. The app creates a random ID on first use and stores it privately outside backups. An update preserves it. Clearing app data or uninstalling removes it. **ID unavailable** means the app could not safely load or save the ID. The ordinary USB test never sends it.

Android requires INTERNET for TCP. The [probe](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/ProbeConnection.kt) uses 127.0.0.1 on port 38471 for USB. Each [request](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/ProbeRequest.kt) has a fresh ID. Gson checks the [v1 response](../contracts/README.md) in strict streaming mode. Use only a trusted development setup. Any process that receives the installation ID can copy it. Neither diagnostic authenticates a peer or sends pad commands.

## Read the connection state

The header shows the live session and the transport in use, for example **USB · Connected** or **Wi-Fi · Connected**. While the app looks for the PC, it shows **Connecting…** or **Reconnecting…** without a transport. **Check pairing** means attempts have stopped. **Disconnect** or leaving the Activity resets the header to **Disconnected**.

Single checks and pairing steps display their results just below the header. **Verified** with **Disconnected** means the check succeeded and its socket closed. The next session clears the result. The [indicator](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/ConnectionIndicator.kt) uses text as well as color.

## Stay connected

After USB enrollment, start the matching [authenticated listener](../scripts/README.md). Tap **Connect**. The first time, the app asks for the PC's private IPv4 address. Enter it to use Wi-Fi too, or leave it empty to use only USB, then tap **Connect**. **Connected** means the app received a valid Host snapshot after the opening heartbeat.

From then on the app connects by itself each time it is on the screen: after you turn the screen on, rotate the tablet, return to the app, open it again or restart the tablet. Nothing runs while the app is in the background. **Disconnect** turns this off until you tap **Connect** again, which then needs no questions. The [saved choice](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/ConnectionChoice.kt) holds whether to connect, the address and the last project, in private app storage outside backups.

To change or remove the address, disconnect and tap **Settings → PC address**.

**Host uptime** shows the latest sample sent by the Windows Host. It refreshes about every five seconds. [HostStateSync](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/HostStateSync.kt) checks each reply against the active transport and the previous sample on that connection. The app clears the value when it detects a lost session. **Invalid reply** stops retries. Check that the Host and client builds match.

The [session](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/ReconnectSession.kt) checks the link every five seconds. Each round of attempts tries USB and then, on a Wi-Fi network, the saved address. **Reconnecting…** means the next round starts after 1, 2, 4, 8, 16 and then 30 seconds. A valid acknowledgement resets the delay. A working session stays on its transport until it ends. If you unplug the cable, the app continues over Wi-Fi.

**Check pairing** and **Invalid reply** stop the attempts on both transports, because both use the same pairing. Check the pairing and the Host version. The app keeps your choice, so it tries again the next time it opens, or when you tap **Connect**. **Disconnect** frees the connection for the USB checks.

## Verify once

While disconnected, tap **Settings → PC address**, then **Verify once** to make a single check. With an address it checks Wi-Fi, and with an empty field it checks USB. For Wi-Fi, the app uses ACCESS_NETWORK_STATE to select the active Wi-Fi network and binds only this socket to it. VPN and non-Wi-Fi routes are refused. A verified address is saved for the next connection.

**Wi-Fi verified** confirms one authenticated exchange. **Wi-Fi unavailable** indicates that the app could not select a suitable network. **Wi-Fi not verified** includes missing keys, unreachable peers, certificate failures and invalid replies. The app never falls back to USB or plaintext.

## Pairing

**Settings → Pair with the PC → Prepare** creates a local signing key in Android Keystore. Complete [USB enrollment](../scripts/README.md) on Windows, then tap **Verify** with the authenticated listener running. [UsbPairing](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/UsbPairing.kt) checks the Host certificate against the enrolled fingerprint and supplies the client certificate. A successful response shows **Verified** for that attempt. **Not verified** covers missing credentials, a rejected peer, connection failure or a bad reply.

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

- [ScreenView](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/ScreenView.kt) shows the screen and [ScreenPlan](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/ScreenPlan.kt) shares the room among the pieces. [ScreenPieces](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/ScreenPieces.kt) is the list of pieces, the same as on the Host. [ScreenRequests](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/ScreenRequests.kt) reads the screen from the PC and [ScreenStore](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/ScreenStore.kt) keeps the last one. [Screen tests](app/src/test/java/io/github/mattcarneiiro/shieldbreaker/ScreenViewTest.kt), [plan tests](app/src/test/java/io/github/mattcarneiiro/shieldbreaker/ScreenPlanTest.kt) and [request tests](app/src/test/java/io/github/mattcarneiiro/shieldbreaker/ScreenRequestsTest.kt) cover them.
- [ShardLayouts](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/ShardLayouts.kt) places the pieces on the shell, and [ShardButton](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/ShardButton.kt) is every piece that takes a touch. [GlassDialog](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/GlassDialog.kt) gives the dialogs the same look. [Launcher tests](app/src/test/java/io/github/mattcarneiiro/shieldbreaker/LauncherTest.kt) cover navigation, offline controls, restoration and action isolation.
- [InputScreen](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/InputScreen.kt) holds the mouse and the keyboard. [InputRequests](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/InputRequests.kt) keeps what waits in order and adds movements together. [Screen tests](app/src/test/java/io/github/mattcarneiiro/shieldbreaker/InputScreenTest.kt) and [request tests](app/src/test/java/io/github/mattcarneiiro/shieldbreaker/InputRequestTest.kt) cover them.
- [Fullscreen](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/Fullscreen.kt) controls the current window. [Fullscreen tests](app/src/test/java/io/github/mattcarneiiro/shieldbreaker/FullscreenTest.kt) cover the SHIELD's API 24 path and the modern controller on API 35.
- [MainActivity](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/MainActivity.kt) tracks positive counts by pad and restores them by local action ID after recreation. A fresh launch without saved state starts at zero.
- [PadButton](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/PadButton.kt) draws the shape, label, count, pressed state, focus outline and check mark. It sends one typed pad event through Android's click handler. [Input tests](app/src/test/java/io/github/mattcarneiiro/shieldbreaker/PadButtonTest.kt) cover cancellation, holding, keyboard input, accessibility and local action IDs.
- [ReconnectPlan](app/src/main/java/io/github/mattcarneiiro/shieldbreaker/ReconnectPlan.kt) decides what to try and when, without Android. [Plan tests](app/src/test/java/io/github/mattcarneiiro/shieldbreaker/ReconnectPlanTest.kt), [session tests](app/src/test/java/io/github/mattcarneiiro/shieldbreaker/ReconnectSessionTest.kt) and [automatic connection tests](app/src/test/java/io/github/mattcarneiiro/shieldbreaker/AutoConnectTest.kt) cover the order, the delays and the screen.
- The [stacked layout](app/src/main/res/layout/test_panel.xml) and [wide layout](app/src/main/res/layout-w840dp-h480dp-land/test_panel.xml) share the same controls and behavior.
- [Activity tests](app/src/test/java/io/github/mattcarneiiro/shieldbreaker/MainActivityTest.kt) exercise simulated Android versions. [Layout tests](app/src/test/java/io/github/mattcarneiiro/shieldbreaker/TabletLayoutTest.kt) write reference renders under `app/build/reports/tablet/`.

[Project overview](../README.md)
