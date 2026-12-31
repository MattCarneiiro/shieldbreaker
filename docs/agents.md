# AI agents

Start a Codex or Claude Code agent on your PC from the tablet, follow what it does, and answer when it asks for an approval. The agent runs on the PC, with your rights, in the folder of a project.

A real conversation with Claude Code from the tablet has not been verified on hardware yet.

## Set up an agent

1. Install Codex or Claude Code on the PC and sign in there. ShieldBreaker uses the agent's own sign-in and settings. It does not read or store its credentials.
2. Register the project folder. See [Projects](projects.md#add-a-project).
3. In the [Windows program](program.md#settings), choose **Settings → Servers and agents** and add the agent. You can add up to four. You can also write [agents.json](configuration.md#agentsjson) yourself.
4. Choose **Save**. The log says how many agents the Host loaded.
5. Read the log. **Skipped agent** names an entry with a problem. In the console, `agent.list` marks an agent with a wrong program path as **not available**.

`program` is the full path of a local `.exe`: `codex.exe` or `claude.exe`. ShieldBreaker was checked with Codex 0.180.0, and the Claude Code support was written for version 2.1.332. Other versions may behave differently.

## Allow what the tablet may do

Each permission starts blocked. Give only the ones you need, in the [Windows program](program.md) or with `dev.allow` in the Host console.

| Permission | What it releases to the tablet |
| --- | --- |
| `agent.read` | The names and kinds of your agents. Titles of saved sessions, which can quote a conversation. The list of sessions with the first line of their first prompt. Everything a session writes: prompts, answers, commands and errors. Its state, notices, changed files with their content, and waiting requests. |
| `agent.prompt` | Start a session, continue a saved one and send prompts. |
| `agent.cancel` | Stop a running turn and end a session. |
| `agent.approve` | Allow or decline what an agent asks to do. Without it, the Host declines every request at once. |

For example:

```text
dev.allow agent.read
```

```text
dev.allow agent.prompt
```

`agent.read` shows text that can hold private data, such as file names and code. To take a permission back, turn its switch off in the Windows program, or type `dev.revoke` with its ID in the console.

## Choose the access of an agent

The **Access** of the agent in the settings, or `access` in `agents.json`, limits what an agent may do without asking.

| `access` | Codex | Claude Code |
| --- | --- | --- |
| `read` | Runs in a read-only sandbox and asks before it changes something. | Uses the `manual` permission mode. |
| `write` | May edit files in the project folder. | Uses the `acceptEdits` permission mode. |

Your own Claude Code settings can still allow tools without asking. Check them. ShieldBreaker never turns approvals off and never gives full access.

## Start or continue a session

1. Put the piece **Agents** on [your screen](deck.md). It allows all four permissions above.
2. On the tablet, tap it, then **Work with an agent** and choose an agent.
3. Choose one of these:

| Choice | What happens |
| --- | --- |
| **New session** | You write a prompt and tap **Send**. Earlier sessions stay. |
| **Current session** | Opens the session of this agent that already runs in the project. |
| **Continue a saved session** | Lists up to 10 saved conversations of the project. Confirm with **Continue**. |

A prompt has 1 to 500 characters. Text that you did not send stays on the tablet while the app is running.

For Codex, saved sessions include conversations that you started in the Codex command line or in VS Code. For Claude Code, the list holds only the conversations that this Host opened, after their first completed turn.

## Follow a session

The session screen shows what you wrote (**You:**), the answers, the commands (**›**), notes and errors. It also shows the state, such as **Working for** a time, **Waiting for your approval** or **Ready.**

- **Prompt** sends the next instruction.
- **Changes** shows the files that the agent reports it added, modified or deleted, with their diffs. Changes made by terminal commands or other programs are not shown. A very long diff is cut.
- **Stop** asks the agent to stop the current turn. If it still works 10 seconds later, the Host ends the session. Changes that the agent already made stay.
- **Close** closes the screen. The agent continues.

The Host keeps the latest 400 events of each session in memory. It never writes them to the console.

## Manage several sessions

**Agents** lists the sessions of all projects. At most four run at a time, and the Host keeps eight, ended ones included. **Open** shows a session. If it belongs to another project, the app asks you to **Switch project** first. **End session** removes an idle session from the list. It does not delete the conversation that the agent saved.

Two sessions with `write` access in one project can change the same file.

## Notices

While the tablet is connected, a banner says when a session finished, failed or ended, or needs an approval. It is not an Android notification, so you see it only in the open app. It needs `agent.read`. **Dismiss** removes it.

## Approvals

When an agent asks to do something, the session shows **Review request**. The request shows the whole command or file change. Allow only what you would run on this PC yourself.

- **Allow** works after you have scrolled to the end. It covers this one action, once.
- **Decline** refuses it.
- **Later** sends nothing.
- A request without an answer is declined after 5 minutes. **Stop** and the end of the session close it too.
- The Host declines a request that it can't show whole on the tablet, such as a very large one. The session says why.
- Hidden and direction characters show as `\uXXXX`, so that nothing hides or reorders the text.
- The buttons ignore a tap on a spot that another app covers.

You need `agent.read` to see a request and `agent.approve` to answer it.

## End and stop from the PC

`agent.list` shows the sessions. `agent.stop` stops every running turn and needs no permission. When the Host exits, it ends its agent programs.

## When something fails

If a session fails with a message about signing in, see [The agent sign-in has expired](troubleshooting.md#the-agent-sign-in-has-expired).

[Documentation index](README.md)
