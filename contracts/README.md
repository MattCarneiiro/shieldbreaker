# Communication contracts

## Version 1 · Handshake

The client sends [hello](v1/hello.json). The host replies with [hello_ack](v1/hello_ack.json) using the same requestId. An acknowledgement confirms only that the host understands version 1. It grants no permissions.

Each message is one UTF-8 JSON object matching the [handshake schema](v1/handshake.schema.json). Use a fresh lowercase UUID v4 for each request. Match replies to an outstanding request on the same connection. Discard unexpected, repeated or mismatched replies. Reject duplicate JSON keys before validation. Reject unknown versions, types and fields without invoking any action.

The schema validates individual messages. Direction, request matching, duplicate keys and connection state require runtime checks. Transport, pairing and authentication are separate work. Never send commands, secrets or device identifiers in a handshake.

## Version 1 · Identify

Client 0.4.0 adds a separate [identify](v1/identify.json) request. Only **Identify** sends the installation UUID. The [reply](v1/identify_ack.json) carries the same request ID and an integer device number from 1 through 64. Never include the installation UUID in a hello, reply or log. See the [identity schema](v1/identity.schema.json).

Use distinct lowercase UUID v4 values for the fresh request ID and the stable installation ID. Reject duplicate fields before validation. Check direction, ID equality with the outstanding request, and integer spelling at runtime. The number applies only to the current Host run. A copied identifier can be replayed. Never grant access based on it.

## USB framing

Both exchanges use the [USB launcher](../scripts/README.md). Each direction carries a four-byte big-endian length followed by exactly that many UTF-8 bytes. The length excludes the header and must be between 1 and 1024. Use no byte order mark. Encode the version as the integer token `1`. Both endpoints enforce that spelling in addition to the schema.

For hello and identify, read one request and one reply per connection. Close without a reply on invalid input. The client checks only the first reply, then closes even if it was invalid. No fallback to the 0.2.0 binary probe is supported.

## Authenticated USB

Use [USB enrollment](../scripts/README.md) to pin one certificate at each endpoint over a trusted ADB connection. Enrollment uses no application protocol frames. The authenticated listener requires mutual TLS 1.2 before accepting a framed v1 request. **Verify** sends a fresh hello over that connection and checks its acknowledgement. A failed TLS handshake ends the attempt. Neither a device number nor an earlier successful diagnostic authorizes a connection.

## Authenticated Wi-Fi

The [Wi-Fi listener](../scripts/README.md) reuses both enrolled certificate pins, TLS 1.2 and the length prefix on TCP 38472. It supports hello, heartbeat and in-session state and counter requests. Enrollment and installation ID messages stay off the Wi-Fi path.

## Version 1 · Heartbeat

On either authenticated transport, the client can start with a [heartbeat](v1/heartbeat.json). The Host replies with [heartbeat_ack](v1/heartbeat_ack.json) and the same requestId. Heartbeat and state requests may follow on this connection. Use the [schema](v1/heartbeat.schema.json) and the same framing, strict JSON and fresh request ID rules as hello. The plaintext USB listener rejects both message types.

The client allows three seconds to read a reply and keeps only one request outstanding. The Host allows 15 seconds after each reply for the next exchange. Reconnecting requires a new mutually authenticated connection and a fresh heartbeat. A heartbeat grants no authority to execute actions.

## Version 1 · Host state

Client 0.9.0 sends [state](v1/state.json) immediately after the opening heartbeat acknowledgement. It waits five seconds after each [state_ack](v1/state_ack.json) before requesting the next sample. These requests also keep the session alive. A state request cannot open a session or set a value. The Host continues to support heartbeat-only clients. Use the matching Host build with client 0.9.0 because an older Host closes the socket on an unknown request.

The [schema](v1/state.schema.json) defines a complete snapshot. The Host supplies the listener transport (`usb` or `wifi`) and whole seconds since this Host process started. The maximum is TimeSpan.MaxValue in whole seconds. Use a plain unsigned decimal integer token. The client checks the outstanding request ID, message direction, transport and nondecreasing uptime on each socket. A fresh connection starts a new sequence. No timestamps, addresses, pairing material, device IDs or action requests are part of this exchange.

## Version 1 · Allowed actions

Client 0.25.0 opts in to button states by adding `"include": "allowedActions"` to [state](v1/state_actions.json). The [state_ack](v1/state_actions_ack.json) then also carries `allowedActions`, the IDs that currently hold a grant, in ordinal order without repeats. Upgrade the Host first, because an older Host closes the connection on the extra field. A request without it still receives the original five-field reply.

The list never includes blocked actions, descriptions, paths or macro steps. The client ignores valid IDs it does not know and rejects malformed, repeated or unsorted ones. The list is for display only. The Host checks the grant again on every execute request.

## Version 1 · Paired counter actions

Client 0.12.0 sends [execute](v1/execute.json) only after the first successful state exchange on a paired socket. The Host requires a mutually authenticated session opened by heartbeat. The [schema](v1/execute.schema.json) accepts only `counter.increment` and `counter.reset`. No arguments, command text or grant changes are supported. Invalid frames close the connection. A valid request receives [execute_ack](v1/execute_ack.json) with the same request ID and action ID.

| Status | Meaning |
| --- | --- |
| `executed` | The Host ran the callback and logged its result locally. |
| `denied` | The action lacked a grant when the Host checked it. |
| `duplicate` | This listener already handled this request ID. The original outcome is unspecified. |
| `limit` | Older Hosts sent this after 4,096 unique action requests. The Host now keeps the latest 4,096 request IDs and does not send it. |

The sequential listener retains IDs across reconnects, including denied requests. Restarting the Host clears the ID set, grants and counter. A reply can be lost after execution. The client never retries an action or transfers pending work to another socket. Check the PC before making another request if the outcome is unknown.

## Version 1 · Execution feedback

Client 0.13.0 opts in by adding `"feedback": "counter"` to [execute](v1/execute_feedback.json). Upgrade the Host first. An older Host rejects the extra field before execution. A 0.12.0 client still receives the original five-field acknowledgement from the updated Host.

For an opted-in action, a successful [execute_ack](v1/execute_feedback_ack.json) must include `counterValue`. The Host captures it while applying the action. The client requires an unsigned decimal integer token in the signed 64-bit range. Increment yields a positive value and reset yields zero. All other statuses omit the value. The action ID and request ID must still match. A malformed reply leaves the outcome unknown. Never retry automatically or display arbitrary console output.

## Version 1 · Keyboard feedback

Keyboard actions use the same request ID and permission rules. Client 0.19.0 requests [shortcut feedback](v1/execute_shortcut.json) using `"feedback": "shortcut"` and a fixed action ID, `keyboard.selectall` or `keyboard.find`. The [acknowledgement](v1/execute_shortcut_ack.json) has five fields and never contains `counterValue`. `executed` means Windows accepted the key events. `failed` means the Host could not submit the complete chord. This status is specific to keyboard actions. Upgrade the Host before using the new actions.

## Version 1 · Application launch feedback

Client 0.20.0 sends [application launch requests](v1/execute_launch.json) with `"feedback": "launch"` and a fixed action ID, `app.notepad` or `app.calculator`. The [acknowledgement](v1/execute_launch_ack.json) carries the matching request and action IDs with a status, without a counter value. `executed` means Windows accepted the launch request. `failed` means the Host could not start the executable. The existing authentication, grants and request ID rules apply.

## Version 1 · File and folder targets

Client 0.21.0 [opens a Host target](v1/execute_open.json) with a slot action ID, `open.slot1` through `open.slot4`, and `"feedback": "launch"`. The request never carries a path. The Host maps each slot to a file or folder listed in its own configuration. The [acknowledgement](v1/execute_open_ack.json) uses the launch format. `executed` means Windows accepted the open request. `failed` means the target no longer passed the Host's checks or Windows refused it. An unconfigured or ungranted slot returns `denied`.

## Version 1 · Authorized scripts

Client 0.22.0 [runs a Host script](v1/execute_script.json) with a slot action ID, `script.slot1` through `script.slot4`, and `"feedback": "script"`. The request never carries a path, arguments or script text. The Host maps each slot to a script that the PC owner pinned by path and SHA-256 hash. The [acknowledgement](v1/execute_script_ack.json) has no counter value. `executed` means the script process started. The exit code stays in the Host console. `failed` means the script no longer matched its pinned hash, was still running, or did not start. An unconfigured or ungranted slot returns `denied`.

## Version 1 · Sequential macros

Client 0.23.0 [runs a Host macro](v1/execute_macro.json) with a slot action ID, `macro.slot1` through `macro.slot4`, and `"feedback": "macro"`. The request never carries steps. The Host maps each slot to a list of its own action IDs and pauses that the PC owner defined. The [acknowledgement](v1/execute_macro_ack.json) has no counter value. `executed` means the macro started. Its steps then run on the Host, and their results stay in the Host console. `failed` means a step was not granted or another macro was still running. An unconfigured or ungranted slot returns `denied`.

## Version 1 · Media keys

Client 0.24.0 [sends a media key](v1/execute_media.json) with `"feedback": "media"` and a fixed action ID: `media.playpause`, `media.next`, `media.previous`, `media.mute`, `media.volumeup` or `media.volumedown`. The request never carries a key code or a volume level. The [acknowledgement](v1/execute_media_ack.json) has no counter value. `executed` means Windows accepted the key press and release. It does not report what is playing, the volume or the mute state. `failed` means the Host could not submit the complete press. The existing authentication, grants and request ID rules apply. Upgrade the Host before using these actions.

## Version 1 · Keys for the PC

A newer client [runs a key for the PC itself](v1/execute_pc.json) with `"feedback": "pc"` and a fixed action ID: `pc.lock`, `pc.desktop`, `pc.taskview`, `pc.screenshot` or `pc.sleep`. The [acknowledgement](v1/execute_pc_ack.json) has no counter value. For sleep, `executed` means the Host accepted the request: it answers first and acts about one second later. There is no action that shuts down or restarts. The desktop, task view and screenshot shortcuts fail while the PC is locked or someone holds one of their keys on it. The existing authentication, grants and request ID rules apply. Upgrade the Host before using these actions.

## Version 1 · Volume of the PC

The permission `media.level` allows two requests about the default output device of the PC. [`audio_state`](v1/audio_state.json) has no other field. [`audio_set`](v1/audio_set.json) has exactly one of `level`, a string from `"0"` to `"100"`, or `muted`, `"true"` or `"false"`. A new level does not end the mute. Both are answered with the level and the mute as they are after the change ([state](v1/audio_state_ack.json), [change](v1/audio_set_ack.json)). `status` is `unavailable` without data when the PC has no sound output, and `blocked` without the permission. An older Host closes the connection on these requests, so upgrade the Host first. See the [state schema](v1/audio_state.schema.json) and the [change schema](v1/audio_set.schema.json).

## Version 1 · Deck layout file

Client 0.26.0 exports and imports its deck layout as one UTF-8 JSON file. The file is never sent over the connection, and the Host doesn't read it. See the [example](v1/deck_layout.json) and the [schema](v1/deck_layout.schema.json).

| Field | Value |
| --- | --- |
| `format` | `shieldbreaker-layout` |
| `version` | The integer token `1` |
| `theme` | `original` or `high_contrast` |
| `selectedPage` | The name of a page in the file, or `null` for Home |
| `pages` | Up to 64 custom pages in order. Each has a `name`, up to 64 `buttons` and its `widgets`. |

Each button has a `name` and an `action` ID. The widgets are `clock`, `connection` and `uptime`, each at most once per page. All fields are required and no others are allowed. Home isn't listed because its shortcuts are fixed.

The file must be at most 256 KB. The client removes one leading byte order mark and trims names. Page names have at most 64 characters and button names at most 24. Both must be nonblank and unique ignoring case, buttons within their page and pages across the deck, including Home. The client also rejects duplicate JSON keys and action IDs it doesn't know. These checks need the client. The schema only checks the shape and the action ID pattern.

A file never contains grants, pairing material, installation or page IDs, addresses, or the PC paths, scripts and steps behind numbered slots.

```powershell
Test-Json -Path v1/deck_layout.json -SchemaFile v1/deck_layout.schema.json
```

## Version 1 · Contextual profiles

Client 0.27.0 requests [contextual state](v1/state_profile.json) by setting `include` to `allowedActionsAndProfile`. The [reply](v1/state_profile_ack.json) adds a required nullable `profile` field alongside `allowedActions`. It contains the Host-configured page label or null. Earlier plain and grants-only state requests keep their original shapes. Update the Host before enabling contextual state.

## Version 1 · Project selection

Use [projects](v1/projects.json) on an established authenticated session. Omitting `project` lists available names. A `project` string selects a registered name, and null clears selection. The Host validates the name, checks folder availability and replies with [projects_ack](v1/projects_ack.json). It returns the names in registration order, the canonical selected name or null, and one of `listed`, `selected`, `cleared` or `unavailable`. Names and selection are scoped to the session. Paths are absent in both directions.

## Version 1 · Git status

Use [git_status](v1/git_status.json) in an established paired session. The request needs no arguments. The Host uses the current selection and rechecks that its folder is available. [git_status_ack](v1/git_status_ack.json) contains the matching request ID and status. A successful reply adds the workspace name, branch (null for detached HEAD), a flag for an initial branch and four nonnegative counts. Error statuses are `no_project`, `not_repository`, `git_unavailable` and `failed`. Paths, file names, and Git output stay on the Host.

## Version 1 · Developer requests

Developer tools share one envelope in an established paired session. A request is a flat object with `version`, `type`, `requestId` and the string arguments of that type. The Host replies with the type plus `_ack`, the same request ID and a `status`. A reply can also carry one `data` object. Numbers are plain integers.

Some types need a grant that the PC owner gives with `dev.allow` in the Host console. Without it the status is `blocked` and there is no `data`. Malformed requests and unknown fields close the connection. Frames stay within 1024 bytes unless a type documents a larger reply, up to 16 KiB. The client sends each request once and never retries it. Each type documents its own statuses and data.

## Version 1 · Open in VS Code

Use [vscode_open](v1/vscode_open.json), a developer request with no arguments, to open the session's selected project in Visual Studio Code on the PC. It needs the `vscode.open` grant. The Host rechecks the folder before use. [vscode_open_ack](v1/vscode_open_ack.json) reports `opened`, `no_project`, `vscode_unavailable` or `failed`, or `blocked` without the grant. Only `opened` carries `data`, with the workspace name as `project`. `opened` means Windows started VS Code, not that a window appeared. Paths stay on the Host.

## Version 1 · Docker container list

[docker_list](v1/docker_list.json) asks for the containers of the Docker Engine on the PC and has no arguments. It needs the `docker.read` grant. [docker_list_ack](v1/docker_list_ack.json) has the status `ok`, `docker_unavailable` or `failed`, and the reply frame can be up to 4096 bytes. See the [schema](v1/docker_list.schema.json).

Only `ok` has `data`, with `containers` and `truncated`. Each container has an `id` of 12 lowercase hex characters, a `name` of up to 64 characters without a leading slash, an `image` of up to 96 characters and a `state`: `created`, `running`, `paused`, `restarting`, `removing`, `exited`, `dead` or `unknown`. Running containers come first, then the rest, each group by name. The Host sends at most 24 and sets `truncated` when it leaves any out. Environment, ports, mounts, labels and commands never leave the PC.

## Version 1 · Docker container control

[docker_control](v1/docker_control.json) starts, stops or restarts one container. Its string arguments are `container`, the 12-character ID from [docker_list](v1/docker_list_ack.json), and `operation`, one of `start`, `stop` or `restart`. It needs the `docker.control` grant, separate from `docker.read`. [docker_control_ack](v1/docker_control_ack.json) has no `data`. See the [schema](v1/docker_control.schema.json).

| Status | Meaning |
| --- | --- |
| `requested` | The Host sent the operation to Docker in the background. The outcome stays on the Host console. |
| `not_found` | The ID was not in the latest list sent on this connection, or the container is gone. |
| `not_applicable` | The current state doesn't allow it. Start needs `created` or `exited`. Stop and restart need `running`. |
| `busy` | An earlier operation on this container has not finished. |
| `docker_unavailable` | The Host could not reach Docker to check the container. |
| `failed` | Docker's answer to that check was not usable. |

The Host reads the container's state again before acting. `requested` does not mean that the operation succeeded. Send `docker_list` again to see the state. The client never resends a control request.

## Version 1 · Mouse and keyboard

Three [developer requests](#version-1--developer-requests) act on the PC as its mouse and keyboard. Each reply has no `data` and one of these statuses:

| Status | Meaning |
| --- | --- |
| `done` | Windows accepted the input. It doesn't tell when a program that runs as administrator ignored it. |
| `protected` | The input was for a window of ShieldBreaker, which the tablet can't use. The keys `switch` and `start` still work there, to leave it. Also every input while a [question for a permission](#version-1--ask-for-a-permission) is open. |
| `failed` | The PC is locked, Windows refused it, or the person at the PC holds a key that would change it. |
| `blocked` | The grant is missing. |

[input_pointer](v1/input_pointer.json) needs the `input.mouse` grant. Its arguments are an `action` and the decimal integers `x` and `y` from -4096 to 4096. `move` moves the pointer by both. `scroll` turns the wheel by `y`, where 120 is one notch and a positive number goes up, and `x` is `0`. `click`, `rightclick`, `down` and `up` have two zeros. `down` holds the left button until `up`. The Host releases it after two seconds without a pointer request, so the client repeats a `move` of zero while the user holds it. See the [schema](v1/input_pointer.schema.json).

[input_text](v1/input_text.json) needs the `input.keyboard` grant and types a `text` of 1 to 200 UTF-16 code units in the window in front. Line feeds and tabs press their keys. Other control characters are not allowed. The Host log holds the length only. See the [schema](v1/input_text.schema.json).

[input_key](v1/input_key.json) needs the same grant. Its `key` is `enter`, `backspace`, `delete`, `tab`, `escape`, `left`, `up`, `right`, `down`, `start` for the Windows key, `switch` for Alt+Tab, or `copy`, `cut`, `paste`, `undo` or `save` for the usual chord with Ctrl. See the [schema](v1/input_key.schema.json).

The client sends the next input after the reply to the last one and adds up the movements that wait. It never sends an input again.

## Version 1 · Programs of the PC

[programs_list](v1/programs_list.json) needs the `app.open` grant. Its `from` is a position in the list, as a decimal string from 0 to 2000. [programs_list_ack](v1/programs_list_ack.json) has the status `ok`, `loading`, `failed` or `blocked`. `loading` means that the Host still reads the Start menu, so the client asks again. An `ok` `data` object holds the `version` of the list, its `total`, the requested `from` and up to 200 `programs` with an `id` and a `name`. A name has up to 64 characters and no control characters. No path or command line leaves the PC. The client asks for the next position until it has `total` programs, and starts again when the `version` changes. This reply can use frames of up to 16384 bytes. See the [schema](v1/programs_list.schema.json).

[programs_open](v1/programs_open.json) needs the same grant and names one `id` of the current list. [programs_open_ack](v1/programs_open_ack.json) has no data and one of `opened`, `unknown`, `failed`, `locked` or `blocked`. `opened` means that Windows accepted the program, not that its window is there. `locked` means that the person at the PC locked it, so nothing was started. The client never sends it again. See the [schema](v1/programs_open.schema.json).

## Version 1 · State of the PC

[pc_status](v1/pc_status.json) is a [developer request](#version-1--developer-requests) without arguments that needs the `pc.status` grant. [pc_status_ack](v1/pc_status_ack.json) has the status `ok`, `failed` or `blocked`. Only `ok` has `data`, with whole numbers: `cpu` from 0 to 100, `memoryUsed` and `memoryTotal` in MB, `diskFree` and `diskTotal` of the disk of Windows in GB, and the `uptime` of Windows in seconds. A PC with a battery adds `battery` from 0 to 100 and the boolean `charging`. The processor is the difference to an earlier reading, so `cpu` is missing when the Host has none that is between 500 ms and 30 seconds old. The reply names no program, PC or user, and the Host logs no reading. The client asks every 3 seconds while it shows the values, and every 15 seconds while it is blocked. See the [schema](v1/pc_status.schema.json).

## Version 1 · Ask for a permission

[grant_ask](v1/grant_ask.json) is a [developer request](#version-1--developer-requests) that asks the person at the PC for a permission. It needs no grant and it grants nothing. Its argument `for` is a permission ID, such as `input.mouse`, or a request type that needs one, such as `docker_list`. [grant_ask_ack](v1/grant_ask_ack.json) has no `data`. See the [schema](v1/grant_ask.schema.json).

| Status | Meaning |
| --- | --- |
| `waiting` | The question is open on the PC. |
| `allowed` | The permission is granted, now or from before. |
| `declined` | The person said no, or the question ran out of time. |
| `busy` | Another question is open. |
| `unknown` | The Host has no permission by this name. |
| `unavailable` | The PC can't be asked: it is locked, or it said no three times in a row since the Host started. |

The tablet reads the state by sending the same request again, about once a second. One question is open at a time. It ends after 60 seconds, after 5 seconds without a request for it, or with the connection. After a no, the same permission is `declined` for 60 seconds. The person at the PC answers in a window of ShieldBreaker or, in the console Host, with `dev.allow` or `action.allow`. No request of the tablet answers. While a question is open, every [mouse and keyboard](#version-1--mouse-and-keyboard) request is `protected`, except `up` and a `move` of zero. A Host that doesn't know `grant_ask` closes the connection.

## Version 1 · Authorized tasks

[tasks_list](v1/tasks_list.json) needs no arguments and no grant, because the PC owner's task file is the opt-in. [tasks_list_ack](v1/tasks_list_ack.json) has the status `ok` or `no_project`. A successful `data` object holds the selected `project` name, up to eight `tasks` with a `name` and a `kind`, and `last`. That is null, or the latest run of the Host when it belongs to the selected project: `name`, `kind`, `state`, `exitCode` and whole `seconds`. The state is `running`, `succeeded`, `failed`, `timed_out` or `stopped`. `exitCode` is null unless the process exited by itself. This reply can use frames of up to 4096 bytes. See the [schema](v1/tasks_list.schema.json).

[tasks_run](v1/tasks_run.json) names one `task` of the selected project and needs the `task.run` grant. [tasks_run_ack](v1/tasks_run_ack.json) has no data and one of `started`, `no_project`, `not_found`, `busy`, `failed` or `blocked`. `started` means the process exists, not that it succeeded. A name of another kind returns `not_found`. No request carries a program, path, argument or output. See the [schema](v1/tasks_run.schema.json).

## Version 1 · Test execution

[tests_run](v1/tests_run.json) names one `task` entry of kind `test` in the selected project and needs the `test.run` grant. Its statuses and [acknowledgement](v1/tests_run_ack.json) match `tasks_run`, and an entry of another kind returns `not_found`. `tasks_list` reports these entries and their latest result with kind `test`. Exit code 0 means passed. The Host reads no reports. See the [schema](v1/tests_run.schema.json).

## Version 1 · Build execution

[builds_run](v1/builds_run.json) names one `task` entry of kind `build` in the selected project and needs the `build.run` grant. Its statuses and [acknowledgement](v1/builds_run_ack.json) match `tasks_run`, and an entry of another kind returns `not_found`. `tasks_list` reports these entries and their latest result with kind `build`. Exit code 0 means passed. The Host reads no reports. See the [schema](v1/builds_run.schema.json).

## Version 1 · Run output

[logs_read](v1/logs_read.json) asks for one part of the latest run's output and needs the `log.read` grant. Its `cursor` is `run:position` in decimal. `0:0` starts near the end of the latest run, and later requests repeat the cursor of the last reply. [logs_read_ack](v1/logs_read_ack.json) has the status `ok`, `no_project`, `no_run` or `blocked`. `no_run` means that the selected project doesn't own the latest run.

On `ok`, `data` holds the `project`, the `run` in the form of `last` in `tasks_list`, the next `cursor`, the `text`, `skipped` and `more`. The text has no control characters except line feeds and tabs. `skipped` says that older output before this text is missing. `more` says that the next part is already waiting. A cursor of another run starts over, so its first number changes. This reply can use frames of up to 8192 bytes. See the [schema](v1/logs_read.schema.json).

## Version 1 · WSL distributions

[wsl_list](v1/wsl_list.json) is a developer request without arguments that needs the `wsl.read` grant. [wsl_list_ack](v1/wsl_list_ack.json) has status `ok`, `wsl_unavailable`, `failed` or `blocked`. On `ok`, `data` holds `distributions` and `truncated`. Each of at most 16 entries has a `name` of 1 to 64 characters without control characters or a leading hyphen, the WSL `version` 1 or 2, and the `running` and `default` flags. The reply frame is at most 2048 bytes. See the [schema](v1/wsl_list.schema.json).

[wsl_open](v1/wsl_open.json) has one string argument, `distribution`, and needs the `wsl.open` grant. [wsl_open_ack](v1/wsl_open_ack.json) has status `opened`, `not_found`, `wsl_unavailable`, `failed` or `blocked`. On `opened`, `data` repeats the `distribution` and names the `project` whose folder the terminal uses, or null for the Linux home folder. The request never carries a path or a command. See the [schema](v1/wsl_open.schema.json).

## Version 1 · Local server status

[servers_status](v1/servers_status.json) is a [developer request](#version-1--developer-requests) with no arguments and no grant. The PC owner opts in by listing servers on the Host. [servers_status_ack](v1/servers_status_ack.json) has the status `ok` or `failed`. See the [schema](v1/servers_status.schema.json).

On `ok`, `data.servers` lists up to 8 servers in the order of the Host's file. Each has a `name`, a `state` and `latencyMs`. The state is `up`, `down` or `unhealthy`, and the latency is a nonnegative integer in milliseconds, or null when the server is down. An empty list means that nothing is registered. `failed` carries no data. Ports, health paths and addresses stay on the Host.

The reply frame can be up to 2048 bytes. The Host checks all servers in parallel within 1.2 seconds. Upgrade the Host first, because an older Host closes the connection on this type.

## Version 1 · Slot list

[slots_list](v1/slots_list.json) is a [developer request](#version-1--developer-requests) with no arguments and no grant. The PC owner opts in by filling slots on the Host. [slots_list_ack](v1/slots_list_ack.json) has the status `ok`. See the [schema](v1/slots_list.schema.json).

`data.slots` lists up to 12 filled slots. Each has an `id`, which is the action ID of the slot, such as `open.slot1`, `script.slot2` or `macro.slot3`. It also has a `name` only when the owner already allows that action: the file or folder name of a target, the script name without its extension, or the `name` of a macro. A macro without one has no `name`. A name has at most 40 characters without control characters. It is never a path. A slot that is not listed is empty.

The reply frame can be up to 4096 bytes. The tablet asks after it connects and when the allowed actions change. Upgrade the Host first, because an older Host closes the connection on this type.

## Version 1 · Screen of the tablet

[screen_get](v1/screen_get.json) is a [developer request](#version-1--developer-requests) without a grant. Its argument `known` is the `screen` value of the last answer, or an empty text. [screen_get_ack](v1/screen_get_ack.json) has the status `same` when nothing changed, or `ok`. See the [schema](v1/screen_get.schema.json).

On `ok`, `data.pages` lists up to 8 pages with up to 24 pieces each, in the order of the tablet. No page means that the owner has not made a screen. `data.screen` changes with anything in the answer. A piece has an `id`:

- `action:` with an action ID, which the tablet runs with [execute](v1/execute.json).
- `program:` with an ID of 16 hexadecimal digits, which it opens with `screen_open`.
- `tool:` or `live:` with the name of a part of the app.

`name` is there for a program, a filled slot or a piece that the owner named. `blocked` is there and true when the piece needs a grant that is off. The tablet leaves out a piece that it doesn't know. The reply frame can be up to 16 KB. The tablet asks each second.

[screen_open](v1/screen_open.json) needs `app.screen` and has the argument `id`, the digits of a program on the screen. [screen_open_ack](v1/screen_open_ack.json) has the status `opened`, `failed`, `locked`, `blocked`, or `unknown` for a program that is not on the screen. See the [schema](v1/screen_open.schema.json).

Upgrade the Host first, because an older Host closes the connection on these types.

## Version 1 · Agent list

[agents_list](v1/agents_list.json) is a [developer request](#version-1--developer-requests) with no arguments that needs the `agent.read` grant. [agents_list_ack](v1/agents_list_ack.json) has the status `ok`, `no_project` or `blocked`. On `ok`, `data` holds the `project` and at most four `agents`. Each has a unique `name`, the `kind` `codex` or `claude_code`, and `available`, which is false when the Host can't start its program. The reply never has a path. See the [schema](v1/agents_list.schema.json).

## Version 1 · Saved agent sessions

[agent_saved](v1/agent_saved.json) is a [developer request](#version-1--developer-requests) with one string argument, `agent`, the name of a configured agent. It needs the `agent.read` grant. [agent_saved_ack](v1/agent_saved_ack.json) has the status `loading`, `ok`, `no_project`, `not_found`, `failed` or `blocked`. The Host searches in the background for at most 10 seconds. While `loading`, the tablet sends the request again. A request after a delivered result searches again. See the [schema](v1/agent_saved.schema.json).

On `ok`, `data` holds the `project`, the `agent` and at most 10 `sessions` of that project folder, newest first. Each has an `id` of up to 64 letters, digits, hyphens or underscores, a one-line `title` of up to 80 characters and `updated` in Unix seconds. A title can quote the conversation. The reply frame can be up to 4096 bytes, and sessions that don't fit are left out.

## Version 1 · Agent session resume

[agent_resume](v1/agent_resume.json) has two string arguments, `agent` and `saved`, the `id` of a listed session. It needs the `agent.prompt` grant. [agent_resume_ack](v1/agent_resume_ack.json) has the status `resumed`, `no_project`, `not_found`, `busy`, `limit`, `failed` or `blocked`. `not_found` also covers an ID that was not in the last list delivered for that project and agent. `limit` means that too many agents run. A Host with [several sessions](#version-1--agent-sessions) no longer sends `busy`. On `resumed`, `data` holds only the number of the `session`. A conversation that already has a session which did not end keeps that one, and nothing new starts. The reply doesn't wait for the agent. Never resend this request by itself. See the [schema](v1/agent_resume.schema.json).

## Version 1 · Agent prompt

[agent_prompt](v1/agent_prompt.json) is a [developer request](#version-1--developer-requests) that needs the `agent.prompt` grant. It has three strings: the `agent` name, the `session` number and the `text`. Session `0` starts a new session and sends it the prompt. Earlier sessions stay. Another number continues that session, which must belong to this agent and the selected project.

The text has 1 to 500 characters (UTF-16 code units), is not only spaces and has no control characters except line feeds. An unpaired surrogate is refused. The whole request fits 1024 bytes. The Host closes the connection for a request outside these rules.

[agent_prompt_ack](v1/agent_prompt_ack.json) has the status `accepted`, `no_project`, `not_found`, `gone`, `busy`, `limit` or `failed`. `accepted` means that the Host passed the prompt to the agent, and `data.session` is the session number. `not_found` refers to the agent. `gone` means that the session does not exist or ended. `busy` means that the agent is still working, and `limit` that too many agents run. `failed` means that the agent could not start. Other statuses carry no data. The tablet never resends a prompt by itself. See the [schema](v1/agent_prompt.schema.json).

## Version 1 · Agent events

[agent_events](v1/agent_events.json) asks for one part of a session's events and needs the `agent.read` grant. Its `cursor` is `session:position` in decimal. Position `0` starts at the oldest event that the Host still has, and later requests repeat the cursor of the last reply. [agent_events_ack](v1/agent_events_ack.json) has the status `ok`, `no_project` or `gone`. `gone` means that the selected project has no session with this number.

On `ok`, `data` holds the `agent` name, the `session` object of [agent_state](#version-1--agent-state), the next `cursor`, the `events`, `skipped` and `more`. Each event has a `kind` and a `text` of up to 2000 characters. The kinds are `prompt`, `message`, `activity`, `notice` and `error`. The text has no control characters except line feeds and tabs. A longer message arrives as several events of the same kind. `skipped` says that older events are missing before this part. `more` says that the next part is already waiting. The session object was read before the events, so a state that has stopped comes with all the events that led to it. This reply can use frames of up to 8192 bytes. See the [schema](v1/agent_events.schema.json).

## Version 1 · Agent state

[agent_state](v1/agent_state.json) asks for the session of one `agent` in the selected project and needs the `agent.read` grant. With several sessions, the answer is the one used latest, and an ended one only when all of them ended. [agent_state_ack](v1/agent_state_ack.json) has the status `ok`, `no_project` or `not_found`. On `ok`, `data` holds the `project`, the `agent` and `session`, which is null when the agent has no session in this project.

A session object holds the `id`, the `state`, `lastTurn` and `seconds`. The state is `starting`, `idle`, `working`, `waiting` or `ended`. `waiting` means that the agent asked for an approval. `lastTurn` is null, `completed`, `interrupted` or `failed`. `seconds` counts the current turn, or the latest one while the agent is idle. See the [schema](v1/agent_state.schema.json).

## Version 1 · Agent cancellation

[agent_cancel](v1/agent_cancel.json) asks the agent of one `session` to stop its turn and needs the `agent.cancel` grant. [agent_cancel_ack](v1/agent_cancel_ack.json) has the status `requested`, `idle`, `gone` or `no_project` and never carries data. `requested` means that a turn runs and was asked to stop. A repeated request stays `requested` and doesn't interrupt again. `idle` means that no turn is running. `gone` means that the session does not exist in the selected project or ended.

The reply doesn't wait for the turn to end. The state in later replies shows it. When the turn still runs 10 seconds after the interrupt, the Host closes the session, and its latest turn is `interrupted`. See the [schema](v1/agent_cancel.schema.json).

## Version 1 · Agent sessions

[agent_sessions](v1/agent_sessions.json) is a [developer request](#version-1--developer-requests) with no arguments that needs the `agent.read` grant. It needs no selected project. [agent_sessions_ack](v1/agent_sessions_ack.json) has the status `ok` or `blocked`.

On `ok`, `data` holds the `sessions` of every project, the one used latest first, with `running`, `limit` and `truncated`. A creation or a prompt counts as a use. Each entry has the `project`, the `agent` name, the `title` and the `session` object of [agent_state](#version-1--agent-state). The title is the first line of the first prompt in up to 60 characters, or null before a prompt. At most `limit` sessions run at a time, four, and the Host lists at most eight. When a ninth starts, the ended session used longest ago leaves. The reply frame can be up to 4096 bytes, and `truncated` says that sessions did not fit. See the [schema](v1/agent_sessions.schema.json).

## Version 1 · Agent session end

[agent_close](v1/agent_close.json) ends one `session` of the selected project, removes it from the list and closes its program. It needs the `agent.cancel` grant. [agent_close_ack](v1/agent_close_ack.json) has the status `closed`, `busy`, `gone` or `no_project` and never carries data. `busy` means that the session is starting, working or waiting, so it stays. An ended session can be closed too. The conversation that the agent saved is not deleted. See the [schema](v1/agent_close.schema.json).

## Version 1 · Agent notices

[agent_notices](v1/agent_notices.json) is a [developer request](#version-1--developer-requests) with a `cursor` argument. It needs no selected project. The tablet asks it again and again while it is connected. [agent_notices_ack](v1/agent_notices_ack.json) has the status `ok` or `off`. `off` means that the `agent.read` grant is missing. The Host prints nothing for this request.

A cursor is `new` or `<host run>:<position>`. `new` returns only the cursor where the next notice will be. The Host draws the eight hex digits of the run when it starts. A cursor of another run starts at the oldest notice that this Host has.

On `ok`, `data` holds the next `cursor`, the `notices` in order and `skipped`, which says that older notices are gone. Each notice has the `kind`, the `agent` name, the `project` and the `session` number. The kinds are `completed`, `failed`, `ended` for a program that ended without being asked to, and `waiting` for a turn that needs an approval. An interrupted turn and a session that the user ends give no notice. The Host keeps the latest 32 notices in memory and leaves out sessions that are no longer listed. The reply frame can be up to 4096 bytes, and notices that do not fit come with the next cursor. See the [schema](v1/agent_notices.schema.json).

## Version 1 · Git changes

[git_changes](v1/git_changes.json) lists the staged and unstaged changes of tracked files in the selected project and needs the `git.diff` grant. It has no arguments. [git_changes_ack](v1/git_changes_ack.json) has the status `ok`, `no_project`, `not_repository`, `git_unavailable` or `failed`.

On `ok`, `data` holds the `project` name, the `changes`, staged ones first, and `skipped`, which says that the list is not complete. Each change has an `id`, a `path`, `staged`, a `kind`, the `added` and `removed` line counts and `binary`. The kinds are `added`, `modified` and `deleted`. The path is relative to the project, and a long one is shortened in the middle to 120 characters. An `id` is valid until the next list. This reply can use frames of up to 16384 bytes. See the [schema](v1/git_changes.schema.json).

## Version 1 · Git change

[git_change](v1/git_change.json) asks for one part of a diff and needs the `git.diff` grant. Its `change` is `id:position` in decimal. The first request uses position `0` and reads the file again. Each later one uses `next` of the last reply and continues the same text. [git_change_ack](v1/git_change_ack.json) adds the status `gone`, for an `id` that is not in the latest list of the selected project.

On `ok`, `data` holds the `path`, the `text`, `next` and `truncated`, with the same rules as in [agent change](#version-1--agent-change). The text has only the lines of the diff, without the headers of Git. This reply can use frames of up to 16384 bytes. See the [schema](v1/git_change.schema.json).

## Version 1 · Agent changes

[agent_changes](v1/agent_changes.json) lists the files that one `session` changed in the selected project and needs the `agent.read` grant. [agent_changes_ack](v1/agent_changes_ack.json) has the status `ok`, `no_project` or `gone`. `gone` means that the selected project has no session with this number.

On `ok`, `data` holds the `agent` name, the `changes`, newest first, and `skipped`. Each change has an `id`, a `path`, a `kind`, the `added` and `removed` line counts and `truncated`. The kinds are `added`, `modified` and `deleted`. The path is relative to the project, a renamed file has `old → new` and a long path is shortened in the middle to 120 characters. `skipped` says that older changes are missing. This reply can use frames of up to 8192 bytes. See the [schema](v1/agent_changes.schema.json).

## Version 1 · Agent change

[agent_change](v1/agent_change.json) asks for one part of a diff and needs the `agent.read` grant. Its `change` is `session:change:position` in decimal. The first request uses position `0`, and each later one uses `next` of the last reply. [agent_change_ack](v1/agent_change_ack.json) has the status `ok`, `no_project` or `gone`. `gone` means that the session or the change is no longer there.

On `ok`, `data` holds the `path`, the `kind`, the `text`, `next` and `truncated`. A line of the text starts with `+` for an added line, `-` for a removed one, a space for an unchanged one or `@@` for the start of a part of the file. A part ends after a line break, and only a line that doesn't fit a frame by itself is divided, never inside a character. `next` is null after the last part. `truncated` says that the Host kept only the start of the diff. The text has no control characters except line feeds and tabs. This reply can use frames of up to 16384 bytes. See the [schema](v1/agent_change.schema.json).

## Version 1 · Agent approval

[agent_approval](v1/agent_approval.json) is a [developer request](#version-1--developer-requests) that asks for the oldest approval request of one `session` and needs the `agent.read` grant. [agent_approval_ack](v1/agent_approval_ack.json) has the status `ok`, `no_project`, `gone` or `blocked`. `gone` means that the session does not exist in the selected project or ended.

On `ok`, `data` holds the `agent` name, `waiting` and `approval`. `waiting` is the number of requests that wait, up to 8. `approval` is null when nothing waits. Otherwise it has an `id`, a one-line `title`, the `detail` and `seconds`, the time that is left to answer, up to 300. The Host gives each request its own `id` and never uses it again. The agent's own ID stays on the PC.

The `detail` holds everything that the approval allows, whole, in at most 14336 bytes as JSON. A request that doesn't fit is declined and never sent in part. The `title` and `detail` have no control, invisible or direction characters except line feeds and tabs in the `detail`. The Host writes them as `\uXXXX`. This reply can use frames of up to 16384 bytes. See the [schema](v1/agent_approval.schema.json).

## Version 1 · Agent answer

[agent_answer](v1/agent_answer.json) has three strings: `session`, `approval`, the `id` of the request on the tablet's screen, and `decision`, `allow` or `decline`. It needs the `agent.approve` grant. [agent_answer_ack](v1/agent_answer_ack.json) has the status `answered`, `gone`, `no_project` or `blocked` and never carries data.

`gone` means that the request no longer waits, or that `allow` names a request that the Host never sent with `agent_approval`. A repeated answer also gets `gone`. `allow` covers this one action, never the rest of the session. The tablet never resends an answer by itself. See the [schema](v1/agent_answer.schema.json).

## Offline check

From this directory in PowerShell 7.5 or later, run the following checks. All examples should return true. Changing version to 2 should return false.

```powershell
Test-Json -Path v1/hello.json -SchemaFile v1/handshake.schema.json
Test-Json -Path v1/hello_ack.json -SchemaFile v1/handshake.schema.json
Test-Json -Path v1/identify.json -SchemaFile v1/identity.schema.json
Test-Json -Path v1/identify_ack.json -SchemaFile v1/identity.schema.json
Test-Json -Path v1/heartbeat.json -SchemaFile v1/heartbeat.schema.json
Test-Json -Path v1/heartbeat_ack.json -SchemaFile v1/heartbeat.schema.json
Test-Json -Path v1/state.json -SchemaFile v1/state.schema.json
Test-Json -Path v1/state_ack.json -SchemaFile v1/state.schema.json
Test-Json -Path v1/state_actions.json -SchemaFile v1/state.schema.json
Test-Json -Path v1/state_actions_ack.json -SchemaFile v1/state.schema.json
Test-Json -Path v1/state_profile.json -SchemaFile v1/state.schema.json
Test-Json -Path v1/state_profile_ack.json -SchemaFile v1/state.schema.json
Test-Json -Path v1/projects.json -SchemaFile v1/projects.schema.json
Test-Json -Path v1/projects_ack.json -SchemaFile v1/projects.schema.json
Test-Json -Path v1/git_status.json -SchemaFile v1/git_status.schema.json
Test-Json -Path v1/git_status_ack.json -SchemaFile v1/git_status.schema.json
Test-Json -Path v1/git_changes.json -SchemaFile v1/git_changes.schema.json
Test-Json -Path v1/git_changes_ack.json -SchemaFile v1/git_changes.schema.json
Test-Json -Path v1/git_change.json -SchemaFile v1/git_change.schema.json
Test-Json -Path v1/git_change_ack.json -SchemaFile v1/git_change.schema.json
Test-Json -Path v1/vscode_open.json -SchemaFile v1/vscode_open.schema.json
Test-Json -Path v1/vscode_open_ack.json -SchemaFile v1/vscode_open.schema.json
Test-Json -Path v1/docker_list.json -SchemaFile v1/docker_list.schema.json
Test-Json -Path v1/docker_list_ack.json -SchemaFile v1/docker_list.schema.json
Test-Json -Path v1/docker_control.json -SchemaFile v1/docker_control.schema.json
Test-Json -Path v1/docker_control_ack.json -SchemaFile v1/docker_control.schema.json
Test-Json -Path v1/servers_status.json -SchemaFile v1/servers_status.schema.json
Test-Json -Path v1/servers_status_ack.json -SchemaFile v1/servers_status.schema.json
Test-Json -Path v1/execute.json -SchemaFile v1/execute.schema.json
Test-Json -Path v1/execute_ack.json -SchemaFile v1/execute.schema.json
Test-Json -Path v1/execute_feedback.json -SchemaFile v1/execute.schema.json
Test-Json -Path v1/execute_feedback_ack.json -SchemaFile v1/execute.schema.json
Test-Json -Path v1/execute_shortcut.json -SchemaFile v1/execute.schema.json
Test-Json -Path v1/execute_shortcut_ack.json -SchemaFile v1/execute.schema.json
Test-Json -Path v1/execute_launch.json -SchemaFile v1/execute.schema.json
Test-Json -Path v1/execute_launch_ack.json -SchemaFile v1/execute.schema.json
Test-Json -Path v1/execute_open.json -SchemaFile v1/execute.schema.json
Test-Json -Path v1/execute_open_ack.json -SchemaFile v1/execute.schema.json
Test-Json -Path v1/execute_script.json -SchemaFile v1/execute.schema.json
Test-Json -Path v1/execute_script_ack.json -SchemaFile v1/execute.schema.json
Test-Json -Path v1/execute_macro.json -SchemaFile v1/execute.schema.json
Test-Json -Path v1/execute_macro_ack.json -SchemaFile v1/execute.schema.json
Test-Json -Path v1/execute_media.json -SchemaFile v1/execute.schema.json
Test-Json -Path v1/execute_media_ack.json -SchemaFile v1/execute.schema.json
Test-Json -Path v1/input_pointer.json -SchemaFile v1/input_pointer.schema.json
Test-Json -Path v1/input_pointer_ack.json -SchemaFile v1/input_pointer.schema.json
Test-Json -Path v1/input_text.json -SchemaFile v1/input_text.schema.json
Test-Json -Path v1/input_text_ack.json -SchemaFile v1/input_text.schema.json
Test-Json -Path v1/input_key.json -SchemaFile v1/input_key.schema.json
Test-Json -Path v1/input_key_ack.json -SchemaFile v1/input_key.schema.json
Test-Json -Path v1/programs_list.json -SchemaFile v1/programs_list.schema.json
Test-Json -Path v1/programs_list_ack.json -SchemaFile v1/programs_list.schema.json
Test-Json -Path v1/programs_open.json -SchemaFile v1/programs_open.schema.json
Test-Json -Path v1/programs_open_ack.json -SchemaFile v1/programs_open.schema.json
Test-Json -Path v1/pc_status.json -SchemaFile v1/pc_status.schema.json
Test-Json -Path v1/pc_status_ack.json -SchemaFile v1/pc_status.schema.json
Test-Json -Path v1/grant_ask.json -SchemaFile v1/grant_ask.schema.json
Test-Json -Path v1/grant_ask_ack.json -SchemaFile v1/grant_ask.schema.json
Test-Json -Path v1/tasks_list.json -SchemaFile v1/tasks_list.schema.json
Test-Json -Path v1/tasks_list_ack.json -SchemaFile v1/tasks_list.schema.json
Test-Json -Path v1/tasks_run.json -SchemaFile v1/tasks_run.schema.json
Test-Json -Path v1/tasks_run_ack.json -SchemaFile v1/tasks_run.schema.json
Test-Json -Path v1/tests_run.json -SchemaFile v1/tests_run.schema.json
Test-Json -Path v1/tests_run_ack.json -SchemaFile v1/tests_run.schema.json
Test-Json -Path v1/builds_run.json -SchemaFile v1/builds_run.schema.json
Test-Json -Path v1/builds_run_ack.json -SchemaFile v1/builds_run.schema.json
Test-Json -Path v1/logs_read.json -SchemaFile v1/logs_read.schema.json
Test-Json -Path v1/logs_read_ack.json -SchemaFile v1/logs_read.schema.json
Test-Json -Path v1/agents_list.json -SchemaFile v1/agents_list.schema.json
Test-Json -Path v1/agents_list_ack.json -SchemaFile v1/agents_list.schema.json
Test-Json -Path v1/agent_saved.json -SchemaFile v1/agent_saved.schema.json
Test-Json -Path v1/agent_saved_ack.json -SchemaFile v1/agent_saved.schema.json
Test-Json -Path v1/agent_resume.json -SchemaFile v1/agent_resume.schema.json
Test-Json -Path v1/agent_resume_ack.json -SchemaFile v1/agent_resume.schema.json
Test-Json -Path v1/agent_prompt.json -SchemaFile v1/agent_prompt.schema.json
Test-Json -Path v1/agent_prompt_ack.json -SchemaFile v1/agent_prompt.schema.json
Test-Json -Path v1/agent_events.json -SchemaFile v1/agent_events.schema.json
Test-Json -Path v1/agent_events_ack.json -SchemaFile v1/agent_events.schema.json
Test-Json -Path v1/agent_state.json -SchemaFile v1/agent_state.schema.json
Test-Json -Path v1/agent_state_ack.json -SchemaFile v1/agent_state.schema.json
Test-Json -Path v1/agent_cancel.json -SchemaFile v1/agent_cancel.schema.json
Test-Json -Path v1/agent_cancel_ack.json -SchemaFile v1/agent_cancel.schema.json
Test-Json -Path v1/agent_sessions.json -SchemaFile v1/agent_sessions.schema.json
Test-Json -Path v1/agent_sessions_ack.json -SchemaFile v1/agent_sessions.schema.json
Test-Json -Path v1/agent_close.json -SchemaFile v1/agent_close.schema.json
Test-Json -Path v1/agent_close_ack.json -SchemaFile v1/agent_close.schema.json
Test-Json -Path v1/agent_notices.json -SchemaFile v1/agent_notices.schema.json
Test-Json -Path v1/agent_notices_ack.json -SchemaFile v1/agent_notices.schema.json
Test-Json -Path v1/agent_changes.json -SchemaFile v1/agent_changes.schema.json
Test-Json -Path v1/agent_changes_ack.json -SchemaFile v1/agent_changes.schema.json
Test-Json -Path v1/agent_change.json -SchemaFile v1/agent_change.schema.json
Test-Json -Path v1/agent_change_ack.json -SchemaFile v1/agent_change.schema.json
Test-Json -Path v1/agent_approval.json -SchemaFile v1/agent_approval.schema.json
Test-Json -Path v1/agent_approval_ack.json -SchemaFile v1/agent_approval.schema.json
Test-Json -Path v1/agent_answer.json -SchemaFile v1/agent_answer.schema.json
Test-Json -Path v1/agent_answer_ack.json -SchemaFile v1/agent_answer.schema.json
Test-Json -Path v1/wsl_list.json -SchemaFile v1/wsl_list.schema.json
Test-Json -Path v1/wsl_list_ack.json -SchemaFile v1/wsl_list.schema.json
Test-Json -Path v1/wsl_open.json -SchemaFile v1/wsl_open.schema.json
Test-Json -Path v1/wsl_open_ack.json -SchemaFile v1/wsl_open.schema.json
Test-Json -Path v1/execute_pc.json -SchemaFile v1/execute.schema.json
Test-Json -Path v1/execute_pc_ack.json -SchemaFile v1/execute.schema.json
Test-Json -Path v1/audio_state.json -SchemaFile v1/audio_state.schema.json
Test-Json -Path v1/audio_state_ack.json -SchemaFile v1/audio_state.schema.json
Test-Json -Path v1/audio_set.json -SchemaFile v1/audio_set.schema.json
Test-Json -Path v1/audio_set_ack.json -SchemaFile v1/audio_set.schema.json
Test-Json -Path v1/slots_list.json -SchemaFile v1/slots_list.schema.json
Test-Json -Path v1/slots_list_ack.json -SchemaFile v1/slots_list.schema.json
Test-Json -Path v1/screen_get.json -SchemaFile v1/screen_get.schema.json
Test-Json -Path v1/screen_get_ack.json -SchemaFile v1/screen_get.schema.json
Test-Json -Path v1/screen_open.json -SchemaFile v1/screen_open.schema.json
Test-Json -Path v1/screen_open_ack.json -SchemaFile v1/screen_open.schema.json
$message = Get-Content v1/hello.json -Raw | ConvertFrom-Json
$message.version = 2
Test-Json -Json ($message | ConvertTo-Json) -SchemaFile v1/handshake.schema.json -ErrorAction SilentlyContinue
```

[Project overview](../README.md)
