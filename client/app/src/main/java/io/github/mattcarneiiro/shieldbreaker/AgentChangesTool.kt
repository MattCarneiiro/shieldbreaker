package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.os.Handler
import android.os.Looper
import android.widget.LinearLayout
import android.widget.TextView
import java.util.UUID

internal enum class AgentChangeKind(val wire: String, val label: Int) {
    ADDED("added", R.string.agent_change_added),
    MODIFIED("modified", R.string.agent_change_modified),
    DELETED("deleted", R.string.agent_change_deleted)
}

/** A file that the session changed, without its diff. A long path is shortened in the middle. */
internal data class AgentChangeInfo(
    val id: Long,
    val path: String,
    val kind: AgentChangeKind,
    val added: Long,
    val removed: Long,
    val truncated: Boolean
)

internal sealed interface AgentChangesReply {
    data object NoProject : AgentChangesReply
    data object Gone : AgentChangesReply

    /** Newest first. Skipped means that the PC has or had more changes than this list. */
    data class Changes(val agent: String, val changes: List<AgentChangeInfo>, val skipped: Boolean) : AgentChangesReply
}

/** One part of a diff. A null next means that this is the last one. */
internal data class AgentChangePart(
    val path: String,
    val kind: AgentChangeKind,
    val text: String,
    val next: Long?,
    val truncated: Boolean
)

internal sealed interface AgentChangeReply {
    data object NoProject : AgentChangeReply
    data object Gone : AgentChangeReply
    data class Part(val value: AgentChangePart) : AgentChangeReply
}

private fun validPath(path: String) = path.isNotEmpty() && path.none(Char::isISOControl)

private fun changeKind(value: Any?) = AgentChangeKind.entries.find { it.wire == value }

internal class AgentChangesRequest(session: Long, id: UUID = UUID.randomUUID()) :
    DevRequest<AgentChangesReply>("agent_changes", mapOf("session" to session.toString()), MAX_REPLY_BYTES, id) {

    override fun read(status: String, data: Map<String, Any?>?): AgentChangesReply? = when (status) {
        "no_project" -> if (data == null) AgentChangesReply.NoProject else null
        "gone" -> if (data == null) AgentChangesReply.Gone else null
        "ok" -> data?.let(::changes)
        else -> null
    }

    private fun changes(data: Map<String, Any?>): AgentChangesReply.Changes? {
        if (data.keys != setOf("agent", "changes", "skipped")) return null
        val items = data["changes"] as? List<*> ?: return null
        if (items.size > MAX_CHANGES) return null
        val changes = items.map { change(it) ?: return null }
        if (changes.distinctBy { it.id }.size != changes.size) return null
        return AgentChangesReply.Changes(
            (data["agent"] as? String)?.takeIf(::validProjectName) ?: return null,
            changes,
            data["skipped"] as? Boolean ?: return null
        )
    }

    private fun change(value: Any?): AgentChangeInfo? {
        val map = value as? Map<*, *> ?: return null
        if (map.keys != setOf("id", "path", "kind", "added", "removed", "truncated")) return null
        return AgentChangeInfo(
            (map["id"] as? Long)?.takeIf { it > 0 } ?: return null,
            (map["path"] as? String)?.takeIf(::validPath) ?: return null,
            changeKind(map["kind"]) ?: return null,
            (map["added"] as? Long)?.takeIf { it >= 0 } ?: return null,
            (map["removed"] as? Long)?.takeIf { it >= 0 } ?: return null,
            map["truncated"] as? Boolean ?: return null
        )
    }

    companion object {
        const val MAX_REPLY_BYTES = 8 * 1024
        private const val MAX_CHANGES = 50
    }
}

internal class AgentChangeRequest(
    session: Long,
    change: Long,
    private val position: Long,
    id: UUID = UUID.randomUUID()
) : DevRequest<AgentChangeReply>("agent_change", mapOf("change" to "$session:$change:$position"), MAX_REPLY_BYTES, id) {

    override fun read(status: String, data: Map<String, Any?>?): AgentChangeReply? = when (status) {
        "no_project" -> if (data == null) AgentChangeReply.NoProject else null
        "gone" -> if (data == null) AgentChangeReply.Gone else null
        "ok" -> data?.let(::part)?.let(AgentChangeReply::Part)
        else -> null
    }

    private fun part(data: Map<String, Any?>): AgentChangePart? {
        if (data.keys != setOf("path", "kind", "text", "next", "truncated")) return null
        val text = data["text"] as? String ?: return null
        if (text.any { it.isISOControl() && it != '\n' && it != '\t' }) return null
        // A position that doesn't move forward would ask for the same part again and again.
        val next = data["next"]?.let { value -> (value as? Long)?.takeIf { it > position } ?: return null }
        return AgentChangePart(
            (data["path"] as? String)?.takeIf(::validPath) ?: return null,
            changeKind(data["kind"]) ?: return null,
            text,
            next,
            data["truncated"] as? Boolean ?: return null
        )
    }

    companion object {
        const val MAX_REPLY_BYTES = 16 * 1024
    }
}

/**
 * The files that one session changed: first the list, then the diff of one file. Back returns one screen, from the
 * list to where the user came from. Nothing is kept after the screens close.
 */
internal class AgentChangesScreen(
    private val menu: DevMenu,
    private val project: String,
    private val agent: String,
    private val session: Long,
    private val back: () -> Unit
) {
    private val handler = Handler(Looper.getMainLooper())

    fun show() {
        val loading = present(builder().setMessage(R.string.agent_changes_loading), back)
        request(loading, AgentChangesRequest(session), ::list)
    }

    private fun list(reply: AgentChangesReply) {
        val builder = builder()
        when (reply) {
            AgentChangesReply.NoProject -> builder.setMessage(R.string.task_no_project)
            AgentChangesReply.Gone -> builder.setMessage(R.string.agent_prompt_gone)
            is AgentChangesReply.Changes -> {
                if (reply.skipped) builder.setTitle(
                    menu.context.getString(R.string.agent_changes_title_partial, agent, project))
                if (reply.changes.isEmpty()) builder.setMessage(R.string.agent_changes_empty)
                else builder.setItems(reply.changes.map(::entry).toTypedArray()) { _, index ->
                    diff(reply.changes[index])
                }
            }
        }
        present(builder, back)
    }

    private fun entry(change: AgentChangeInfo): String {
        val summary = summary(change)
        return menu.context.getString(R.string.agent_change_entry, change.path,
            if (change.truncated) menu.context.getString(R.string.agent_change_entry_cut, summary) else summary)
    }

    private fun summary(change: AgentChangeInfo) = menu.context.getString(R.string.agent_change_summary,
        menu.context.getString(change.kind.label), change.added, change.removed)

    private fun diff(change: AgentChangeInfo) {
        val builder = builder()
        val context = builder.context
        val density = context.resources.displayMetrics.density
        val status = TextView(context).apply {
            setTextAppearance(android.R.style.TextAppearance_Material_Body1)
            setPadding(0, 0, 0, (8 * density).toInt())
            maxLines = 6
        }
        val view = AgentDiffView(context)
        // The list may shorten the path, and the first part brings the whole one.
        var path = change.path
        fun tell(note: Int?) {
            status.text = listOfNotNull(path, summary(change), note?.let(context::getString)).joinToString("\n")
        }
        tell(R.string.agent_session_loading)
        val dialog = present(builder.setView(LinearLayout(context).apply {
            orientation = LinearLayout.VERTICAL
            setPadding((24 * density).toInt(), (8 * density).toInt(), (24 * density).toInt(), (8 * density).toInt())
            // Take all the space that the dialog can get, so that nothing moves while parts arrive.
            minimumWidth = context.resources.displayMetrics.widthPixels
            minimumHeight = context.resources.displayMetrics.heightPixels
            addView(status)
            addView(view, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, 0, 1f))
        }), ::show)

        fun read(position: Long) {
            request(dialog, AgentChangeRequest(session, change.id, position)) { reply ->
                when (reply) {
                    AgentChangeReply.NoProject -> tell(R.string.task_no_project)
                    AgentChangeReply.Gone -> tell(R.string.agent_change_gone)
                    is AgentChangeReply.Part -> {
                        val part = reply.value
                        val next = part.next
                        path = part.path
                        view.add(part.text, last = next == null)
                        tell(when {
                            next != null -> R.string.agent_session_loading
                            part.truncated -> R.string.agent_change_cut
                            view.isEmpty -> R.string.agent_change_empty
                            else -> null
                        })
                        // Let the screen draw this part before the next one.
                        if (next != null) handler.post { read(next) }
                    }
                }
            }
        }
        read(0)
    }

    private fun builder() = AlertDialog.Builder(menu.context)
        .setTitle(menu.context.getString(R.string.agent_changes_title, agent, project))

    private fun present(builder: AlertDialog.Builder, back: () -> Unit) = menu.show(builder
        .setNegativeButton(R.string.agent_changes_back) { _, _ -> back() }
        // The Back key does the same. A lost connection only dismisses, so it opens nothing.
        .setOnCancelListener { back() })

    /** Sends as soon as no other request is waiting, as long as the dialog is open. */
    private fun <T : Any> request(dialog: AlertDialog, request: DevRequest<T>, onReply: (T) -> Unit) {
        if (!dialog.isShowing) return
        val sent = menu.submit(request) { if (dialog.isShowing) onReply(it) }
        if (!sent) handler.postDelayed({ request(dialog, request, onReply) }, RETRY_MILLIS)
    }

    private companion object {
        const val RETRY_MILLIS = 250L
    }
}
