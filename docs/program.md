# The Windows program

ShieldBreaker for Windows runs the Host behind an icon near the clock. It shows the connection, pairs the tablet, holds the settings and lets you allow or block each permission. It needs no console and no script.

## Start it

Exit any console Host. Then:

- With the release, open `ShieldBreaker.Desktop.exe` in the `host` folder.
- From source, run `dotnet run --project host/ShieldBreaker.Desktop` in the repository folder.

The window opens. If it says **adb.exe was not found**, choose **Choose adb.exe...** and select `adb.exe` in your Platform-Tools folder. The program remembers it. Without a pairing, choose **Settings** and [pair the tablet](getting-started.md#pair-the-tablet) once. With the cable connected, **USB** then shows **Ready for the tablet on the cable.**

On the tablet, tap **Connect** once. From then on the app connects by itself each time it is on the screen, until you tap **Disconnect**.

## The window

| Part | What it does |
| --- | --- |
| The five pieces | The one in the middle tells how the tablet is connected. The four around it are buttons. |
| The lines below them | Say whether the tablet is connected, and what is missing for USB or Wi-Fi. |
| **Wi-Fi** | Lets the paired tablet connect over Wi-Fi. The line below shows the PC address to type on the tablet. |
| **Startup** | Starts the program without its window when you sign in. |
| **Block all** | Blocks every permission at once. |
| **Settings** | Pairs the tablet and sets up [projects, tasks and slots](#settings). |
| **What the tablet may do** | Every permission in its group. Turn a switch on to allow something and off to block it. Only the switch reacts, so a click on the text changes nothing. An amber line names a risk. With the keyboard, Tab goes to the next group, the arrows move inside it and Space turns the switch. |
| **Recent log** | What the Host did. It stays in memory and ends with the program. |

**Close** and **Esc** hide the window, and the Host keeps running. Click the icon to open it again. To stop the Host, right-click the icon and choose **Exit**. If a task or an agent is running, the program asks first, because Exit ends it.

The right side of the icon shines while the tablet is connected and is empty while the Host waits. It is amber with a square when the Host can't run.

## Settings

| Tab | What you set up |
| --- | --- |
| **Tablet** | Pair the tablet on the cable, or forget it. Both act at once. |
| **Projects** | Folders that the tablet can choose. If you rename or remove a project, its tasks follow. |
| **Tasks** | Commands, tests and builds that the tablet can run in a project. |
| **Files and scripts** | The four slots of **Open PC target** and of **Run PC script**. |
| **Servers and agents** | Development servers to watch, and agent programs. |
| **Macros and pages** | Opens `macros.json` and `profiles.json`, which have no editor yet. **Apply files** reads them again. |

**Save** writes the changes and starts the Host again, so the tablet disconnects for a few seconds. If a task or an agent is running, the window asks first, because Save ends it. A wrong field shows its reason, and nothing is saved.

New settings allow nothing by themselves. But a permission such as `task.run` covers every task of its kind, also one that you add later.

The settings are the [configuration files](configuration.md). A file that you wrote yourself still works. If it has an error, the window shows the error and does not change the file.

## Questions from the tablet

When the tablet [asks for a permission](pc-actions.md#ask-from-the-tablet), a small window opens near the clock. It names the permission and its risk, and closes after a minute. It doesn't take the keyboard from the program that you are using. **Allow** turns the same switch on as **What the tablet may do**, so it stays allowed.

## Permissions stay

What you allow stays allowed after a restart, until you turn the switch off or choose **Block all**. The program keeps it in `grants.json` for the paired tablet only.

- A numbered slot is blocked again when its file, script or macro changes.
- Another tablet starts with everything blocked.
- If `grants.json` is damaged, everything is blocked.

Allow only what you use. A lost tablet that you did not [revoke](../SECURITY.md#revoke-the-pairing) keeps these permissions.

## Wi-Fi

The program uses Wi-Fi only on a network that Windows marks as private. Mark only your own network as private, in **Settings → Network & internet**, in the properties of that network. On a public network the window says so, and the PC does not listen.

Windows may ask about the firewall the first time. The program changes no rule. See [Wi-Fi does not connect](troubleshooting.md#wi-fi-does-not-connect).

On the tablet, tap **Disconnect**, then **Settings → PC address**, and type the address that the window shows. Then tap **Connect**. The app tries the cable first, then Wi-Fi.

## Limits

- Only one Host runs at a time. While a console Host runs, the program waits and starts when it ends.
- A change that you make in a [configuration file](configuration.md) yourself applies after **Settings → Macros and pages → Apply files**, or after you open the program again.
- The [console commands](console.md) work only in the console Host.

[Documentation index](README.md)
