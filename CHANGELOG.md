# Changelog

## Unreleased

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
