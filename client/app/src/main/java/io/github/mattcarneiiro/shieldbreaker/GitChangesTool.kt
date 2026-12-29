package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.os.Handler
import android.os.Looper
import java.util.UUID

/** A tracked file with staged or unstaged changes, without its diff. A long path is shortened in the middle. */
internal data class GitChangeInfo(
    val id: Long,
    val path: String,
    val staged: Boolean,
    val kind: AgentChangeKind,
    val added: Long,
    val removed: Long,
    val binary: Boolean
)

/** Why there is no list or no diff. */
internal enum class GitProblem(val wire: String, val message: Int) {
    NO_PROJECT("no_project", R.string.git_no_project),
    NOT_REPOSITORY("not_repository", R.string.git_not_repository),
    UNAVAILABLE("git_unavailable", R.string.git_unavailable),
    FAILED("failed", R.string.git_changes_failed),
    GONE("gone", R.string.git_change_gone)
}

internal sealed interface GitChangesReply {
    data class Problem(val value: GitProblem) : GitChangesReply

    /** Staged files first. Skipped means that the PC has more changes than this list. */
    data class Changes(val project: String, val changes: List<GitChangeInfo>, val skipped: Boolean) : GitChangesReply
}

internal sealed interface GitChangeReply {
    data class Problem(val value: GitProblem) : GitChangeReply

    /** One part of a diff. A null next means that this is the last one. */
    data class Part(val path: String, val text: String, val next: Long?, val truncated: Boolean) : GitChangeReply
}

private fun problem(status: String, data: Map<String, Any?>?) =
    if (data == null) GitProblem.entries.find { it.wire == status } else null

internal class GitChangesRequest(id: UUID = UUID.randomUUID()) :
    DevRequest<GitChangesReply>("git_changes", maxReplyBytes = MAX_REPLY_BYTES, id = id) {

    override fun read(status: String, data: Map<String, Any?>?): GitChangesReply? =
        if (status == "ok") data?.let(::changes)
        else problem(status, data)?.takeIf { it != GitProblem.GONE }?.let(GitChangesReply::Problem)

    private fun changes(data: Map<String, Any?>): GitChangesReply.Changes? {
        if (data.keys != setOf("project", "changes", "skipped")) return null
        val items = data["changes"] as? List<*> ?: return null
        if (items.size > MAX_CHANGES) return null
        val changes = items.map { change(it) ?: return null }
        if (changes.distinctBy { it.id }.size != changes.size) return null
        return GitChangesReply.Changes(
            (data["project"] as? String)?.takeIf(::validProjectName) ?: return null,
            changes,
            data["skipped"] as? Boolean ?: return null
        )
    }

    private fun change(value: Any?): GitChangeInfo? {
        val map = value as? Map<*, *> ?: return null
        if (map.keys != setOf("id", "path", "staged", "kind", "added", "removed", "binary")) return null
        return GitChangeInfo(
            (map["id"] as? Long)?.takeIf { it > 0 } ?: return null,
            (map["path"] as? String)?.takeIf(::validPath) ?: return null,
            map["staged"] as? Boolean ?: return null,
            changeKind(map["kind"]) ?: return null,
            (map["added"] as? Long)?.takeIf { it >= 0 } ?: return null,
            (map["removed"] as? Long)?.takeIf { it >= 0 } ?: return null,
            map["binary"] as? Boolean ?: return null
        )
    }

    companion object {
        const val MAX_REPLY_BYTES = 16 * 1024
        private const val MAX_CHANGES = 200
    }
}

internal class GitChangeRequest(change: Long, private val position: Long, id: UUID = UUID.randomUUID()) :
    DevRequest<GitChangeReply>("git_change", mapOf("change" to "$change:$position"), MAX_REPLY_BYTES, id) {

    override fun read(status: String, data: Map<String, Any?>?): GitChangeReply? =
        if (status == "ok") data?.let(::part) else problem(status, data)?.let(GitChangeReply::Problem)

    private fun part(data: Map<String, Any?>): GitChangeReply.Part? {
        if (data.keys != setOf("path", "text", "next", "truncated")) return null
        val text = data["text"] as? String ?: return null
        if (text.any { it.isISOControl() && it != '\n' && it != '\t' }) return null
        // A position that doesn't move forward would ask for the same part again and again.
        val next = data["next"]?.let { value -> (value as? Long)?.takeIf { it > position } ?: return null }
        return GitChangeReply.Part(
            (data["path"] as? String)?.takeIf(::validPath) ?: return null,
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
 * The uncommitted changes of the selected project: first the files, then the diff of one of them. Back returns one
 * screen, from the list to the Git status. Nothing is kept after the screens close.
 */
internal class GitChangesScreen(private val menu: DevMenu, private val project: String, private val back: () -> Unit) {
    private val handler = Handler(Looper.getMainLooper())

    fun show() {
        val loading = present(builder().setMessage(R.string.agent_changes_loading), back)
        menu.submitFor(loading, handler, GitChangesRequest(), ::list)
    }

    private fun list(reply: GitChangesReply) {
        val builder = builder()
        when (reply) {
            is GitChangesReply.Problem -> builder.setMessage(reply.value.message)
            is GitChangesReply.Changes -> {
                if (reply.skipped)
                    builder.setTitle(menu.context.getString(R.string.git_changes_title_partial, project))
                if (reply.changes.isEmpty()) builder.setMessage(R.string.git_changes_empty)
                else builder.setItems(reply.changes.map {
                    menu.context.getString(R.string.agent_change_entry, it.path, summary(it))
                }.toTypedArray()) { _, index -> diff(reply.changes[index]) }
            }
        }
        present(builder.setNeutralButton(R.string.git_refresh) { _, _ -> show() }, back)
    }

    private fun summary(change: GitChangeInfo): String {
        val context = menu.context
        val place = context.getString(if (change.staged) R.string.git_change_staged else R.string.git_change_unstaged)
        val kind = context.getString(change.kind.label)
        return if (change.binary) context.getString(R.string.git_change_binary, place, kind)
        else context.getString(R.string.git_change_summary, place, kind, change.added, change.removed)
    }

    private fun diff(change: GitChangeInfo) {
        val builder = builder()
        val page = DiffPage(builder.context, change.path, summary(change))
        page.tell(R.string.agent_session_loading)
        val dialog = present(builder.setView(page.view), ::show)

        fun read(position: Long) {
            menu.submitFor(dialog, handler, GitChangeRequest(change.id, position)) { reply ->
                when (reply) {
                    is GitChangeReply.Problem -> page.tell(reply.value.message)
                    is GitChangeReply.Part -> {
                        val next = reply.next
                        page.path = reply.path
                        page.lines.add(reply.text, last = next == null)
                        page.tell(when {
                            next != null -> R.string.agent_session_loading
                            reply.truncated -> R.string.agent_change_cut
                            page.lines.isEmpty -> R.string.agent_change_empty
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
        .setTitle(menu.context.getString(R.string.git_changes_title, project))

    private fun present(builder: AlertDialog.Builder, back: () -> Unit) = menu.show(builder
        .setNegativeButton(R.string.agent_changes_back) { _, _ -> back() }
        // The Back key does the same. A lost connection only dismisses, so it opens nothing.
        .setOnCancelListener { back() })
}
