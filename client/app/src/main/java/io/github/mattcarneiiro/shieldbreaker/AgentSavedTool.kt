package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.os.Handler
import android.os.Looper
import java.text.DateFormat
import java.util.Date
import java.util.UUID

/** A conversation on the PC that the agent can continue. Updated is in Unix seconds. */
internal data class SavedSession(val id: String, val title: String, val updated: Long)

internal sealed interface SavedReply {
    /** The Host is still searching. */
    data object Loading : SavedReply
    data object NoProject : SavedReply
    data object NotFound : SavedReply
    data object Failed : SavedReply
    data class Listed(val project: String, val agent: String, val sessions: List<SavedSession>) : SavedReply
}

internal class AgentSavedRequest(agent: String, id: UUID = UUID.randomUUID()) :
    DevRequest<SavedReply>("agent_saved", mapOf("agent" to agent), MAX_REPLY_BYTES, id) {

    override fun read(status: String, data: Map<String, Any?>?): SavedReply? {
        if (status == "ok") return data?.let(::listed)
        if (data != null) return null
        return when (status) {
            "loading" -> SavedReply.Loading
            "no_project" -> SavedReply.NoProject
            "not_found" -> SavedReply.NotFound
            "failed" -> SavedReply.Failed
            else -> null
        }
    }

    private fun listed(data: Map<String, Any?>): SavedReply.Listed? {
        if (data.keys != setOf("project", "agent", "sessions")) return null
        val project = (data["project"] as? String)?.takeIf(::validProjectName) ?: return null
        val agent = (data["agent"] as? String)?.takeIf(::validProjectName) ?: return null
        val items = data["sessions"] as? List<*> ?: return null
        if (items.size > MAX_SESSIONS) return null
        val sessions = items.map { session(it) ?: return null }
        return if (sessions.distinctBy { it.id }.size == sessions.size) SavedReply.Listed(project, agent, sessions)
        else null
    }

    private fun session(value: Any?): SavedSession? {
        val map = value as? Map<*, *> ?: return null
        if (map.keys != setOf("id", "title", "updated")) return null
        return SavedSession(
            (map["id"] as? String)?.takeIf(SESSION_ID::matches) ?: return null,
            (map["title"] as? String)?.takeIf { title ->
                title.isNotBlank() && title.length <= MAX_TITLE && title.none { it.isISOControl() }
            } ?: return null,
            (map["updated"] as? Long)?.takeIf { it in 0..MAX_UNIX_SECONDS } ?: return null
        )
    }

    companion object {
        const val MAX_REPLY_BYTES = 4096
        private const val MAX_SESSIONS = 10
        private const val MAX_TITLE = 80
        private const val MAX_UNIX_SECONDS = 253_402_300_799L
        private val SESSION_ID = Regex("[A-Za-z0-9_-]{1,64}")
    }
}

internal enum class ResumeStatus(val wire: String, val message: Int) {
    RESUMED("resumed", R.string.agent_session_ready),
    NO_PROJECT("no_project", R.string.task_no_project),
    NOT_FOUND("not_found", R.string.agent_resume_not_found),
    BUSY("busy", R.string.agent_resume_busy),
    LIMIT("limit", R.string.agent_resume_limit),
    FAILED("failed", R.string.agent_resume_failed)
}

/** The session number is only set when the conversation resumed. */
internal data class ResumeReply(val status: ResumeStatus, val session: Long = 0)

internal class AgentResumeRequest(agent: String, saved: String, id: UUID = UUID.randomUUID()) :
    DevRequest<ResumeReply>("agent_resume", mapOf("agent" to agent, "saved" to saved), id = id) {

    override fun read(status: String, data: Map<String, Any?>?): ResumeReply? {
        val result = ResumeStatus.entries.find { it.wire == status } ?: return null
        if (result != ResumeStatus.RESUMED) return if (data == null) ResumeReply(result) else null
        if (data == null || data.keys != setOf("session")) return null
        return (data["session"] as? Long)?.takeIf { it > 0 }?.let { ResumeReply(result, it) }
    }
}

/** Opens a session that the Host started. The session screen replaces this message. */
internal fun openSession(menu: DevMenu, project: String, agent: AgentInfo, session: Long) {
    menu.show(AlertDialog.Builder(menu.context)
        .setTitle(menu.context.getString(R.string.agent_title, agent.name, project))
        .setMessage(menu.context.getString(R.string.agent_session_ready, session))
        .setPositiveButton(android.R.string.ok, null))
}

/** Agent option that lists the saved conversations of the project and continues one. */
internal object ResumeOption : AgentOption {
    override val label = R.string.agent_resume
    override fun open(menu: DevMenu, project: String, agent: AgentInfo) = SavedSearch(menu, project, agent).ask()
}

/** Asks again while the Host searches. Closing the wait dialog ends the questions. */
private class SavedSearch(private val menu: DevMenu, private val project: String, private val agent: AgentInfo) {
    private val handler = Handler(Looper.getMainLooper())
    private var wait: AlertDialog? = null
    private var repeats = 0
    private val again = Runnable { if (wait?.isShowing == true) ask() }
    private val title get() = menu.context.getString(R.string.agent_title, agent.name, project)

    fun ask() {
        val sent = menu.submit(AgentSavedRequest(agent.name)) { reply ->
            // There is no wait dialog before the first reply. A closed one means that the reader gave up.
            if (wait?.isShowing != false) handle(reply)
        }
        // Another request is waiting. Try again later.
        if (!sent) repeat()
    }

    private fun handle(reply: SavedReply) {
        when (reply) {
            SavedReply.Loading -> repeat()
            SavedReply.NoProject -> tell(R.string.task_no_project)
            SavedReply.NotFound -> tell(R.string.agent_saved_not_found)
            SavedReply.Failed -> tell(R.string.agent_saved_failed)
            is SavedReply.Listed ->
                if (reply.project == project && reply.agent == agent.name) list(reply.sessions)
                else tell(R.string.agent_saved_failed)
        }
    }

    private fun repeat() {
        if (repeats == MAX_REPEATS) return tell(R.string.agent_saved_slow)
        repeats++
        if (wait == null) {
            wait = menu.show(AlertDialog.Builder(menu.context).setTitle(title)
                .setMessage(R.string.agent_saved_loading)
                .setNegativeButton(android.R.string.cancel, null))
                .apply { setOnDismissListener { handler.removeCallbacks(again) } }
        }
        handler.postDelayed(again, REPEAT_MILLIS)
    }

    private fun list(sessions: List<SavedSession>) {
        if (sessions.isEmpty()) return tell(R.string.agent_saved_empty)
        val time = DateFormat.getDateTimeInstance(DateFormat.MEDIUM, DateFormat.SHORT)
        val entries = sessions.map {
            menu.context.getString(R.string.agent_saved_entry, it.title, time.format(Date(it.updated * 1000)))
        }
        menu.show(AlertDialog.Builder(menu.context).setTitle(title)
            .setItems(entries.toTypedArray()) { _, index -> confirm(sessions[index]) }
            .setNegativeButton(android.R.string.cancel, null))
    }

    private fun confirm(saved: SavedSession) {
        menu.show(AlertDialog.Builder(menu.context)
            .setTitle(R.string.agent_resume_title)
            .setMessage(menu.context.getString(R.string.agent_resume_confirm, saved.title, agent.name, project))
            .setPositiveButton(R.string.agent_resume_continue) { _, _ -> resume(saved) }
            .setNegativeButton(android.R.string.cancel, null))
    }

    /** Sent once. A lost reply is never repeated, because it could start the agent twice. */
    private fun resume(saved: SavedSession) {
        menu.submit(AgentResumeRequest(agent.name, saved.id)) { reply ->
            if (reply.status == ResumeStatus.RESUMED) openSession(menu, project, agent, reply.session)
            else tell(reply.status.message)
        }
    }

    private fun tell(message: Int) {
        menu.show(AlertDialog.Builder(menu.context).setTitle(title).setMessage(message)
            .setPositiveButton(android.R.string.ok, null))
    }

    private companion object {
        const val REPEAT_MILLIS = 1_000L
        const val MAX_REPEATS = 12
    }
}
