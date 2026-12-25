# ShieldBreaker

ShieldBreaker aims to turn an NVIDIA SHIELD Tablet K1 into a customizable control panel for Windows. The first goal is simple: tap a button on the tablet, run an authorized action on the PC, and see the result on the tablet.

## Current status

ShieldBreaker opens its [Control deck](client/README.md#control-deck) in fullscreen. Choose **Touch test** to try the four pads offline, or **USB tools** to pair the tablet with your PC. Use **Control deck** or Android Back to return. The upper-right icon toggles the Android system bars.

After [pairing over USB](scripts/README.md), tap **Connect** on the [tablet](client/README.md) and select USB or Wi-Fi. The tablet shows how long the [Windows Host](host/README.md) has been running. If the Host restarts, the tablet reconnects while the app stays open and displays the new uptime.

Try your first [remote action](client/README.md#control-the-pc-counter). Type `action.allow counter.increment` in the authenticated Host console, then tap **PC counter +1** on the tablet. The tablet shows the value returned by the PC. If the action is blocked, it shows which permission to grant. Reset has its own permission. Both permissions expire when the Host exits.

## Planned features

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
