package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import java.util.UUID

/** One session of any project. The title is the start of its first prompt, and null before it. */
internal data class AgentSessionEntry(
    val project: String,
    val agent: String,
    val title: String?,
    val session: AgentSessionState
)

/** Sessions, the one used latest first. Truncated means that the reply could not hold all of them. */
internal data class AgentSessionList(
    val sessions: List<AgentSessionEntry>,
    val running: Long,
    val limit: Long,
    val truncated: Boolean
)

internal class AgentSessionsRequest(id: UUID = UUID.randomUUID()) :
    DevRequest<AgentSessionList>("agent_sessions", maxReplyBytes = MAX_REPLY_BYTES, id = id) {

    override fun read(status: String, data: Map<String, Any?>?): AgentSessionList? {
        if (status != "ok" || data == null || data.keys != setOf("sessions", "running", "limit", "truncated"))
            return null
        val items = data["sessions"] as? List<*> ?: return null
        if (items.size > MAX_SESSIONS) return null
        val limit = (data["limit"] as? Long)?.takeIf { it in 1..MAX_SESSIONS } ?: return null
        val running = (data["running"] as? Long)?.takeIf { it in 0..limit } ?: return null
        val truncated = data["truncated"] as? Boolean ?: return null
        val sessions = items.map { entry(it) ?: return null }
        return if (sessions.distinctBy { it.session.id }.size == sessions.size)
            AgentSessionList(sessions, running, limit, truncated) else null
    }

    private fun entry(value: Any?): AgentSessionEntry? {
        val map = value as? Map<*, *> ?: return null
        if (map.keys != setOf("project", "agent", "title", "session")) return null
        val title = map["title"]?.let { wire ->
            (wire as? String)?.takeIf { text ->
                text.isNotBlank() && text.length <= MAX_TITLE && text.none { it.isISOControl() }
            } ?: return null
        }
        return AgentSessionEntry(
            (map["project"] as? String)?.takeIf(::validProjectName) ?: return null,
            (map["agent"] as? String)?.takeIf(::validProjectName) ?: return null,
            title,
            readSessionState(map["session"]) ?: return null
        )
    }

    companion object {
        const val MAX_REPLY_BYTES = 4096
        private const val MAX_SESSIONS = 8
        private const val MAX_TITLE = 60
    }
}

internal enum class AgentCloseReply(val wire: String) {
    CLOSED("closed"), BUSY("busy"), GONE("gone"), NO_PROJECT("no_project")
}

/** Ends a session of the selected project that does nothing. */
internal class AgentCloseRequest(session: Long, id: UUID = UUID.randomUUID()) :
    DevRequest<AgentCloseReply>("agent_close", mapOf("session" to session.toString()), id = id) {

    override fun read(status: String, data: Map<String, Any?>?) =
        if (data == null) AgentCloseReply.entries.find { it.wire == status } else null
}

/** Developer menu entry that lists the agent sessions of every project, to open or end them. */
internal object AgentSessionsTool : DevTool {
    override val label = R.string.agent_sessions_menu

    override fun open(menu: DevMenu) {
        menu.submit(AgentSessionsRequest()) { showList(menu, it) }
    }

    private fun showList(menu: DevMenu, reply: AgentSessionList) {
        val context = menu.context
        val title = if (reply.truncated) R.string.agent_sessions_title_truncated else R.string.agent_sessions_title
        val list = AlertDialog.Builder(context)
            .setTitle(context.getString(title, reply.running, reply.limit))
            .setNegativeButton(android.R.string.cancel, null)
        if (reply.sessions.isEmpty()) list.setMessage(R.string.agent_sessions_empty)
        else list.setItems(reply.sessions.map { describe(menu, it) }.toTypedArray()) { _, index ->
            showActions(menu, reply.sessions[index])
        }
        menu.show(list)
    }

    private fun describe(menu: DevMenu, entry: AgentSessionEntry) = menu.context.getString(
        R.string.agent_sessions_entry, entry.agent, entry.project,
        entry.title ?: menu.context.getString(R.string.agent_sessions_untitled),
        entry.session.describe(menu.context))

    private fun showActions(menu: DevMenu, entry: AgentSessionEntry) {
        val title = menu.context.getString(R.string.agent_title, entry.agent, entry.project)
        val actions = arrayOf(R.string.agent_sessions_open, R.string.agent_sessions_end)
        menu.show(AlertDialog.Builder(menu.context).setTitle(title)
            .setItems(actions.map { menu.context.getString(it) }.toTypedArray()) { _, index ->
                if (actions[index] == R.string.agent_sessions_open)
                    openAgentSession(menu, entry.project, entry.agent, entry.session.id)
                // The PC only ends a session of the selected project.
                else inProject(menu, entry.project, title) { confirmEnd(menu, entry, title) }
            }
            .setNegativeButton(android.R.string.cancel, null))
    }

    private fun confirmEnd(menu: DevMenu, entry: AgentSessionEntry, title: String) {
        menu.show(AlertDialog.Builder(menu.context)
            .setTitle(R.string.agent_sessions_end_title)
            .setMessage(menu.context.getString(R.string.agent_sessions_end_confirm, entry.agent, entry.project))
            .setPositiveButton(R.string.agent_sessions_end) { _, _ -> end(menu, entry, title) }
            .setNegativeButton(android.R.string.cancel, null))
    }

    /** Sent once. A lost reply is not repeated, and the list shows what happened. */
    private fun end(menu: DevMenu, entry: AgentSessionEntry, title: String) {
        val sent = menu.submit(AgentCloseRequest(entry.session.id)) { reply ->
            if (reply == AgentCloseReply.CLOSED || reply == AgentCloseReply.GONE) menu.onSessionSeen(entry.session.id)
            when (reply) {
                AgentCloseReply.CLOSED -> open(menu)
                AgentCloseReply.BUSY -> tell(menu, title, menu.context.getString(R.string.agent_sessions_busy))
                AgentCloseReply.GONE -> tell(menu, title, menu.context.getString(R.string.agent_prompt_gone))
                AgentCloseReply.NO_PROJECT -> tell(menu, title, menu.context.getString(R.string.task_no_project))
            }
        }
        if (!sent) tell(menu, title, menu.context.getString(R.string.agent_prompt_not_sent))
    }
}

/** Opens the screen of a session. Another project is only selected after the user agrees. */
internal fun openAgentSession(menu: DevMenu, project: String, agent: String, session: Long) =
    inProject(menu, project, menu.context.getString(R.string.agent_title, agent, project)) {
        AgentSessionDialog(menu, project, agent, session).show()
    }

/** Runs the action once the project of a session is selected. Nothing runs when it can't be selected. */
private fun inProject(menu: DevMenu, project: String, title: String, action: () -> Unit) {
    val projects = menu.projects
    if (projects == null || projects.current == project) return action()
    menu.show(AlertDialog.Builder(menu.context).setTitle(title)
        .setMessage(menu.context.getString(R.string.agent_switch_project, project))
        .setPositiveButton(R.string.agent_switch) { _, _ -> switchTo(menu, projects, project, title, action) }
        .setNegativeButton(android.R.string.cancel, null))
}

private fun switchTo(menu: DevMenu, projects: ProjectSelector, project: String, title: String, action: () -> Unit) {
    val failed = menu.context.getString(R.string.agent_switch_failed, project)
    val wait = menu.show(AlertDialog.Builder(menu.context).setTitle(title)
        .setMessage(menu.context.getString(R.string.agent_switching, project))
        .setNegativeButton(android.R.string.cancel, null))
    val sent = projects.select(project) { selected ->
        // A closed wait dialog means that the user gave up.
        if (wait.isShowing) {
            wait.dismiss()
            if (selected) action() else tell(menu, title, failed)
        }
    }
    if (!sent) tell(menu, title, failed)
}

private fun tell(menu: DevMenu, title: String, message: String) {
    menu.show(AlertDialog.Builder(menu.context).setTitle(title).setMessage(message)
        .setPositiveButton(android.R.string.ok, null))
}
