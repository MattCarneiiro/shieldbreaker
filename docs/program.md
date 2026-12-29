# The Windows program

ShieldBreaker for Windows runs the Host behind an icon near the clock. It shows the connection, lets you allow or block each permission and needs no console and no start script.

## Start it

[Pair the tablet](getting-started.md#pair-the-tablet) once. Exit any console Host. Then:

- With the release, open `ShieldBreaker.Desktop.exe` in the `host` folder.
- From source, run `dotnet run --project host/ShieldBreaker.Desktop` in the repository folder.

The window opens. If it says **adb.exe was not found**, choose **Choose adb.exe...** and select `adb.exe` in your Platform-Tools folder. The program remembers it. With the cable connected, **USB** shows **Ready for the tablet on the cable.**

On the tablet, tap **Connect** once. From then on the app connects by itself each time it is on the screen, until you tap **Disconnect**.

## The window

| Part | What it does |
| --- | --- |
| The first lines | Say whether the tablet is connected, and what is missing for USB or Wi-Fi. |
| **Wi-Fi** | Lets the paired tablet connect over Wi-Fi. The line above shows the PC address to type on the tablet. |
| **Start with Windows** | Starts the program without its window when you sign in. |
| **Block everything** | Blocks every permission at once. |
| **Permissions** | Check a box to allow something, clear it to block it. Some lines name a risk. |
| **Recent log** | What the Host did. It stays in memory and ends with the program. |

**Close** and **Esc** hide the window, and the Host keeps running. Click the icon to open it again. To stop the Host, right-click the icon and choose **Exit**. If a task or an agent is running, the program asks first, because Exit ends it.

The icon shows a full dot while the tablet is connected, a ring while the Host waits and a bar when the Host can't run.

## Permissions stay

What you allow stays allowed after a restart, until you clear the box or choose **Block everything**. The program keeps it in `grants.json` for the paired tablet only.

- A numbered slot is blocked again when its file, script or macro changes.
- Another tablet starts with everything blocked.
- If `grants.json` is damaged, everything is blocked.

Allow only what you use. A lost tablet that you did not [revoke](../SECURITY.md#revoke-the-pairing) keeps these permissions.

## Wi-Fi

The program uses Wi-Fi only on a network that Windows marks as private. Mark only your own network as private, in **Settings → Network & internet**, in the properties of that network. On a public network the window says so, and the PC does not listen.

Windows may ask about the firewall the first time. The program changes no rule. See [Wi-Fi does not connect](troubleshooting.md#wi-fi-does-not-connect).

On the tablet, tap **Disconnect**, then **USB tools → PC address**, and type the address that the window shows. Then tap **Connect**. The app tries the cable first, then Wi-Fi.

## Limits

- Only one Host runs at a time. While a console Host runs, the program waits and starts when it ends.
- Changes to your [configuration files](configuration.md) apply after you exit and open the program again.
- The [console commands](console.md) work only in the console Host.

[Documentation index](README.md)
