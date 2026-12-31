# Changelog

## Unreleased

- Added Portuguese of Brazil to the app on the tablet. The app follows the language of Android and stays in English otherwise. Saved pages and the layout file are the same in both, and a page may now have the name that Home has in another language. The Windows program stays in English (U-011).
- Added **Programs** to the tablet: every program of the Start menu of the PC, with a search and pinned favourites, and one tap opens it on the PC. It needs the new permission `app.open`, which starts blocked. The tablet gets a short id and a name for each program, never a path (U-006).
- Added a volume bar that shows and sets the real volume of the PC, with its own permission, `media.level`, and the group **This PC** with lock, screen off, show desktop, task view, screenshot and sleep. Sleep asks on the tablet first. The app needs the Host of the same version (U-007).
- Added the state of the PC to the tablet: processor, memory, the disk of Windows, battery and uptime, as gauges at the end of **Control** and as the widget **PC load** for any page. It has its own permission, `pc.status`, is read only while it is on the screen, and needs the PC program of the same version (U-010).
- Added the mouse and the keyboard of the PC to the tablet: a surface that moves, clicks and scrolls, a field that sends text, and pieces for the usual keys. Each has its own permission, `input.mouse` and `input.keyboard`, and neither can use the windows of ShieldBreaker (U-005).
- Made every answer of the PC arrive about 40 ms sooner. The Host sends it in one piece, and neither side holds small messages back (U-005).
- Hid the places of the app while the keyboard of the tablet is open, because they overlapped in landscape. Turning the tablet no longer opens the keyboard (U-005).
- Gave ShieldBreaker its own look on the tablet and on Windows: a matte shell that breaks open and shows the glass and the light under it, with its own icons and typeface. The app now has the places Home, Control, Projects and Agents, and a **+** button with a catalogue for your pages. Every piece answers a touch at once and shows when it waits for the PC. The Windows program shows the connection, switches for the permissions in groups, and the same look in its settings, messages and icon. Saved pages, permissions and the layout file stay as they were (UI-009).
- Added a settings window to the Windows program. It pairs and forgets the tablet, edits projects, tasks, slots, servers and agents, and applies the changes without a restart of the program (U-004).
- Added automatic connection on the tablet: after **Connect**, the app connects over USB or Wi-Fi each time it is on the screen and selects the last project again, until you tap **Disconnect** (U-003).
- Added `grants.json`, where the Windows program keeps the grants of the paired tablet until the user removes them. A slot grant ends when its file, script or macro changes (U-002).
- Changed the messages on the tablet that named console commands. They now name the permission to allow on the PC (EP-U).
- Added the Windows program with an icon near the clock: connection, permissions and recent log in a window, start with Windows, and USB and Wi-Fi without scripts. The Host no longer refuses actions after 4,096 requests (U-001).

## 0.1.0

- Fixed pairing from a PowerShell window that uses UTF-8, and the steps to start the pairing again with the release (REL-001).
- Added a release package with the Host, the app and the start scripts, and `scripts/Build-Release.ps1` to build it. The app version starts again at 0.1.0 (REL-001).
- Added the staged and unstaged changes of the selected project to the tablet, with the diff of each file and the `git.diff` grant. Git status now follows the `core.autocrlf` setting of the PC (DEV-004).
- Added WPA3 networks and a restarted tablet to the troubleshooting page, and made the test of the task time limit independent of the speed of the PC (QA-005).
- Added the user documentation in `docs/`, from installation to troubleshooting, with a Host test for its configuration examples, commands and permissions (QA-006).
- Hardened the Host and the tablet after a security review: a peer without the pairing can't block the tablet, listed scripts and targets can't be replaced by a file with a similar name, direction marks show as escapes and developer dialogs ignore covered taps (QA-003).
- Added integration and contract tests for the Host and the client, and `scripts/Test-All.ps1` to run every test (QA-001).
- Added reviewing, allowing and declining the approval requests of an agent from the tablet, with the `agent.approve` grant (AI-013).
- Added the files that an agent changed in a session, with the diff of each one, to the tablet (AI-012).
- Added a banner on the tablet for an agent that finished, failed or ended while its session is not on the screen (AI-011).
- Added several agent sessions per project, with a list on the tablet to open or end them (AI-010).
- Added a list of the Claude Code conversations that the Host opened, so they can be continued (AI-009).
- Added a Claude Code adapter to the Host, so a configured `claude_code` agent is available (AI-008).
- Added stopping a running agent turn from the tablet, with the `agent.cancel` grant, and from the Host console (AI-007).
- Added the state of an agent session and a way back to it on the tablet (AI-006).
- Added the live events of an agent session to the tablet (AI-005).
- Added starting an agent session from the tablet with a prompt, with the `agent.prompt` grant (AI-004).
- Added listing and continuing the saved Codex sessions of the selected project from the tablet, with the `agent.prompt` grant (AI-003).
- Added the Codex adapter to the Host, which runs conversations of the Codex app server with the access of the configured agent (AI-002).
- Added owner-configured AI agents to the Host and their list to the tablet, with the `agent.read` grant (AI-001).
- Added the live output of the latest run to the tablet, with its own Host grant (DEV-011).
- Added the state of owner-registered local development servers to the tablet and a `server.list` Host command (DEV-013).
- Added a WSL developer tool that lists the PC's distributions and opens a terminal for one of them (DEV-012).
- Added running Host-configured builds from the tablet's developer menu (DEV-010).
- Added running Host-configured tests from the tablet's developer menu (DEV-009).
- Added running Host-configured tasks in the selected project from the tablet's developer menu (DEV-008).
- Added confirmed start, stop and restart for listed Docker containers, with its own Host grant (DEV-007).
- Added a read-only list of local Docker containers to the tablet's Developer menu (DEV-006).
- Added an Open in VS Code developer tool for the project selected on the tablet (DEV-005).
- Added the current Git branch and working-tree counts for the selected project (DEV-003).
- Added session-scoped project selection on the tablet using registered Windows workspaces (DEV-002).
- Added opt-in contextual deck pages based on PC foreground apps (MAC-012).
- Added named developer workspaces on the Host with a local `workspace.list` command (DEV-001).
- Added export and import of the deck layout through a versioned JSON file (MAC-014).
- Added a blocked marker to PC buttons that follows the Host's grants (MAC-013).
- Added a macro condition and the `host.window` console command that read the foreground process name on the Host (MAC-011).
- Added Host-authorized media and volume keys for custom deck buttons (MAC-010).
- Added conditional macro steps that check a running process, a local path or a time window on the Host (MAC-009).
- Added four Host-defined sequential macro slots for custom deck buttons (MAC-008).
- Added four Host-pinned PowerShell and batch script slots for custom deck buttons (MAC-007).
- Added four Host-configured file and folder targets for custom deck buttons (MAC-006).
- Added Host-authorized Notepad and Calculator actions for custom deck buttons (MAC-005).
- Added Host-authorized Ctrl+A and Ctrl+F shortcuts for custom deck buttons (MAC-004).
- Saved deck pages, buttons, widgets, selected page and theme across launches (UI-008).
- Added Original and High contrast themes for the tablet client (UI-007).
- Added clock, connection and Host uptime widgets on custom deck pages (UI-006).
- Added configurable PC counter buttons on custom deck pages (UI-005).
- Added an opt-in USB round-trip check between Android and Windows, with a temporary ADB reverse mapping.
- Added the local Windows console host with status, uptime and exit commands.
- Established the documentation skeleton, contributor guidance and review process.
