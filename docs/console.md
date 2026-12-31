# Host console

The console Host reads one command per line in its own window. The [Windows program](program.md) has no console. There, you allow permissions with boxes. The tablet can't type here or change a grant. Command IDs ignore case and surrounding spaces. An unknown command prints the list.

In the console, every grant starts blocked and ends when the Host exits. The console does not read or change what the Windows program remembers.

## Commands

| Command | What it does |
| --- | --- |
| `host.status` | Confirms that the Host answers. |
| `host.connection` | Shows whether the listener is off, for USB diagnostics, waiting or connected. |
| `host.uptime` | Shows how long this Host run has lasted. |
| `host.window` | Waits five seconds, then prints the process name of the window in front. |
| `host.exit` | Stops the Host. |
| `action.list` | Lists every action with its grant and, for your own slots, what it runs. |
| `action.allow <id>` | Allows one action. |
| `action.revoke <id>` | Blocks that action again. |
| `action.test <id>` | Runs one allowed action from the console. |
| `dev.list` | Lists the developer grants and whether each is allowed. |
| `dev.allow <id>` | Allows one developer grant. |
| `dev.revoke <id>` | Blocks that developer grant again. |
| `workspace.list` | Lists your projects and marks a folder that is gone. |
| `task.list` | Lists your tasks, tests and builds, and the latest run. |
| `task.output` | Shows the end of the latest run's output. |
| `task.stop` | Stops the running task and what it started. |
| `server.list` | Checks your local servers and shows their state. |
| `agent.list` | Lists your agents and the state of their sessions, never what was written. |
| `agent.stop` | Stops every working agent turn. |

## Action grants

Use `action.allow <id>`. A numbered slot exists only when its file has a valid entry.

| Action | What the grant allows |
| --- | --- |
| `counter.increment` | Add one to the test counter. |
| `counter.reset` | Set the test counter to zero. |
| `keyboard.selectall` | Send Ctrl+A to the window in front. |
| `keyboard.find` | Send Ctrl+F to the window in front. |
| `app.notepad` | Open Notepad. |
| `app.calculator` | Open Calculator. |
| `media.playpause` | Send the play/pause media key. |
| `media.next` | Send the next track key. |
| `media.previous` | Send the previous track key. |
| `media.mute` | Toggle mute. |
| `media.volumeup` | Turn the volume up one step. |
| `media.volumedown` | Turn the volume down one step. |
| `pc.lock` | Lock this PC. |
| `pc.desktop` | Show the desktop with Win+D. |
| `pc.taskview` | Show all windows with Win+Tab. |
| `pc.screenshot` | Save a picture of the screen with Win+PrintScreen. |
| `pc.sleep` | Put this PC to sleep. The PC has to be woken at the PC. |
| `open.slot1` | Open the file or folder in slot 1. |
| `open.slot2` | Open the file or folder in slot 2. |
| `open.slot3` | Open the file or folder in slot 3. |
| `open.slot4` | Open the file or folder in slot 4. |
| `script.slot1` | Run the script in slot 1. |
| `script.slot2` | Run the script in slot 2. |
| `script.slot3` | Run the script in slot 3. |
| `script.slot4` | Run the script in slot 4. |
| `macro.slot1` | Start the macro in slot 1. Its steps need their own grants. |
| `macro.slot2` | Start the macro in slot 2. Its steps need their own grants. |
| `macro.slot3` | Start the macro in slot 3. Its steps need their own grants. |
| `macro.slot4` | Start the macro in slot 4. Its steps need their own grants. |

## Developer grants

Use `dev.allow <id>`.

| Grant | What it allows the paired tablet to do |
| --- | --- |
| `vscode.open` | Open the selected project in VS Code. |
| `input.mouse` | Move the mouse, click and scroll in any program. |
| `input.keyboard` | Type text and press keys in any program. |
| `app.open` | See the programs of the Start menu and open them. |
| `app.screen` | Open the programs that are on the screen. |
| `media.level` | See and set the volume of the PC. |
| `pc.status` | See how busy the PC is: processor, memory, the disk of Windows, battery and uptime. |
| `docker.read` | List local Docker containers and their images. |
| `docker.control` | Start, stop and restart those containers. |
| `task.run` | Run a task of the selected project. |
| `test.run` | Run the tests of the selected project. |
| `build.run` | Run a build of the selected project. |
| `log.read` | Read the output of the latest run in the selected project. |
| `git.diff` | Read the uncommitted changes of the selected project, with file names and contents. |
| `wsl.read` | List the WSL distributions. |
| `wsl.open` | Open a terminal for one of them on the PC. |
| `agent.read` | See your agents, their sessions, what they write and the files they change. |
| `agent.prompt` | Start and continue sessions and send prompts. |
| `agent.cancel` | Stop a running turn and end an idle session. |
| `agent.approve` | Allow or decline what an agent asks to do. |

Git status and local server states need no grant.

## Start options

The Host takes at most one of these. Without any, it opens no network listener.

| Option | Use |
| --- | --- |
| `--usb` | Unpaired USB test on this PC only. |
| `--pair` | Used by `Pair-USB.ps1` during pairing. |
| `--auth` | Paired connection over USB. |
| `--wifi <private PC IPv4>` | Paired connection over Wi-Fi. |
| `--forget` | Removes the pairing from this PC. |

[Documentation index](README.md)
