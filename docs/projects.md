# Projects and developer tools

Register your project folders on the PC. Then check Git, open VS Code, run your own commands and read their output from the tablet. You can also watch local servers, control Docker containers and open a WSL terminal.

The tablet sends only names and fixed choices. It never sends a path, a program or an argument.

## Add a project

1. In the [Windows program](program.md#settings), choose **Settings → Projects → Add** and pick the folder. Choose **Save**.
2. Put the pieces that you use, such as **Project** and **Review code**, on [your screen](deck.md).
3. On the tablet, tap **Project** and choose the name.

You can also write [workspaces.json](configuration.md#workspacesjson) yourself and restart the Host.

A piece that needs a project asks for one first. **Project** needs a paired session. The selection ends when the session ends, for example when you leave the app. **Clear selection** removes it. Choosing a project opens nothing and runs nothing.

## Check Git status

Tap **Project**, then **Git status**. It shows the branch and how many entries are staged, modified, untracked or in conflict. **Refresh** reads it again. No permission is needed for this summary, and file names stay on the PC.

The folder must be the root of the repository, the one that holds `.git`. Git must be on the `PATH` of the Host. The Host ignores submodules and your global and system Git settings, except `core.autocrlf`. It can't report a repository that has a clean or process filter in its settings.

## See what changed

1. Allow `git.diff` in the [Windows program](program.md), or type `dev.allow git.diff` in the Host console. A diff can hold secrets from your files, so this has its own permission.
2. Tap the piece **Review code**, or **View changes** in the Git status dialog.
3. Tap a file to see its diff. **Back** returns one screen.

A file with staged and unstaged edits appears twice. Added lines start with `+` and are green. Removed lines start with `-` and are amber. A renamed file appears as one deleted and one added file. Untracked files, conflicts, submodules, symbolic links and the lines of binary files are not shown. The list has up to 200 files and says when more exist. A diff is cut at 64 KB. The tablet can only look: it can't stage, commit or discard anything.

## The developer tools

Each developer tool is a piece of the group **Code**. Put the ones that you use on [your screen](deck.md). They are dimmed while disconnected. Placing a piece allows what it needs. A blocked one shows a lock until you allow it in the [Windows program](program.md), or with `dev.allow` in the Host console. `dev.list` shows all of them there.

| Tool | Permission | Needs a selected project |
| --- | --- | --- |
| **Open in VS Code** | `vscode.open` | Yes |
| **Docker containers** | `docker.read`, and `docker.control` to act | No |
| **Run a task** | `task.run` to run | Yes |
| **Run tests** | `test.run` to run | Yes |
| **Run a build** | `build.run` to run | Yes |
| **Run output** | `log.read` | Yes |
| **WSL** | `wsl.read`, and `wsl.open` to open | No |
| **Local servers** | None | No |
| **AI agents** and the sessions in **Agents** | See [AI agents](agents.md) | **AI agents** only |

The dialogs of these tools ignore a tap on a spot that another app covers.

## Open a project in VS Code

Choose a project and tap **Open in VS Code**. VS Code opens the folder on the PC. It must be installed in its default folder, for your user or for all users.

## Run tasks, tests and builds

1. In the Windows program, choose **Settings → Tasks → Add**. Each task has a project, a name, a kind, a program and its arguments, one in each line. Choose **Save**. You can also write [workspace-tasks.json](configuration.md#workspace-tasksjson) yourself.
2. Allow what you want: `dev.allow task.run`, `dev.allow test.run` or `dev.allow build.run`.
3. Choose a project and tap **Run a task**, **Run tests** or **Run a build**.
4. Choose a name and confirm with **Run**.

The status dialog shows whether the run succeeded, failed, was stopped or still runs. **Refresh** asks again. **Last result** opens the latest run of the project.

- Only one run at a time, in all projects.
- The Host stops a run after 30 minutes. `task.stop` or closing the Host stops it too.
- A run can't ask for input.
- A command runs with your rights and uses the settings of the project folder. List only commands that you would run yourself.

## Read the output

Allow `log.read`, then tap **Output** in the status dialog, or the piece **Run output**. The tablet shows the end of the output and keeps reading while the run goes on. Output can hold private text.

The Host keeps the last 64 KB of the latest run, in memory only. In the console, `task.output` shows its end.

## Watch local servers

Add the servers under **Settings → Servers and agents** in the Windows program, or write [local-servers.json](configuration.md#local-serversjson) yourself. Then tap the piece **Local servers**. Each server shows **Up**, **Unhealthy** or **Down**. The list checks again while it is open, and **Refresh** checks now.

The Host checks only this PC. Without a `health` path, a server is up when it accepts a connection. With one, it is up when plain HTTP answers with a success or redirect status. A server with a `health` path that speaks only HTTPS shows as unhealthy. `server.list` gives the same states in the console.

## Control Docker containers

Use Docker Desktop or another engine on the default local pipe. The Host does not follow Docker contexts or `DOCKER_HOST`.

1. Allow `docker.read` and tap the piece **Docker containers**. Running containers come first. A long list is cut and says so.
2. To act, also allow `docker.control`. Tap a container. A created or stopped one offers **Start**. A running one offers **Stop** and **Restart**.
3. Confirm. The PC runs the action in the background. Tap **Refresh** to see the new state.

The container control has not been verified with a real container on hardware yet.

## Open a WSL terminal

Allow `wsl.read` and tap the piece **WSL** to see your distributions, up to 16. The ones of Docker Desktop are hidden. To open one, also allow `wsl.open`, tap it and confirm with **Open**. A terminal opens on the PC and starts the distribution. It starts in the folder of the selected project, or in the Linux home folder without one. Starting in the project folder needs a current version of WSL.

Opening a WSL terminal from the tablet has not been verified on hardware yet.

[Documentation index](README.md)
