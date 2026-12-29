# ShieldBreaker 0.1.0

The first release. It turns a SHIELD Tablet K1 into a control panel for one Windows 11 PC. [Get started](getting-started.md).

## What is in it

- One paired tablet, over USB or Wi-Fi, with a session that reconnects by itself while the app is open.
- Your own pages with buttons and widgets, themes, a layout file and pages that follow the program in front.
- Shortcuts, media keys, apps, files, folders, scripts and macros on the PC.
- Your projects: Git status and changes, VS Code, tasks, tests, builds and their output.
- Local servers, Docker containers and WSL terminals.
- Codex and Claude Code sessions, with their file changes and approval requests.

Everything that acts on the PC starts blocked and needs your permission in the Host console, each time the Host starts.

## Tested only in part

These parts passed automated tests, but nobody has used them with the real program yet:

- Listing and controlling Docker containers.
- Opening a WSL terminal.
- A conversation with Claude Code. Codex was used with the real program.

## Known limits

- The session ends when you leave the app, turn off the screen or rotate the tablet. Tap **Connect** again.
- The tablet could not stay on a WPA3 network in our tests. Use WPA2.
- A USB port of the PC may not keep the tablet charged while the screen is on.
- Pairing needs USB debugging. The app is a debug build for that reason, so keep it on a tablet that only you use.
- The app and the Host are in English.
- The package runs on Windows on x64 only, and the programs are not signed. Windows may warn you the first time.

[Troubleshooting](troubleshooting.md) · [Security](../SECURITY.md) · [Documentation index](README.md)
