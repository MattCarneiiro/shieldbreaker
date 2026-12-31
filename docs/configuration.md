# Configuration files

The settings of the Host are small JSON files in `%LOCALAPPDATA%\ShieldBreaker`. The [Windows program](program.md#settings) writes most of them for you. This page is for writing them yourself, and for `macros.json` and `profiles.json`, which have no editor yet. To open the folder, run this in PowerShell.

```powershell
New-Item -ItemType Directory -Force "$env:LOCALAPPDATA\ShieldBreaker" | Out-Null; explorer "$env:LOCALAPPDATA\ShieldBreaker"
```

## Rules for every file you write

- The Host reads each file when it starts. After a change, choose **Settings → Macros and pages → Apply files** in the Windows program, or restart the Host.
- Each file has `"version": 1` and one list, with no other field. Comments and repeated fields are not allowed.
- Write `\\` for each `\` in a path.
- Paths are absolute local paths of at most 260 characters. Network paths are refused.
- The settings window does not change a file with an error. It shows the error and opens the file.
- A file over its size limit, or one that is not valid JSON, is ignored. A bad entry is skipped. The Host prints a warning and still starts.

Names of projects, tasks, servers and agents have 1 to 32 letters, digits, single spaces, dots, hyphens or underscores. They start with a letter or digit and don't end with a space. Names in one list must differ by more than case.

## launch-targets.json

Files and folders for the **Open PC target** buttons. At most 16 KB.

```json
{
  "version": 1,
  "targets": [
    { "slot": 1, "path": "C:\\Users\\you\\Documents\\Projects" },
    { "slot": 2, "path": "C:\\Users\\you\\Documents\\notes.txt" }
  ]
}
```

- `slot` is 1 to 4, each used once.
- `path` is an existing file or folder. Programs, scripts, shortcuts, files without an extension and the extensions in `PATHEXT` are refused.

## authorized-scripts.json

Scripts for the **Run PC script** buttons. At most 16 KB.

```json
{
  "version": 1,
  "scripts": [
    { "slot": 1, "path": "C:\\Users\\you\\Scripts\\backup.ps1", "sha256": "0000000000000000000000000000000000000000000000000000000000000000" }
  ]
}
```

- `slot` is 1 to 4, each used once.
- `path` is a `.ps1`, `.bat` or `.cmd` file of at most 1 MB. A `.ps1` path can't contain `[` or `]`. A `.bat` or `.cmd` path can't contain `%`, `^`, `&`, `|`, `<`, `>`, `!` or quotes.
- `sha256` is the hash of the file. Replace the zeros with yours.

```powershell
Get-FileHash C:\Users\you\Scripts\backup.ps1
```

The Host also checks the hash before each run. After you edit a script, pin the new hash and restart the Host.

## macros.json

Steps for the **Run PC macro** buttons. At most 16 KB.

```json
{
  "version": 1,
  "macros": [
    {
      "slot": 1,
      "name": "Start the day",
      "steps": [
        { "if": { "running": "notepad" }, "then": [ { "action": "keyboard.selectall" } ], "else": [ { "action": "app.notepad" } ] },
        { "delayMs": 1500 },
        { "action": "media.playpause" }
      ]
    }
  ]
}
```

- `slot` is 1 to 4, each used once.
- `name` is optional, 1 to 32 characters. The tablet shows it on the button of the allowed macro. Changing it keeps the permission.
- A step is `action`, `delayMs` or a condition. Action IDs are in the [console reference](console.md#action-grants). A macro can't call a macro.
- `delayMs` is 50 to 10000. All pauses add up to at most 30000.
- A macro has 1 to 16 steps and at least one action. Steps and pauses in both branches count.
- A condition has `if`, `then` and an optional `else`. Branches hold only actions and pauses.

| `if` | True when |
| --- | --- |
| `{ "running": "notepad" }` | A process with this name runs. No `.exe`. |
| `{ "foreground": "notepad" }` | A window of this process is in front. No `.exe`. |
| `{ "exists": "C:\\Users\\you\\Reports" }` | This local file or folder exists. |
| `{ "between": ["22:00", "06:30"] }` | The PC time is from the first value until just before the second. It can cross midnight. |

A macro that names an unknown action is skipped. That includes a target or script slot that did not load.

## workspaces.json

Your project folders. At most 8 entries and 16 KB.

```json
{
  "version": 1,
  "workspaces": [
    { "name": "MyProject", "path": "C:\\Users\\you\\Projects\\my-project" }
  ]
}
```

- `name` follows the name rules above.
- `path` is an existing folder, not a drive root. Each folder is listed once.

## workspace-tasks.json

Commands the tablet may run in a project. At most 16 entries, 8 per project, and 16 KB.

```json
{
  "version": 1,
  "tasks": [
    { "workspace": "MyProject", "name": "Lint", "kind": "task", "program": "C:\\Program Files\\nodejs\\npm.cmd", "args": ["run", "lint"] },
    { "workspace": "MyProject", "name": "Unit", "kind": "test", "program": "C:\\Program Files\\nodejs\\npm.cmd", "args": ["test"] },
    { "workspace": "MyProject", "name": "Release", "kind": "build", "program": "C:\\Program Files\\dotnet\\dotnet.exe", "args": ["build", "-c", "Release"] }
  ]
}
```

Each entry has exactly these five fields.

- `workspace` is a name from `workspaces.json`.
- `name` is unique in its project.
- `kind` is `task`, `test` or `build`.
- `program` is an existing `.exe`, `.cmd` or `.bat`.
- `args` has at most 16 strings of at most 256 characters, without control characters. For a `.cmd` or `.bat`, the path and arguments can't contain `%`, `^`, `&`, `|`, `<`, `>`, `!` or quotes.

## local-servers.json

Development servers on this PC to watch. At most 8 entries and 16 KB.

```json
{
  "version": 1,
  "servers": [
    { "name": "Web app", "port": 5173 },
    { "name": "API", "port": 8080, "health": "/health" }
  ]
}
```

- `port` is 1 to 65535. The Host checks only this PC.
- `health` is optional. It starts with one `/`, has at most 128 URL characters and no fragment or backslash. The check uses plain HTTP, not HTTPS.

## agents.json

Agent programs. At most 4 entries and 16 KB.

```json
{
  "version": 1,
  "agents": [
    { "name": "Codex", "kind": "codex", "program": "C:\\Tools\\codex.exe", "access": "read" },
    { "name": "Claude", "kind": "claude_code", "program": "C:\\Tools\\claude.exe", "access": "write" }
  ]
}
```

- `kind` is `codex` or `claude_code`.
- `program` is an existing `.exe`.
- `access` is `read` or `write`. It sets what the agent may do without asking. With `read` it asks before a change. With `write` it may edit project files. The agent's own settings can allow more.

## profiles.json

Pages that the tablet shows [while a program is in front](deck.md#pages-that-follow-a-program). At most 16 rules and 8 KB. The Host reads it only in paired modes, over USB or Wi-Fi.

```json
{
  "version": 1,
  "profiles": [
    { "process": "notepad", "profile": "Writing" }
  ]
}
```

- `process` is the name that `host.window` prints, without `.exe`. Each process has one rule. Case is ignored.
- `profile` is the name of a page of your screen, up to 32 letters, digits, spaces, dots, underscores or hyphens. It starts with a letter or digit.

## Files the Host writes

Don't edit these.

| File | Content | When the Host reads it |
| --- | --- | --- |
| `claude-sessions.json` | ID, project folder and time of up to 10 Claude Code conversations per project and 80 in total. No text. Delete it to empty the list. | When the tablet lists saved sessions, and when it saves or removes one. |
| `desktop.json` | Whether Wi-Fi is on in the Windows program, and the path of `adb.exe`. | When the Windows program starts. |
| `grants.json` | The permissions that you allowed in the Windows program, for the paired tablet, with a fingerprint of each slot. Delete it while the program is closed to block everything. | When the Windows program starts the Host. |
| `screen.json` | The screen of the tablet: pages, pieces and names. A file that is not valid is kept as `screen.json.invalid`, and the screen is empty. | When the Host starts. |
| `USB\pairing.json` | The Host's public certificate and the tablet's fingerprint. The private key stays in Windows. | When a paired mode starts, and during pairing. |
| `USB\pairing.lock` | Stops two Host processes from using the pairing at once. | When a paired mode, `--pair` or `--forget` starts. |

[Documentation index](README.md)
