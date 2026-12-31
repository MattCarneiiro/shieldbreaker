# ShieldBreaker

ShieldBreaker turns an NVIDIA SHIELD Tablet K1 into a control panel for a Windows 11 PC. You allow something on the PC, then you tap a button on the tablet and see the result there.

[Get started](docs/getting-started.md) with version 0.1, or read [what it does and does not do yet](docs/release-0.1.0.md).

## What works

- Pair one tablet with your PC over USB. After that the app connects by itself, over USB or Wi-Fi.
- Run the Host behind an icon near the clock, start it with Windows and allow or block each permission in a window.
- Choose what the tablet shows. Drag pieces onto it on the PC, and it shows only those: one button or many, on up to eight pages.
- Ask Claude Code to set the screen up for you.
- Use the mouse and the keyboard of the PC from the tablet.
- Open any program of the Start menu, set the real volume, and lock the PC or put it to sleep.
- See how busy the PC is, and ask the PC for a permission from the tablet.
- Use the app in English or in Portuguese.
- Send shortcuts and media keys, open apps, files and folders, and run your own scripts and macros.
- Choose a project to check Git status, open VS Code, run tasks, tests and builds, and read their output.
- Watch local servers, control Docker containers and open a WSL terminal.
- Start Codex and Claude Code agents, follow their sessions and file changes, and answer their approval requests.

Everything that acts on the PC starts blocked. The person at the PC allows it, by placing a piece, with a switch, or through Claude Code if they add the toolkit. The [Windows program](docs/program.md) remembers what you allowed until you remove it. [Security](SECURITY.md) explains what ShieldBreaker protects and what it does not.

## Documentation

The [user documentation](docs/README.md) covers installation, your screen, PC actions, projects, agents, configuration files, console commands and troubleshooting.

## For developers

- [Android client](client/README.md), [Windows Host](host/README.md) and [developer scripts](scripts/README.md)
- [Communication contracts](contracts/README.md) and [system tests](tests/README.md)
- [Roadmap](https://github.com/users/MattCarneiiro/projects/2) and [engineering documentation](https://github.com/MattCarneiiro/shieldbreaker-knowledge)
- [Contributing](CONTRIBUTING.md) and [security reporting](SECURITY.md)

Created by [MattCarneiiro](https://github.com/MattCarneiiro) · [Apache 2.0](LICENSE) · [Attribution](NOTICE)
