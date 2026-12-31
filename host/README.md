# Windows host

The Windows host reads one local command per line. By default it opens no network listener. The optional [USB test](../scripts/README.md) starts it with `--usb` and binds TCP port 38471 only on IPv4 loopback.

## The Windows program

[ShieldBreaker.Desktop](ShieldBreaker.Desktop/Program.cs) runs the same Host without a console. An icon near the clock shows whether the tablet is connected: a lit side while connected, an empty side while waiting and amber with a square when the Host can't run. The release package has it as `host\ShieldBreaker.Desktop.exe`. From the repository root, run it with

```powershell
dotnet run --project host/ShieldBreaker.Desktop
```

Without a pairing the window says so and starts nothing. **Settings → Tablet → Pair** runs the steps and checks of [Pair-USB.ps1](../scripts/README.md), and the Host then starts by itself. The program and an authenticated console Host use the same lock, so only one of them runs. Exit the program before `--pair` or `--forget` when a pairing already exists.

The window shows the connection and the screen of the tablet. [ScreenDesk](ShieldBreaker.Host/Screen/ScreenDesk.cs) keeps that screen in `screen.json` and its permissions in step. [ScreenTiles](ShieldBreaker.Host/Desktop/ScreenTiles.cs) lays the pieces out as the app does, and the tests of both sides hold the same table. **Settings** has the Wi-Fi address, every permission with its description and a risk note, and the latest 1,000 log lines. Nothing of the log goes to the disk. `grants.json` keeps the permissions of the paired tablet. The log names a permission by the ID in the list, so no console command is needed.

**Settings** edits the configuration files with the readers and limits of the Host. **Save** replaces only the changed files, all or none, and starts the Host again. A file with an error, or one that changed since the window opened, is not overwritten.

The look is in [Look](ShieldBreaker.Desktop/Look/Glass.cs). It draws the same shapes, colors and typeface as the app, from the files in [design](../design/shapes.json). With a contrast theme of Windows it uses the colors of that theme, and without animations in the Windows settings every state appears at once. [GrantGroup](ShieldBreaker.Host/Desktop/GrantGroup.cs) puts each permission in its group.

Closing the window keeps the Host running. The menu of the icon has **Open**, **Block everything** and **Exit**. **Block everything**, or **Block all** in **Settings → Permissions**, removes every permission at once. **Exit** asks first while a task or an agent's turn runs. A second start shows the window of the first one.

**Start with Windows** starts off. It adds the value `ShieldBreaker` to `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, with the quoted path of the program and `--background`, which shows only the icon. It needs no administrator. A start from another folder moves the entry there.

### USB

While exactly one authorized USB device is connected, the program keeps `adb reverse tcp:38471 tcp:38471`. It checks every three seconds. It never replaces a mapping of the port that leads elsewhere, and on **Exit** it removes only a mapping that it made. A crash can leave the mapping until the cable is unplugged.

`adb.exe` comes from the file chosen with **Choose adb.exe**, or else from an absolute folder of `PATH`. The program runs it without a window, with separate arguments and a time limit of 10 seconds. `ANDROID_ADB_SERVER_PORT` applies when it is set. The serial of the tablet is never shown or logged.

### Wi-Fi

The **Wi-Fi** switch starts off. While it is on, the program listens on TCP 38472 on one private IPv4 address of a cable or wireless adapter, and only on a network that Windows marks as private. It prefers an adapter with a gateway, then a cable. Virtual adapters of Hyper-V, WSL, Docker, VirtualBox and VMware don't count, unless they have a gateway, as an external switch of Hyper-V does. The program follows a change of address or network type within a few seconds. It changes no firewall rule, so Windows may ask about the program on the first use, or block the connection until you allow it.

USB and Wi-Fi run at the same time with one paired session and one record of the action requests between them. A failure of one leaves the other running.

The program keeps the Wi-Fi switch and the chosen `adb.exe` in `%LOCALAPPDATA%\ShieldBreaker\desktop.json`. A file that isn't exactly `{"version":1,"wifi":...,"adb":...}` is ignored, and Wi-Fi stays off. The other configuration files are the ones of the console Host, read at the start of the program.

## Run from the repository root

Use Windows and the .NET 10 SDK.

```powershell
dotnet run --project host/ShieldBreaker.Host
```

| Command | Effect |
| --- | --- |
| `host.status` | Confirm that the command loop responds. |
| `host.connection` | Read the current listener and paired session state. |
| `host.uptime` | Show the time since this Host runtime started. |
| `host.window` | Show which process owns the window in front, after five seconds. |
| `host.exit` | Stop reading, print elapsed seconds and exit normally. |
| `dev.list` | Show the grants for developer tools and whether each is allowed. |
| `dev.allow <id>` | Allow one developer tool until the Host exits. |
| `dev.revoke <id>` | Block that developer tool again. |
| `workspace.list` | Show the registered [developer workspaces](#register-developer-workspaces). |
| `task.list` | Show the [configured tasks](#run-configured-tasks) and the latest run. |
| `task.output` | Show the end of the latest run's output. |
| `task.stop` | Stop the running process and everything it started. |
| `server.list` | Check the registered [local servers](#monitor-local-servers) and show their state. |

Command IDs ignore case and surrounding whitespace. A blank line does nothing. An unknown ID prints the available commands and leaves the session running. End of input also closes the session. The prompt appears only in an interactive terminal.

Try a scripted session in PowerShell.

```powershell
'host.status', 'host.uptime', 'host.exit' | dotnet run --project host/ShieldBreaker.Host
```

## Try action permissions

Run the Host without arguments. At the prompt, try these lines in order.

```text
action.list
action.test counter.increment
action.allow counter.increment
action.test counter.increment
action.test counter.reset
action.test counter.increment
action.revoke counter.increment
action.list
host.exit
```

The first test is blocked. After approval the counter reaches 1. Reset is still blocked, so the next increment reaches 2. Revoking the permission leaves both actions blocked. To try reset, allow `counter.reset` separately and test it before exiting.

Each Host process starts with its own [registry](ShieldBreaker.Host/ActionRegistry.cs), both actions blocked and a counter of zero. Anyone who controls the Host's standard input can change these permissions.

In `--auth` and `--wifi` mode, granting either counter action also makes it available to the paired tablet in a live session. Use the [tablet controls](../client/README.md#control-the-pc-counter) to run the action and watch the console for the result. A disconnect preserves the grant until you revoke it or exit. The tablet cannot change permissions. The plaintext test listener has no registry.

## Read the connection state

Type `host.connection` at any time. The default console reports **off**. The plaintext test listener reports **USB diagnostics only**. An authenticated listener reports **waiting on USB** or **waiting on Wi-Fi** until the Host writes its first authenticated heartbeat acknowledgement. It then reports **connected via USB** or **connected via Wi-Fi** until the session ends. A single verification leaves it waiting.

This local command reads the listener's last observed state without sending traffic. A silent link failure may take up to the next session deadline to detect. The Host cannot tell whether a disconnected tablet plans to retry.

## Keyboard shortcuts

Run the Windows Host in your normal desktop session with client 0.19.0 or later. Put **Select all** or **Find** on the screen in the Windows program, then connect the paired tablet.

| Shortcut | Grant in the Host console |
| --- | --- |
| Ctrl+A | `action.allow keyboard.selectall` |
| Ctrl+F | `action.allow keyboard.find` |

Bring the intended app to the foreground before tapping. The Host sends the fixed chord to the active Windows input stream and reports whether Windows accepted all four events. An elevated app can block input from a normal Host. Release any held modifiers and the letter key before tapping. Use `action.revoke` with the same action ID to revoke its grant. Grants expire when the Host exits.

## Media and volume keys

Use the Windows Host with client 0.24.0 or later and run it in your normal desktop session. Put a media key on the screen in the Windows program, then connect the paired tablet. Each key needs its own grant.

| Button | Grant in the Host console |
| --- | --- |
| PC play/pause | `action.allow media.playpause` |
| PC next track | `action.allow media.next` |
| PC previous track | `action.allow media.previous` |
| PC mute toggle | `action.allow media.mute` |
| PC volume up | `action.allow media.volumeup` |
| PC volume down | `action.allow media.volumedown` |

The Host sends the same key a media keyboard would. Windows decides which player receives a playback key, so no app needs to be in the foreground. The volume and mute keys act on the default output device, one step per tap. Mute is a toggle. The Host can't read the current volume, mute state or track. It reports only whether Windows accepted the key. It refuses a key you are already holding on the PC keyboard. An elevated foreground app can block input from a normal Host. Macros can use these action IDs as steps. Revoke a key using `action.revoke` with its action ID. Grants expire when the Host exits.

## Mouse and keyboard

The tablet moves the mouse with `dev.allow input.mouse` and types with `dev.allow input.keyboard`. [RemoteInput](ShieldBreaker.Host/RemoteInput.cs) sends relative movement and Unicode text to Windows, so the pointer speed of the user and any keyboard layout work. It refuses clicks and keys for a window of the Host itself, and everything but the pointer while Ctrl, Shift, Alt or the Windows key is held on the PC. A held button is released after two seconds without a pointer request. The log holds the number of typed characters only. See the [contract](../contracts/README.md#version-1--mouse-and-keyboard) and [how to use it](../docs/pc-actions.md#mouse-and-keyboard).

## Open Windows applications

Use the Windows Host with client 0.20.0 or later. Put **Notepad** or **Calculator** on the screen in the Windows program. Grant the matching action in the Host console before tapping.

| App | Grant in the Host console |
| --- | --- |
| Notepad | `action.allow app.notepad` |
| Calculator | `action.allow app.calculator` |

The Host starts the fixed Windows executable directly from the system directory. It passes no arguments. It reports whether Windows accepted the launch request. Revoke each app using `action.revoke` with its action ID. Grants expire when the Host exits.

## Open files and folders

Use the Windows Host with client 0.21.0 or later. The tablet offers four numbered targets. You choose what each one opens in `%LOCALAPPDATA%\ShieldBreaker\launch-targets.json`, which stays on this PC:

```json
{
  "version": 1,
  "targets": [
    { "slot": 1, "path": "C:\\Users\\you\\Documents\\Projects" },
    { "slot": 2, "path": "C:\\Users\\you\\Documents\\notes.txt" }
  ]
}
```

Use slots 1 to 4 and an absolute path to an existing local file or folder. The Host skips network paths, relative paths, alternate streams and paths that Windows would rewrite. It also skips programs, scripts, shortcuts, files without an extension and every extension in `PATHEXT`. Each skipped entry prints a warning, and the Host still starts. The Host reads the file at startup, so restart it after a change.

`action.list` shows each loaded slot with its path. Grant a slot with `action.allow open.slot1`. The tablet sends only the slot number. Before opening, the Host checks the target again, then asks Windows to open it with the default app or File Explorer. **Launch requested** means Windows accepted the request. Slots without a target stay blocked. Revoke a slot using `action.revoke`. Grants expire when the Host exits.

## Run authorized scripts

Use the Windows Host with client 0.22.0 or later. The tablet offers four numbered script slots. You pin each one in `%LOCALAPPDATA%\ShieldBreaker\authorized-scripts.json` with the script's absolute path and its SHA-256 hash:

```json
{
  "version": 1,
  "scripts": [
    { "slot": 1, "path": "C:\\Users\\you\\Scripts\\backup.ps1", "sha256": "<64 hex characters>" }
  ]
}
```

Get the hash using `Get-FileHash C:\Users\you\Scripts\backup.ps1`. Only local `.ps1`, `.bat` and `.cmd` files up to 1 MB are allowed. Batch paths can't contain `%`, `^`, `&`, `|`, `<`, `>` or `!`. PowerShell paths can't contain `[` or `]`. The Host skips entries with a missing file or a different hash, prints a warning, and still starts. It reads the file at startup, so restart it after a change. Editing a script changes its hash, so pin the new hash after each edit.

`action.list` shows each pinned slot with its path. Grant a slot using `action.allow script.slot1`. The tablet sends only the slot number. Before each run, the Host locks the file against writes, renames and deletes, then checks the hash again. It keeps the lock until the script exits. PowerShell scripts run with `powershell.exe -NoLogo -NoProfile -NonInteractive -File` and batch files with `cmd.exe /d /s /c` and a quoted path, without a window or extra arguments. The working folder is the script's folder. Your PowerShell execution policy still applies, and the Host never bypasses it.

Each slot runs once at a time. A tap while the slot is still running reports **Could not run**. When the script ends, the Host console prints its exit code. Its output is not captured or sent to the tablet. Revoke a slot using `action.revoke`. Grants expire when the Host exits.

## Run sequential macros

Use the Windows Host with client 0.23.0 or later. A macro chains actions this Host already defines, with optional pauses. The tablet offers four numbered macro slots. You define them in `%LOCALAPPDATA%\ShieldBreaker\macros.json`:

```json
{
  "version": 1,
  "macros": [
    { "slot": 1, "steps": [ { "action": "app.notepad" }, { "delayMs": 1500 }, { "action": "keyboard.selectall" } ] }
  ]
}
```

Each step is either an `action` ID from `action.list` or a `delayMs` pause from 50 to 10,000 milliseconds. A macro has 1 to 16 steps, at least one action, and at most 30 seconds of pauses in total. A macro can't call another macro. The Host skips a macro that uses an unknown action, prints a warning, and still starts. A macro can use file and folder target slots and script slots only if they loaded. The Host reads the file at startup, so restart it after a change.

`action.list` shows each macro with its steps. Grant the macro using `action.allow macro.slot1`, then grant every action it uses. A macro never runs an action you haven't granted. If a step isn't granted, the tablet shows **Could not run** and nothing runs.

The steps run on the Host in order, one macro at a time. The tablet shows **Macro started** right away, and the Host console prints each step's result. A step that is blocked or fails stops the macro. Revoking a step's grant during a pause stops the macro at that step. Revoke a macro using `action.revoke`. Grants expire when the Host exits.

### Conditional steps

A step can also be a condition with a `then` list and an optional `else` list:

```json
{ "if": { "running": "notepad" }, "then": [ { "action": "keyboard.selectall" } ], "else": [ { "action": "app.notepad" } ] }
```

The `if` object holds exactly one read-only check:

| Check | True when |
| --- | --- |
| `{ "running": "notepad" }` | A process with this name is running. Use the name without `.exe` or a folder. |
| `{ "foreground": "notepad" }` | A window of this process is in front on the PC. Use the name without `.exe`, as shown by `host.window`. Case is ignored. |
| `{ "exists": "C:\\Users\\you\\Reports" }` | This absolute local file or folder exists. Network paths are not allowed. |
| `{ "between": ["22:00", "06:30"] }` | The PC's local time is from the first value until just before the second. A window can cross midnight. |

The Host checks the condition when the macro reaches that step, after any earlier pauses. Then it runs one branch. Branches contain only actions and pauses, not other conditions. Steps and pauses in both branches count toward the 16-step and 30-second limits. You must grant every action in both branches before the macro can start, even though only one branch runs. The Host console prints each condition's result and which branch ran.

## Read the foreground window

Type `host.window`, then switch to the window you want to check. The Host waits five seconds, because the console is in front while you type, and prints `Foreground process: Notepad.` The wait blocks only the console. An existing tablet connection keeps working.

The Host reads only the name of the process that owns the window in front. It never reads window titles, which can show document names or messages. It never sends the process name to the tablet, and macro logs show only the name you configured. The Host prints **none** when Windows reports no window in front.

Some Microsoft Store apps, including Calculator, run inside a shared frame. For them the name is `ApplicationFrameHost`, so a condition can't tell those apps apart.

## Register developer workspaces

A workspace is a project folder with a short name. Later developer features will use this list instead of accepting a path from the tablet. You register workspaces in `%LOCALAPPDATA%\ShieldBreaker\workspaces.json`:

```json
{
  "version": 1,
  "workspaces": [
    { "name": "ShieldBreaker", "path": "C:\\Users\\you\\Projects\\shieldbreaker" }
  ]
}
```

Register up to 8 workspaces in a file of at most 16 KB. Each entry has only a `name` and a `path`:

- A name has 1 to 32 letters, digits, single spaces, dots, hyphens or underscores, and starts with a letter or digit. Names must differ by more than case.
- A path is an absolute path to an existing local folder. The Host skips drive roots, files, network paths, relative paths and paths that Windows would rewrite. Each folder can be registered once.

Each skipped entry prints a warning, and the Host still starts. The Host reads the file at startup, so restart it after a change.

`workspace.list` prints each name with its path. It checks the folders again and marks one that disappeared with `[missing]`. Registering a workspace opens nothing, runs nothing and grants nothing. The tablet can't read the names or paths.

## Select a project from the tablet

Using Android client 0.28.0 or later, connect a paired session and tap the piece **Project**. The list shows available workspace names in configuration order. The Host rechecks each folder when serving a project request. A folder that disappears drops from the list. If it was selected, the selection clears on the next project request.

The current selection belongs to the authenticated socket. Disconnecting clears it, including before automatic reconnection. The tablet receives names and selection status. Workspace paths remain on the Host, and selection grants no action permissions.

### Git status for a registered project

Run the Host with Git for Windows available through an absolute directory on the Host's PATH. Register the root of a working tree, including a linked worktree if needed. Select it on client 0.29.0 or later. Tap **Project → Git status** to query the branch and local changes.

The Host reads Git's machine-oriented status and keeps file names, paths and Git diagnostics on the PC. It disables optional index writes and lazy fetching. The query has a two-second time budget and excludes submodule changes. A repository with configured external clean or process filters reports Git status as unavailable for this query.

`core.autocrlf` is the one setting that the Host takes from your own Git configuration. Without it, every line of a file with Windows line endings would count as changed.

`dev.allow git.diff` lets the tablet open **View changes** from that dialog. It lists the staged and unstaged changes of tracked files and shows the diff of one file at a time. The Host runs `git diff` with external diff programs and text conversion off, under the same time budget. The tablet can ask only for a file of the latest list. File names and content leave the PC, so allow it only for projects whose content may appear on the tablet. The console never prints them.

### Open the selected project in VS Code

Select a project on the tablet and run `dev.allow vscode.open` in the Host console. The piece **Open in VS Code** then opens that folder on the PC. The tablet sends no path or argument.

The Host rechecks the folder and starts `Code.exe` from `%LOCALAPPDATA%\Programs\Microsoft VS Code` or, if it isn't there, from `%ProgramFiles%\Microsoft VS Code`. It doesn't search `PATH` or use a shell, so VS Code Insiders, portable copies and other locations aren't found. The folder is the only argument, and VS Code's Workspace Trust still applies. `VSCODE_*` and `ELECTRON_RUN_AS_NODE` variables aren't passed on, which matters when the Host runs in a VS Code terminal. `ELECTRON_NO_ATTACH_CONSOLE` is set, so VS Code doesn't write its log lines into the Host console. The Host doesn't wait for VS Code, so success means Windows started it, not that a window appeared.

## List Docker containers

The piece **Docker containers** can list the containers of the Docker Engine on this PC. Run `dev.allow docker.read` first. The grant lasts until the Host exits, and `dev.revoke docker.read` removes it.

The Host calls the Docker Engine API on the local `docker_engine` named pipe. It doesn't run `docker.exe`, ignores Docker contexts and `DOCKER_HOST`, and never connects to another machine. The Windows user needs the same access to the pipe as for the Docker CLI. The Host sends the short ID, name, image and state of up to 24 containers, running ones first. It reads at most 1 MiB from Docker within 1.5 seconds. `docker_unavailable` means that the pipe is missing or refused, or that the engine answered with a server error. Docker Desktop is never started for you.

## Start, stop and restart Docker containers

Run `dev.allow docker.control` to let the tablet start, stop or restart a container from its list. This grant is separate from `docker.read`, and `dev.revoke docker.control` removes it.

The Host accepts only a container that the latest list on that connection contained, then reads its state again. It can start a created or stopped container and stop or restart a running one. It answers the tablet at once and runs the operation in the background, one at a time for each container. The console shows the outcome with the container name, such as `Docker stop web: done.` It stops waiting after 60 seconds, so check Docker after that message. Revoking the grant doesn't cancel an operation that already started. The Host never creates, removes, kills or enters a container.

## Run configured tasks

The tablet can start commands that you list for a registered workspace in `%LOCALAPPDATA%\ShieldBreaker\workspace-tasks.json`:

```json
{
  "version": 1,
  "tasks": [
    { "workspace": "ShieldBreaker", "name": "Lint", "kind": "task", "program": "C:\\Program Files\\nodejs\\npm.cmd", "args": ["run", "lint"] }
  ]
}
```

The file holds at most 16 tasks, 8 per workspace, in at most 16 KB. Each entry has exactly these fields:

- `workspace` is a registered workspace name.
- `name` follows the workspace name rules and is unique in its workspace, ignoring case.
- `kind` is `task`, `test` or `build`.
- `program` is the absolute local path of an existing `.exe`, `.cmd` or `.bat`.
- `args` holds up to 16 strings of at most 256 characters without control characters.

The Host reads the file at startup, so restart it after a change. Each skipped entry prints a warning. A `.exe` receives `args` as they are. A `.cmd` or `.bat` runs through `cmd.exe /d /s /c`, so its path and arguments can't contain `%`, `^`, `&`, `|`, `<`, `>`, `!` or quotes. The Host expands no variables and uses no other shell.

Allow runs with `dev.allow task.run`. On the tablet, select the project and tap the piece **Run a task**. The process starts in that project's folder, after the Host checks the folder and the program again. It has no window, its standard input is closed and it inherits the Host's environment. A listed command runs code from the project, as it would in your terminal.

Only one run is active at a time for the whole Host. After 30 minutes the Host stops the process and everything it started. `task.stop` and a Host exit do the same. A process that a finished command leaves behind, such as a build server, keeps running. The Host keeps the last 64 KiB of output in memory for `task.output` and never writes it to disk. The tablet can read it only with the [`log.read` grant](#read-the-output-on-the-tablet). Output is read as UTF-8, so accented text from programs that use another code page can show replacement characters.

### Run tests

Give an entry `"kind": "test"` to list it under the piece **Run tests** instead, and allow it with `dev.allow test.run`. It runs under the same rules, limits and console commands as tasks, and only one run of any kind is active at a time. Exit code 0 means passed. The Host reads no reports.

### Run builds

Give an entry `"kind": "build"` to list it under the piece **Run a build** instead, and allow it with `dev.allow build.run`. It runs under the same rules, limits and console commands as tasks, and only one run of any kind is active at a time. Exit code 0 means passed. The Host reads no reports.

### Read the output on the tablet

`dev.allow log.read` lets the tablet follow the output of the latest run under the piece **Run output**, while the project of that run is selected. Output can contain paths, tokens or other private text, so this grant starts blocked and is separate from the grants that start runs. `dev.revoke log.read` ends it at the next request. The console prints one line when the tablet starts to read a run.

The Host drops control characters. Color codes from a program can leave text such as `[31m` behind. The tablet starts at most 16 KiB before the end of the output.

## WSL distributions

In a paired session, tap the piece **WSL** on the tablet. Listing and opening each need a grant:

| Tablet | Grant in the Host console |
| --- | --- |
| List the distributions | `dev.allow wsl.read` |
| Open a terminal for one | `dev.allow wsl.open` |

The Host reads the names, the WSL version and the default distribution of the current Windows user from `HKCU\Software\Microsoft\Windows\CurrentVersion\Lxss`. It asks `%SystemRoot%\System32\wsl.exe --list --running --quiet` which ones are running, with a time limit of 1.5 seconds. Listing doesn't start a distribution. If the check fails, the tablet shows an error instead of a state. The list holds up to 16 distributions, the default first. It hides `docker-desktop` and `docker-desktop-data`, which Docker Desktop uses internally. A name longer than 64 characters, with control characters or with a leading hyphen is skipped with a console note.

Opening starts the distribution in a new console window on the PC with `wsl.exe --distribution <name> --cd <folder>`. The folder is the selected project's folder, or the Linux home folder without one. The tablet sends only the name, and the Host matches it against the registry again. **Opening** on the tablet means Windows started `wsl.exe`. An error from WSL itself appears only in that window. The `--cd` option needs a current WSL release.

## Monitor local servers

The tablet can show whether your development servers on this PC are answering. You list them in `%LOCALAPPDATA%\ShieldBreaker\local-servers.json`:

```json
{
  "version": 1,
  "servers": [
    { "name": "Web app", "port": 5173 },
    { "name": "API", "port": 8080, "health": "/health" }
  ]
}
```

Register up to 8 servers in a file of at most 16 KB. Each entry has a `name`, a `port` and an optional `health` path, and no other fields:

- A name follows the workspace rules: 1 to 32 letters, digits, single spaces, dots, hyphens or underscores, starting with a letter or digit. Names must differ by more than case.
- A port is a whole number from 1 to 65535.
- A health path starts with one `/` and has at most 128 characters. It can use letters, digits, `-._~!$&'()*+,;=:@/?` and `%` escapes. Fragments and backslashes are refused.

Each skipped entry prints a warning, and the Host still starts. The Host reads the file at startup, so restart it after a change.

There is no host field. The Host connects only to this PC, at 127.0.0.1 and then ::1, so a server that listens only on another address of the PC shows as down.

| State | Without `health` | With `health` |
| --- | --- | --- |
| up | The port accepts a TCP connection. | The GET returns a 2xx or 3xx status. |
| down | Neither address accepts. | Neither address accepts. |
| unhealthy | Not used. | The port accepts, but the reply has another status, is not valid HTTP or comes too late. |

The health check is one plain HTTP GET with `Host: localhost:<port>`. It uses no proxy, cookies or credentials, follows no redirect and reads only the headers. HTTPS is not supported: a health path on an HTTPS port shows as unhealthy, so register that server without `health`.

The checks run in parallel within 1.2 seconds. Each address gets 400 ms to accept, because Windows takes about two seconds to refuse a closed port. The latency is the time to connect, plus the time to receive the headers when there is a health path.

`server.list` shows each name, port, health path and current state on the console. The tablet receives names, states and latencies only. Listing a server is the opt-in, so the tablet needs no `dev.allow` grant. ShieldBreaker never starts or stops these servers.

## AI agents

List up to four agent programs in `%LOCALAPPDATA%\ShieldBreaker\agents.json` and restart the Host. Without this file the Host starts no agent.

```json
{
  "version": 1,
  "agents": [
    { "name": "Codex", "kind": "codex", "program": "C:\\Tools\\codex.exe", "access": "read" },
    { "name": "Claude", "kind": "claude_code", "program": "C:\\Tools\\claude.exe", "access": "write" }
  ]
}
```

- `kind` is `codex` or `claude_code`. This version has an adapter for both.
- `program` is a local `.exe` path. Batch files, scripts and network paths are refused.
- `access` limits what the agent may do without an approval. `read` asks before every change. `write` lets it edit files in the project folder.

`agent.list` shows the agents and the state of their sessions. It never shows what was written in them. `dev.allow agent.read` lets the tablet list the names and kinds under **Agents → Work with an agent**. The program path stays on the Host.

`agent.read` also lets the tablet see the titles of an agent's saved sessions in the selected project. A title can quote the conversation. `dev.allow agent.prompt` lets the tablet continue one of these sessions.

The agent uses its own sign-in and its own settings on this PC. The Host doesn't read or store its credentials.

`dev.allow agent.prompt` lets the tablet start a session and send prompts. A prompt goes to the agent's standard input only. The console shows one line per accepted prompt, with the agent and the project but never the text. A new session leaves the earlier ones alone.

An agent can have several sessions in a project. At most four run at a time, and the Host keeps eight, ended ones included. When a ninth starts, the ended session used longest ago leaves. `agent.read` lets the tablet list all of them under **Agents**, with their project and the first line of their first prompt. That line never reaches the console. Continuing a saved session that is already open returns to it. Two sessions with `write` access in one project can change the same file.

With `agent.read`, the tablet also follows what a session does: the prompts, the answers, the commands and the errors. These events can hold private text, such as file names and code. The Host keeps the latest 400 of each session in memory only, and the console shows one line when the tablet starts to read a session.

The same grant covers the state of a session, such as working or idle, and how its latest turn ended.

It also covers the files that the agent changed, with their diffs, which hold file content. The Host takes them from what the agent reports, not from Git or the disk. Changes made by terminal commands or by other programs are missing. Each session keeps its newest 50 changes and at most 512 KB of text in memory, and a diff is cut after 64 KB. The console shows one line when the tablet opens a diff, without the path.

It also covers notices. While connected, the tablet asks which sessions finished a turn, failed, ended on their own or ask for an approval, and shows a banner. A notice holds the kind, the agent and project names and the session number, never what was written. The Host keeps the latest 32 in memory and prints nothing about them.

`dev.allow agent.cancel` lets the tablet stop a running turn and end a session that does nothing, and `agent.stop` in the console stops every running turn without a grant. The Host asks the agent to stop and keeps the session for the next prompt. An agent that still works 10 seconds later loses its session, and the Host ends its program. Changes that the agent already made stay.

### Approvals

`dev.allow agent.approve` lets the tablet allow or decline what an agent asks to do. It starts blocked, and without it the Host declines every request at once. The tablet also needs `agent.read` to see a request. Allow only what you would run on this PC yourself.

A request waits for an answer for 5 minutes, and then the Host declines it. Up to 8 requests of a session wait, oldest first. The Host also declines a request that it can't show whole on the tablet, such as a very large file or command, or one with something that the Host doesn't know. The session's events say why. The end of the turn, **Stop** and the end of the session close every request.

After `dev.revoke agent.approve`, the waiting requests are declined at the next request of the tablet or when they expire. An answer covers one action once. The Host never accepts an action for the whole session and never changes the agent's rules.

The tablet shows the command or the change itself. Control, invisible and direction characters appear as `\uXXXX`, so that nothing hides or reorders the text. The agent's own reason is shown apart and is not a part of the command. The console shows one line per answer, with the agent, the project and the decision, never the text.

### Codex

Set `program` to `codex.exe` and sign in to Codex on the PC first. For each session, the Host runs `codex.exe app-server` in the project folder and talks to it over its standard input and output. The protocol was checked with Codex 0.180.0.

To list saved sessions, the Host starts a second `codex.exe app-server` for at most 10 seconds. It asks for up to 10 conversations of the project folder, including those from the Codex command line and VS Code, and closes it.

A `read` agent runs in the `read-only` sandbox and a `write` agent in `workspace-write`. Codex asks for approval when it needs more, and the tablet can answer it, as described in [Approvals](#approvals). A command shows its text, its folder when that is not the project, and any network access or extra permissions. A file change shows each path and diff. The Host declines a change that also asks to write in a folder until the session ends, because that allows more than one action. The Host never turns approvals off and never gives full access. Subagents can't ask for anything. Questions and other requests of Codex are answered as not supported. When a turn is interrupted, the Host also asks Codex to end the commands that still run.

### Claude Code

A `claude_code` agent is the `claude.exe` of Claude Code, installed and signed in on this PC. The adapter was written for version 2.1.332. The Host runs one process without a window for each conversation, in the project folder, and exchanges JSON lines with it. `access` chooses the permission mode: `read` is `manual` and `write` is `acceptEdits`. The Host never uses `bypassPermissions`, `auto` or `dontAsk`.

When Claude Code asks before a tool, the tablet can answer, as described in [Approvals](#approvals). `Edit`, `MultiEdit` and `Write` show the path with the old and new text. Every other tool shows its whole input. Your Claude Code settings can still allow tools without asking, so check them.

Claude Code has no command that lists conversations, and the Host doesn't read its files. So only the conversations that this Host opened can be continued, after their first completed turn. `%LOCALAPPDATA%\ShieldBreaker\claude-sessions.json` keeps the ID, project folder and time of up to 10 per project and 80 in total, never what was written. Delete the file to empty the list.

## Contextual pages

Create `%LOCALAPPDATA%\ShieldBreaker\profiles.json` on the Windows PC and restart the authenticated Host. For example:

```json
{"version":1,"profiles":[{"process":"notepad","profile":"Escrita"}]}
```

Use the process name printed by `host.window` without an `.exe` suffix. Match the profile label to a page of the screen. A process gets one rule, with case-insensitive matching and up to 16 rules total. Labels can contain up to 32 letters, digits, spaces, dots, underscores and hyphens, starting with a letter or digit.

The Host reads the foreground window only when an authenticated tablet requests contextual state. It returns the configured label or null. The process name and window details stay on the PC. The profile changes the page that the tablet shows and grants no action permissions.

## Share Host uptime

After the first paired heartbeat the tablet can read the [Host snapshot](../contracts/README.md). The server takes the transport from the listener and reads the same monotonic runtime as `host.uptime`. It sends a complete sample on demand without calling the console dispatcher. The tablet may display a slightly older sample than a console query. A restart creates a fresh runtime.

## The toolkit for Claude

`ShieldBreaker.Host.exe --toolkit` is a local server of the Model Context Protocol over standard input and output. Its client starts it and ends it. It has four tools: `screen_read`, `screen_options`, `screen_write` and `screen_undo`.

It holds nothing itself. [ScreenPipe](ShieldBreaker.Host/Toolkit/ScreenPipe.cs) carries each request to the running Windows program, through a pipe that only the same Windows user can open and that refuses a logon over the network. The console Host has no pipe. Both sides must run with the same rights, so a program that runs as administrator does not answer a client that does not. While a client keeps the toolkit open, Windows can refuse to replace `ShieldBreaker.Host.exe` in an update.

## Pairing modes

Use the [USB scripts](../scripts/README.md) on Windows. The Host accepts one enrolled tablet per Windows user. The `--pair` mode reads the public client fingerprint from standard input and prints the public Host fingerprint for the script. The `--auth` mode requires both certificates before it reads a protocol frame. The separate `--usb` diagnostic stays unauthenticated. Both listeners bind only to IPv4 loopback on TCP 38471.

[PairingStore](ShieldBreaker.Host/Pairing.cs) keeps the Host key in Windows CNG. The public certificate and client fingerprint live in `%LOCALAPPDATA%\ShieldBreaker\USB\pairing.json`. Stop the authenticated Host before using `--forget` to remove this record and key. Never commit local pairing files.

## Wi-Fi verification

Start the [Wi-Fi launcher](../scripts/README.md) or run the Host with `--wifi <private PC IPv4>`. This mode requires the existing USB pairing and binds only the selected local address on TCP 38472. It rejects wildcard, public and loopback addresses. Only a v1 hello or heartbeat can start an exchange after mutual TLS. The listener cannot enroll devices, discover peers or forward console commands.

## Build and test

```powershell
dotnet build host/ShieldBreaker.slnx -c Release
dotnet test host/ShieldBreaker.slnx -c Release --no-build
```

The first test build restores xUnit and the test runner from NuGet. The Host itself uses only .NET. To build a standalone Windows x64 executable, run the following command and open the publish directory printed by the SDK.

```powershell
dotnet publish host/ShieldBreaker.Host -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

## How a command runs

1. [Program](ShieldBreaker.Host/Program.cs) creates one [runtime](ShieldBreaker.Host/HostRuntime.cs) for the process and shares it with the command handler and session.
2. [ConsoleSession](ShieldBreaker.Host/ConsoleSession.cs) reads text and sends one line to the [dispatcher](ShieldBreaker.Host/Commands/CommandDispatcher.cs).
3. Each [handler](ShieldBreaker.Host/Commands/ICommandHandler.cs) supplies a domain and a map of actions. The dispatcher builds its help and lookup table from the same registrations. Duplicate IDs fail during startup.
4. [HostCommands](ShieldBreaker.Host/Commands/HostCommands.cs) returns a [result](ShieldBreaker.Host/Commands/CommandResult.cs). The session prints any message and honors the exit flag.

The [probe server](ShieldBreaker.Host/ProbeServer.cs) serves one paired session at a time, also across the USB and Wi-Fi listeners of the program. The Host remembers the latest 4,096 action request IDs and refuses a repeat of them. Paired handshakes run side by side, at most eight at once, so a peer that stays silent can't keep the tablet out. Past that limit, the Host closes the oldest connection of the address that holds the most. The unpaired diagnostic handles one connection at a time. The first exchange has three seconds for plaintext USB or eight seconds including TLS. [ProbeProtocol](ShieldBreaker.Host/ProbeProtocol.cs) checks the [v1 contract](../contracts/README.md) and returns a matching acknowledgement. A paired heartbeat opens the session. Further heartbeats, state requests and counter requests keep it open. Each reply allows 15 seconds for the next exchange. Invalid messages get no reply. Stop a session with **Disconnect** before running other checks. The listener has no access to the command dispatcher. Keep `host.exit` local.

Each listener keeps up to 64 installation IDs in memory. New IDs get sequential device numbers. Existing IDs retain their numbers even when the list is full. Further new IDs get no reply. Closing the Host discards the list. A device number grants no permissions.

[Project overview](../README.md)
