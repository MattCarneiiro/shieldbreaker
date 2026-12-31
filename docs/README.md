# User documentation

ShieldBreaker turns an NVIDIA SHIELD Tablet K1 into a control panel for your Windows PC. You allow things on the PC, then you use them from the tablet.

Read these pages in order the first time:

1. [Get started](getting-started.md): install, pair, connect and run your first action.
2. [Choose what the tablet shows](deck.md): your screen, its pages and permissions, and how Claude can set it up.
3. [PC actions](pc-actions.md): permissions, shortcuts, media keys, apps, files, scripts and macros.
4. [Projects and developer tools](projects.md): Git, VS Code, tasks, tests, builds, output, local servers, Docker and WSL.
5. [AI agents](agents.md): Codex and Claude Code, sessions, notices, file changes and approvals.

Look up details when you need them:

- [The Windows program](program.md): the window, the settings, start with Windows, Wi-Fi and permissions that stay.
- [Configuration files](configuration.md): every file that you can write for the Host.
- [Console commands and permissions](console.md): everything that you can type in the Host console.
- [Version 0.1.0](release-0.1.0.md): what is in it and its known limits.
- [Troubleshooting](troubleshooting.md): what a message means and what to do.

## Words used here

- **Host**: ShieldBreaker on the Windows PC, as the Windows program or in a console.
- **App**: ShieldBreaker on the tablet.
- **PC owner**: the person who uses the Host.
- **Paired tablet**: the one tablet that the Host trusts.
- **Grant**: a permission that you give on the PC. The Windows program remembers it. In the console it ends when the Host exits.

## For developers

The [Android client](../client/README.md), [Windows Host](../host/README.md), [scripts](../scripts/README.md) and [contracts](../contracts/README.md) notes describe how each part works. Read [Security](../SECURITY.md) for what ShieldBreaker protects and what it does not.
