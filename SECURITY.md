# Security

## Supported versions

Only the latest release. The first one is 0.1.0.

## Report a problem

Do not post vulnerabilities, device logs or credentials in public issues. Use GitHub private vulnerability reporting if enabled. Otherwise ask MattCarneiiro for a private channel without disclosing details.

Include the affected revision, impact and minimal reproduction using synthetic data. Revoke exposed credentials immediately. Never include real keys in examples.

## What ShieldBreaker protects

- A paired session needs TLS 1.2 with the pinned certificates of both sides. A peer on the network or a program on the PC without the tablet key gets no session. Wi-Fi listens only on one private IPv4 address.
- The paired tablet can do only what you allow. Everything that acts, or reads logs, output, file changes or agent text, needs a grant that you give on the PC. Every grant starts blocked. In the console it ends when the Host exits. The Windows program remembers it for the paired tablet until you remove it. A slot grant ends when its file, script or macro changes.
- The tablet can ask for a grant, but it can't answer. Only the person at the PC allows it, in a window or in the console. While a question is open, the Host refuses the mouse and the keyboard of the tablet. A no holds for a minute, and three in a row stop the questions until the Host starts again.
- The tablet opens programs by a short ID from the list of the Host. It never gets or sends a path or a command. `app.screen` opens only the programs on the screen.
- The tablet can't change its own screen. The Windows program does, and placing a piece allows what it needs. Its toolkit for Claude goes through the same checks. It listens on a pipe that only your Windows user can open, and not over the network. It can't fill a slot, write a script or a macro, or change the pairing.
- Without a grant, the paired tablet still sees which numbered slots are filled, project names, the Git summary of the selected project, task and server names, server states and which actions are allowed.
- The tablet names entries from your own files. It sends no path, program or argument.
- Task output, logs, agent text and changed files reach the screen without control characters. Marks that reverse the order of text show as `\uXXXX`.
- Another app on the tablet can only open the ShieldBreaker screen. Developer dialogs ignore a tap on a spot that another window covers.

## What it does not protect

- Someone who controls your Windows account. They can change the Host, the remembered grants, its files and the programs it starts.
- Someone with root on the tablet. They can use the tablet key.
- A lost tablet that you did not revoke. It keeps its key and can use whatever a running Host allows.
- What the mouse and the keyboard do while you allow them. `input.mouse` and `input.keyboard` let the tablet use every program like the person at the PC. The Host refuses its own windows, except for the two keys that leave them, but not a terminal, so with the console Host the tablet could type commands there. Use them with the Windows program, and turn them off when you do not need them.
- What a program does after the tablet opened it. `app.open` covers every program of the Start menu, terminals too, also one that you install later.
- What the toolkit allows, if you add it to Claude. A change by Claude takes effect at once, with its permissions, also for scripts, the keyboard and the mouse. An agent that was started from the tablet can use the toolkit too, so whoever holds the unlocked tablet with the piece **Agents** may get more permissions through it. The Windows program shows and logs each change, and one click undoes it. Any program that runs as you can use the pipe as well.
- What is on your screen when the tablet takes a screenshot. The picture stays on the PC, in a folder that other programs can read and that may be synchronized.
- Code that runs because you allowed it. Scripts, tasks and agents run with your rights and use the settings of the project folder.
- A program that keeps opening connections quickly, from the PC or from several addresses, can still delay the tablet.
- Pieces of the screen don't check for a covering window. On Android, a window that covers only another part of a dialog is not detected.
- The `--usb` diagnostic has no authentication. It answers connection checks only and reaches no action.

## Revoke the pairing

To remove a grant, turn its switch off under **Settings → Permissions** in the Windows program, or choose **Block all** there. In the console, use `action.revoke` or `dev.revoke`. To remove the pairing:

1. On the PC, choose **Settings → Tablet → Forget** in the Windows program. This also removes the remembered grants. Without the program, exit the Host and run `dotnet run --project host/ShieldBreaker.Host -- --forget`.
2. On the tablet, confirm **Settings → Pair with the PC → Forget**.

If you lose the tablet, step 1 is enough to lock it out.
