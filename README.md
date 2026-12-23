# ShieldBreaker

ShieldBreaker aims to turn an NVIDIA SHIELD Tablet K1 into a customizable control panel for Windows. The first goal is simple: tap a button on the tablet, run an authorized action on the PC, and see the result on the tablet.

## Current status

The [Windows host](host/README.md) and [Android client](client/README.md) can check USB communication through a temporary [ADB reverse tunnel](scripts/README.md). The tablet can verify a reply from the host. Desktop actions and pairing are still planned.

## Planned features

- Connect the tablet to Windows over USB or Wi-Fi.
- Customize buttons and pages to launch apps, run macros, and control media.
- Check Git status, run tests, and view logs from the tablet.
- Monitor AI agent sessions and respond to approval requests.

## How it will work

You’ll connect your tablet to your Windows PC over USB or Wi-Fi, then choose which actions to allow on your PC. On the tablet, you’ll arrange buttons into pages for different activities.

For example, you could set up a “Work” page with buttons to open VS Code, launch an app, or pause your music. Tap the VS Code button and the editor will open on your PC. The tablet will show whether the action succeeded.

## Project resources

- [Android client and local touch test](client/README.md)
- [Roadmap](https://github.com/users/MattCarneiiro/projects/2) and [engineering documentation](https://github.com/MattCarneiiro/shieldbreaker-knowledge)
- [Communication contracts](contracts/README.md), [system tests](tests/README.md), and [developer scripts](scripts/README.md)
- [Contributing](CONTRIBUTING.md) and [security reporting](SECURITY.md)

Created by [MattCarneiiro](https://github.com/MattCarneiiro) · [Apache 2.0](LICENSE) · [Attribution](NOTICE)
