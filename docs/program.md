# The Windows program

ShieldBreaker for Windows runs the Host behind an icon near the clock. You put the screen of the tablet together in it. It also pairs the tablet, holds the settings and lets you allow or block each permission. It needs no console and no script.

## Start it

Exit any console Host. Then:

- With the release, open `ShieldBreaker.Desktop.exe` in the `host` folder.
- From source, run `dotnet run --project host/ShieldBreaker.Desktop` in the repository folder.

The window opens. If it says **adb.exe was not found**, choose **Choose adb.exe...** and select `adb.exe` in your Platform-Tools folder. The program remembers it. Without a pairing, choose **Settings** and [pair the tablet](getting-started.md#pair-the-tablet) once. With the cable connected, the top of the window then says **Ready for the tablet on the cable.**

On the tablet, tap **Connect** once. From then on the app connects by itself each time it is on the screen, until you tap **Disconnect**.

## The window

| Part | What it does |
| --- | --- |
| The top line | Says whether the tablet is connected, and what is missing for USB or Wi-Fi. |
| **Pairing...** and **Settings** | Open the [settings](#settings). |
| **Pieces** | Everything that you can put on the tablet, with what it allows. |
| The tablet | What the tablet shows. Drag a piece onto it, move it, or drag it out. |
| The names above the tablet | Your pages. **+** makes a new one. |
| **Undo** | Takes back the last change, with its permissions. |
| **Portrait** or **Landscape** | Turns the drawn tablet. |

[Choose what the tablet shows](deck.md) explains the screen, the pages and the keyboard.

**Close** and **Esc** hide the window, and the Host keeps running. Click the icon to open it again. To stop the Host, right-click the icon and choose **Exit**. If a task or an agent is running, the program asks first, because Exit ends it.

The right side of the icon shines while the tablet is connected and is empty while the Host waits. It is amber with a square when the Host can't run.

## Settings

| Tab | What you set up |
| --- | --- |
| **Tablet** | Pair the tablet on the cable, or forget it. Both act at once. It also has **Choose adb.exe**. |
| **This PC** | [Wi-Fi](#wi-fi), **Start with Windows**, and the recent log. The log stays in memory and ends with the program. |
| **Permissions** | Every permission in its group. Turn a switch on to allow something and off to block it. Only the switch reacts, so a click on the text changes nothing. An amber line names a risk. **Block all** blocks everything at once. |
| **Projects** | Folders that the tablet can choose. If you rename or remove a project, its tasks follow. |
| **Tasks** | Commands, tests and builds that the tablet can run in a project. |
| **Files and scripts** | The four slots of **Open PC target** and of **Run PC script**. |
| **Servers and agents** | Development servers to watch, and agent programs. |
| **Macros and pages** | Opens `macros.json` and `profiles.json`, which have no editor yet. **Apply files** reads them again. |
| **Claude** | The command that [lets Claude set up your screen](deck.md#let-claude-do-it). |

**This PC** and **Permissions** act at once. For the other tabs, **Save** writes the changes and starts the Host again, so the tablet disconnects for a few seconds. If a task or an agent is running, the window asks first, because Save ends it. A wrong field shows its reason, and nothing is saved.

New settings allow nothing by themselves. But a permission such as `task.run` covers every task of its kind, also one that you add later.

The settings are the [configuration files](configuration.md). A file that you wrote yourself still works. If it has an error, the window shows the error and does not change the file.

## Questions from the tablet

When the tablet [asks for a permission](pc-actions.md#ask-from-the-tablet), a small window opens near the clock. It names the permission and its risk, and closes after a minute. It doesn't take the keyboard from the program that you are using. **Allow** turns the same switch on as **Settings → Permissions**, so it stays allowed.

## Permissions stay

What you allow stays allowed after a restart, until you turn the switch off, choose **Block all**, or [remove the last piece](deck.md#permissions-come-with-the-pieces) that needs it. The program keeps it in `grants.json` for the paired tablet only.

- A numbered slot is blocked again when its file, script or macro changes.
- Another tablet starts with everything blocked.
- If `grants.json` is damaged, everything is blocked.

Allow only what you use. A lost tablet that you did not [revoke](../SECURITY.md#revoke-the-pairing) keeps these permissions.

## Wi-Fi

Turn it on under **Settings → This PC**. The program uses Wi-Fi only on a network that Windows marks as private. Mark only your own network as private, in **Settings → Network & internet**, in the properties of that network. On a public network the window says so, and the PC does not listen.

Windows may ask about the firewall the first time. The program changes no rule. See [Wi-Fi does not connect](troubleshooting.md#wi-fi-does-not-connect).

On the tablet, tap **Disconnect**, then **Settings → PC address**, and type the address that the window shows. Then tap **Connect**. The app tries the cable first, then Wi-Fi.

## Limits

- Only one Host runs at a time. While a console Host runs, the program waits and starts when it ends.
- A change that you make in a [configuration file](configuration.md) yourself applies after **Settings → Macros and pages → Apply files**, or after you open the program again.
- The [console commands](console.md) work only in the console Host.

[Documentation index](README.md)
