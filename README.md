# ShieldBreaker

ShieldBreaker turns an NVIDIA SHIELD Tablet K1 into a control panel for a Windows 11 PC. You allow something on the PC, then you tap a button on the tablet and see the result there.

No release is published yet. You build the Windows Host and the Android app from this repository. [Get started](docs/getting-started.md).

## What works

- Pair one tablet with your PC over USB, then connect over USB or Wi-Fi.
- Arrange buttons and widgets on your own pages, change the theme, export the layout and let the deck follow the program in front.
- Send shortcuts and media keys, open apps, files and folders, and run your own scripts and macros.
- Choose a project to check Git status, open VS Code, run tasks, tests and builds, and read their output.
- Watch local servers, control Docker containers and open a WSL terminal.
- Start Codex and Claude Code agents, follow their sessions and file changes, and answer their approval requests.

Everything that acts on the PC starts blocked. Only the person at the PC can allow it, and every permission ends when the Host exits. [Security](SECURITY.md) explains what ShieldBreaker protects and what it does not.

## Documentation

The [user documentation](docs/README.md) covers installation, the deck, PC actions, projects, agents, configuration files, console commands and troubleshooting.

## For developers

- [Android client](client/README.md), [Windows Host](host/README.md) and [developer scripts](scripts/README.md)
- [Communication contracts](contracts/README.md) and [system tests](tests/README.md)
- [Roadmap](https://github.com/users/MattCarneiiro/projects/2) and [engineering documentation](https://github.com/MattCarneiiro/shieldbreaker-knowledge)
- [Contributing](CONTRIBUTING.md) and [security reporting](SECURITY.md)

Created by [MattCarneiiro](https://github.com/MattCarneiiro) · [Apache 2.0](LICENSE) · [Attribution](NOTICE)
