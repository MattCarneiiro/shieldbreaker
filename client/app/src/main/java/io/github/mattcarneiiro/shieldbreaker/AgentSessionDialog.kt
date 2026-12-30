package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.graphics.Typeface
import android.os.Handler
import android.os.Looper
import android.text.SpannableStringBuilder
import android.text.Spanned
import android.text.style.ForegroundColorSpan
import android.text.style.StyleSpan
import android.text.style.TypefaceSpan
import android.view.View
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import java.util.UUID

internal enum class AgentEventKind(val wire: String) {
    PROMPT("prompt"), MESSAGE("message"), ACTIVITY("activity"), NOTICE("notice"), ERROR("error")
}

internal data class AgentEventLine(val kind: AgentEventKind, val text: String)

/** One part of a session's events. The cursor asks for the next part. */
internal data class AgentEventsPart(
    val agent: String,
    val session: AgentSessionState,
    val cursor: String,
    val events: List<AgentEventLine>,
    val skipped: Boolean,
    val more: Boolean
)

internal sealed interface AgentEventsReply {
    data object NoProject : AgentEventsReply
    data object Gone : AgentEventsReply
    data class Part(val value: AgentEventsPart) : AgentEventsReply
}

/** The cursor is "session:position". Position 0 starts at the oldest event that the Host still has. */
internal class AgentEventsRequest(private val cursor: String, id: UUID = UUID.randomUUID()) :
    DevRequest<AgentEventsReply>("agent_events", mapOf("cursor" to cursor), MAX_REPLY_BYTES, id) {

    override fun read(status: String, data: Map<String, Any?>?): AgentEventsReply? = when (status) {
        "no_project" -> if (data == null) AgentEventsReply.NoProject else null
        "gone" -> if (data == null) AgentEventsReply.Gone else null
        "ok" -> data?.let(::part)?.let(AgentEventsReply::Part)
        else -> null
    }

    private fun part(data: Map<String, Any?>): AgentEventsPart? {
        if (data.keys != setOf("agent", "session", "cursor", "events", "skipped", "more")) return null
        val session = readSessionState(data["session"]) ?: return null
        val next = (data["cursor"] as? String)?.takeIf(CURSOR::matches) ?: return null
        // A part of another session never belongs on this screen.
        val asked = cursor.substringBefore(':')
        if (session.id.toString() != asked || next.substringBefore(':') != asked) return null
        val items = data["events"] as? List<*> ?: return null
        return AgentEventsPart(
            (data["agent"] as? String)?.takeIf(::validProjectName) ?: return null,
            session,
            next,
            items.map { line(it) ?: return null },
            data["skipped"] as? Boolean ?: return null,
            data["more"] as? Boolean ?: return null
        )
    }

    private fun line(value: Any?): AgentEventLine? {
        val map = value as? Map<*, *> ?: return null
        if (map.keys != setOf("kind", "text")) return null
        val text = map["text"] as? String ?: return null
        if (text.isEmpty() || text.any { it.isISOControl() && it != '\n' && it != '\t' }) return null
        return AgentEventLine(AgentEventKind.entries.find { it.wire == map["kind"] } ?: return null, text)
    }

    companion object {
        const val MAX_REPLY_BYTES = 8 * 1024
        private val CURSOR = Regex("(0|[1-9][0-9]{0,17}):(0|[1-9][0-9]{0,17})")
    }
}

internal enum class CancelReply(val wire: String) {
    REQUESTED("requested"), IDLE("idle"), GONE("gone"), NO_PROJECT("no_project")
}

/** Asks the PC to stop the running turn of a session. */
internal class AgentCancelRequest(session: Long, id: UUID = UUID.randomUUID()) :
    DevRequest<CancelReply>("agent_cancel", mapOf("session" to session.toString()), id = id) {

    override fun read(status: String, data: Map<String, Any?>?) =
        if (data == null) CancelReply.entries.find { it.wire == status } else null
}

/**
 * The screen of one agent session. While it is visible it asks for news, often while the agent works, less often
 * while it is idle and not at all after it ended. It keeps the latest text in memory only.
 */
internal class AgentSessionDialog(
    private val menu: DevMenu,
    private val project: String,
    private val agent: String,
    private val session: Long
) {
    private val builder = GlassDialog(menu.context)
    private val context = builder.context
    private val status = TextView(context).apply {
        Look.heading(this)
        setPadding(0, 0, 0, dp(8))
        setText(R.string.agent_session_loading)
    }
    private val output = TextView(context).apply {
        textSize = 15f
        setLineSpacing(0f, 1.15f)
    }
    private val scroll = ScrollView(context).apply {
        Look.page(this)
        addView(output)
    }
    private val changes = ShardButton(context).apply {
        form = ShardButton.Form.CHIP
        icon = R.drawable.glyph_git
        setText(R.string.agent_changes)
        setOnClickListener { AgentChangesScreen(menu, project, agent, session, ::reopen).show() }
    }
    private val review = ShardButton(context).apply {
        form = ShardButton.Form.CHIP
        icon = R.drawable.glyph_warn
        tone = Tone.HEAT
        setText(R.string.agent_review_request)
        visibility = View.GONE
        setOnClickListener { review() }
    }
    // Buttons for the session, above the text, so that the dialog's own buttons keep their places. The one that comes
    // and goes is last.
    private val actions = LinearLayout(context).apply {
        setPadding(0, 0, 0, dp(8))
        addView(changes)
        addView(review)
    }
    private var follow = true
    private val handler = Handler(Looper.getMainLooper())
    private val shown = SpannableStringBuilder()
    private var previous: AgentEventKind? = null
    private var cursor = "$session:0"
    private var runState: AgentRunState? = null
    // Stop was tapped and the turn has not ended yet.
    private var stopping = false
    // Stop was tapped and waits for the connection to be free.
    private var stopQueued = false
    private lateinit var dialog: AlertDialog
    private val tick = Runnable {
        if (dialog.isShowing) {
            if (stopQueued) sendStop() else read()
        }
    }

    init {
        // The new height is only known after the layout.
        output.addOnLayoutChangeListener { _, _, _, _, _, _, _, _, _ ->
            if (follow) scroll.scrollTo(0, output.height)
        }
    }

    fun show() {
        dialog = menu.show(builder
            .setTitle(context.getString(R.string.agent_title, agent, project))
            .setView(LinearLayout(context).apply {
                orientation = LinearLayout.VERTICAL
                setPadding(dp(24), dp(8), dp(24), dp(8))
                // Take all the space that the dialog can get, so that no button moves while text arrives.
                minimumWidth = context.resources.displayMetrics.widthPixels
                minimumHeight = context.resources.displayMetrics.heightPixels
                addView(status)
                addView(actions)
                addView(scroll, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, 0, 1f))
            })
            .setPositiveButton(R.string.agent_session_close, null)
            .setNeutralButton(R.string.agent_session_prompt) { _, _ -> prompt() }
            .setNegativeButton(R.string.agent_session_stop, null))
        menu.sessionOpened(dialog, session)
        // Closing, a lost connection and a stopped Activity all dismiss the dialog.
        dialog.setOnDismissListener { handler.removeCallbacks(tick) }
        // A plain button listener would close the screen.
        stopButton.setOnClickListener { stop() }
        // A prompt is only possible once the agent is known to be idle, and Stop once it is known to work.
        promptButton.isEnabled = false
        updateStop()
        read()
    }

    private val promptButton get() = dialog.getButton(AlertDialog.BUTTON_NEUTRAL)
    private val stopButton get() = dialog.getButton(AlertDialog.BUTTON_NEGATIVE)

    private val canStop get() = runState == AgentRunState.WORKING || runState == AgentRunState.WAITING

    private fun stop() {
        stopping = true
        stopQueued = true
        updateStop()
        sendStop()
    }

    private fun sendStop() {
        val sent = menu.submit(AgentCancelRequest(session)) { reply ->
            if (dialog.isShowing) {
                // After requested, the state tells when the turn ended. Otherwise there is nothing to wait for.
                if (reply != CancelReply.REQUESTED) stopping = false
                updateStop()
                schedule(0)
            }
        }
        if (sent) stopQueued = false else schedule(RETRY_MILLIS)
    }

    private fun updateStop() {
        stopButton.setText(if (stopping) R.string.agent_session_stopping else R.string.agent_session_stop)
        stopButton.isEnabled = canStop && !stopping
    }

    private fun prompt() {
        AgentPromptForm(menu, project, agent, session, ::reopen) { sent ->
            AgentSessionDialog(menu, project, agent, sent).show()
        }.show()
    }

    private fun reopen() = AgentSessionDialog(menu, project, agent, session).show()

    private fun review() = AgentApprovalDialog(menu, project, agent, session, ::reopen).show()

    private fun read() {
        val sent = menu.submit(AgentEventsRequest(cursor)) { reply ->
            if (dialog.isShowing) receive(reply)
        }
        // Another request is waiting. Try again later.
        if (!sent) schedule(RETRY_MILLIS)
    }

    private fun receive(reply: AgentEventsReply) {
        // Without its project or its session nothing more can arrive. The text stays.
        if (reply !is AgentEventsReply.Part) {
            tell(context.getString(
                if (reply == AgentEventsReply.Gone) R.string.agent_prompt_gone else R.string.task_no_project))
            promptButton.isEnabled = false
            changes.isEnabled = false
            review.visibility = View.GONE
            runState = null
            stopping = false
            stopQueued = false
            updateStop()
            return
        }
        val part = reply.value
        cursor = part.cursor
        val state = part.session.state
        tell(part.session.describe(context))
        promptButton.isEnabled = state == AgentRunState.IDLE
        runState = state
        review.visibility = if (state == AgentRunState.WAITING) View.VISIBLE else View.GONE
        // Once the turn ended, a Stop that was not sent yet must never reach a later one.
        if (!canStop) {
            stopping = false
            stopQueued = false
        }
        updateStop()
        append(part)
        when {
            stopQueued || part.more -> schedule(0)
            state.busy -> schedule(REFRESH_MILLIS)
            state == AgentRunState.IDLE -> schedule(IDLE_MILLIS)
        }
    }

    private fun schedule(delay: Long) {
        handler.removeCallbacks(tick)
        handler.postDelayed(tick, delay)
    }

    private fun tell(message: String) {
        if (status.text.toString() != message) status.text = message
    }

    private fun append(part: AgentEventsPart) {
        if (part.skipped) {
            separate(null)
            styled(context.getString(R.string.agent_events_skipped), StyleSpan(Typeface.ITALIC))
        }
        part.events.forEach(::add)
        if (shown.length > MAX_CHARS) {
            // Drop whole lines when possible, so the first visible line stays readable.
            val cut = shown.length - MAX_CHARS
            val line = shown.indexOf('\n', cut)
            shown.delete(0, if (line in cut until cut + 1_000) line + 1 else cut)
        }
        val empty = shown.isEmpty()
        if (empty && output.text.isNotEmpty() || !empty && !part.skipped && part.events.isEmpty()) return
        // Follow new events only while the reader is at the end.
        follow = scroll.scrollY + scroll.height >= output.height - dp(24)
        if (empty) output.setText(R.string.agent_events_empty) else output.text = shown
    }

    /** Puts an empty line between events, but keeps a series of activities together. */
    private fun separate(next: AgentEventKind?) {
        if (shown.isNotEmpty())
            shown.append(if (next == AgentEventKind.ACTIVITY && previous == next) "\n" else "\n\n")
        previous = next
    }

    private fun add(event: AgentEventLine) {
        separate(event.kind)
        when (event.kind) {
            AgentEventKind.PROMPT -> {
                styled(context.getString(R.string.agent_event_you), StyleSpan(Typeface.BOLD), color(R.color.light))
                shown.append(event.text)
            }
            AgentEventKind.MESSAGE -> {
                styled(context.getString(R.string.agent_event_agent, agent), StyleSpan(Typeface.BOLD))
                shown.append(event.text)
            }
            AgentEventKind.ACTIVITY -> styled(context.getString(R.string.agent_event_activity) + event.text,
                TypefaceSpan("monospace"), color(R.color.ink_soft))
            AgentEventKind.NOTICE -> styled(context.getString(R.string.agent_event_notice) + event.text,
                StyleSpan(Typeface.ITALIC), color(R.color.ink_soft))
            AgentEventKind.ERROR -> {
                styled(context.getString(R.string.agent_event_error), StyleSpan(Typeface.BOLD), color(R.color.heat))
                styled(event.text, color(R.color.heat))
            }
        }
    }

    private fun color(id: Int) = ForegroundColorSpan(context.role(id))

    private fun styled(text: String, vararg spans: Any) {
        val start = shown.length
        shown.append(text)
        spans.forEach { shown.setSpan(it, start, shown.length, Spanned.SPAN_EXCLUSIVE_EXCLUSIVE) }
    }

    private fun dp(value: Int) = (value * context.resources.displayMetrics.density).toInt()

    private companion object {
        const val REFRESH_MILLIS = 1_000L
        const val IDLE_MILLIS = 3_000L
        const val RETRY_MILLIS = 1_000L
        const val MAX_CHARS = 24_000
    }
}
