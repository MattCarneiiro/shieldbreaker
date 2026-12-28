package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.graphics.Rect
import android.graphics.Typeface
import android.os.Handler
import android.os.Looper
import android.view.View
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import java.util.UUID

/** The oldest request that a session waits for. Seconds is the time that is left to answer it. */
internal data class AgentApproval(val id: Long, val title: String, val detail: String, val seconds: Long)

internal sealed interface AgentApprovalReply {
    data object NoProject : AgentApprovalReply
    data object Gone : AgentApprovalReply
    /** A null approval means that nothing waits. */
    data class State(val approval: AgentApproval?, val waiting: Long) : AgentApprovalReply
}

internal class AgentApprovalRequest(private val agent: String, session: Long, id: UUID = UUID.randomUUID()) :
    DevRequest<AgentApprovalReply>("agent_approval", mapOf("session" to session.toString()), MAX_REPLY_BYTES, id) {

    override fun read(status: String, data: Map<String, Any?>?): AgentApprovalReply? = when (status) {
        "no_project" -> if (data == null) AgentApprovalReply.NoProject else null
        "gone" -> if (data == null) AgentApprovalReply.Gone else null
        "ok" -> data?.let(::state)
        else -> null
    }

    private fun state(data: Map<String, Any?>): AgentApprovalReply? {
        if (data.keys != setOf("agent", "approval", "waiting") || data["agent"] != agent) return null
        val waiting = (data["waiting"] as? Long)?.takeIf { it in 0..MAX_WAITING } ?: return null
        val approval = data["approval"]?.let { approval(it) ?: return null }
        return if ((approval == null) == (waiting == 0L)) AgentApprovalReply.State(approval, waiting) else null
    }

    private fun approval(value: Any): AgentApproval? {
        val map = value as? Map<*, *> ?: return null
        if (map.keys != setOf("id", "title", "detail", "seconds")) return null
        return AgentApproval(
            (map["id"] as? Long)?.takeIf { it > 0 } ?: return null,
            (map["title"] as? String)?.takeIf { shownWhole(it) && '\n' !in it } ?: return null,
            (map["detail"] as? String)?.takeIf(::shownWhole) ?: return null,
            (map["seconds"] as? Long)?.takeIf { it in 0..MAX_SECONDS } ?: return null
        )
    }

    /** The PC escapes what a screen would hide or move. A text that still holds such a character is not shown. */
    private fun shownWhole(text: String) = text.isNotBlank() && text.codePoints().noneMatch {
        it != '\n'.code && it != '\t'.code && Character.getType(it).toByte() in HIDDEN
    }

    companion object {
        const val MAX_REPLY_BYTES = 16 * 1024
        private const val MAX_WAITING = 8L
        private const val MAX_SECONDS = 300L
        private val HIDDEN = setOf(Character.CONTROL, Character.FORMAT, Character.SURROGATE,
            Character.LINE_SEPARATOR, Character.PARAGRAPH_SEPARATOR)
    }
}

internal enum class AgentAnswerReply(val wire: String) {
    ANSWERED("answered"), GONE("gone"), NO_PROJECT("no_project")
}

/** Allows or declines the one request with this number. It is never sent again by itself. */
internal class AgentAnswerRequest(session: Long, approval: Long, allow: Boolean, id: UUID = UUID.randomUUID()) :
    DevRequest<AgentAnswerReply>("agent_answer", mapOf("session" to session.toString(),
        "approval" to approval.toString(), "decision" to if (allow) "allow" else "decline"), id = id) {

    override fun read(status: String, data: Map<String, Any?>?) =
        if (data == null) AgentAnswerReply.entries.find { it.wire == status } else null
}

/**
 * Shows one request whole and sends the decision. Allow works only after the end of the detail was on the screen.
 * Later, the back button and a tap outside send nothing. Every way out returns to the session screen.
 */
internal class AgentApprovalDialog(
    private val menu: DevMenu,
    private val project: String,
    private val agent: String,
    private val session: Long,
    private val back: () -> Unit
) {
    private val builder = AlertDialog.Builder(menu.context)
    private val context = builder.context
    private val status = TextView(context).apply {
        setPadding(0, 0, 0, dp(8))
        setText(R.string.agent_session_loading)
    }
    private val heading = TextView(context).apply {
        setTextAppearance(android.R.style.TextAppearance_Material_Subhead)
        setPadding(0, 0, 0, dp(8))
        textDirection = View.TEXT_DIRECTION_LTR
    }
    private val detail = TextView(context).apply {
        typeface = Typeface.MONOSPACE
        textSize = 13f
        textDirection = View.TEXT_DIRECTION_LTR
    }
    private val scroll = ScrollView(context).apply {
        isScrollbarFadingEnabled = false
        addView(detail)
    }
    private val handler = Handler(Looper.getMainLooper())
    private lateinit var dialog: AlertDialog
    private val load = Runnable { if (dialog.isShowing) read() }
    private val checkEnd = Runnable { checkEnd() }
    // The request on the screen, until an answer for it is on its way.
    private var shown: AgentApproval? = null
    private var seenEnd = false

    private val allowButton get() = dialog.getButton(AlertDialog.BUTTON_POSITIVE)
    private val declineButton get() = dialog.getButton(AlertDialog.BUTTON_NEGATIVE)
    private val laterButton get() = dialog.getButton(AlertDialog.BUTTON_NEUTRAL)

    fun show() {
        dialog = menu.show(builder
            .setTitle(context.getString(R.string.agent_approval_title, agent, project))
            .setView(LinearLayout(context).apply {
                orientation = LinearLayout.VERTICAL
                setPadding(dp(24), dp(8), dp(24), dp(8))
                // Take all the space that the dialog can get, so that no button moves when the request arrives.
                minimumWidth = context.resources.displayMetrics.widthPixels
                minimumHeight = context.resources.displayMetrics.heightPixels
                addView(status)
                addView(heading)
                addView(scroll, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, 0, 1f))
            })
            .setPositiveButton(R.string.agent_approval_allow, null)
            .setNegativeButton(R.string.agent_approval_decline, null)
            .setNeutralButton(R.string.agent_approval_later) { _, _ -> back() })
        dialog.setOnCancelListener { back() }
        dialog.setOnDismissListener {
            handler.removeCallbacks(load)
            handler.removeCallbacks(checkEnd)
        }
        // Plain button listeners would close the screen before the PC answers.
        allowButton.setOnClickListener { answer(true) }
        declineButton.setOnClickListener { answer(false) }
        allowButton.isEnabled = false
        declineButton.isEnabled = false
        // A tap must not pass through a window of another app to these buttons.
        listOf(dialog.window!!.decorView, allowButton, declineButton, laterButton)
            .forEach { it.filterTouchesWhenObscured = true }
        laterButton.requestFocus()
        // The sizes are only known after the whole layout.
        detail.addOnLayoutChangeListener { _, _, _, _, _, _, _, _, _ -> checkLater() }
        scroll.addOnLayoutChangeListener { _, _, _, _, _, _, _, _, _ -> checkLater() }
        scroll.setOnScrollChangeListener { _, _, _, _, _ -> checkEnd() }
        read()
    }

    private fun read() {
        val sent = menu.submit(AgentApprovalRequest(agent, session)) { reply ->
            if (dialog.isShowing) receive(reply)
        }
        // Another request is waiting. Only reading is tried again.
        if (!sent) handler.postDelayed(load, RETRY_MILLIS)
    }

    private fun receive(reply: AgentApprovalReply) {
        when (reply) {
            AgentApprovalReply.NoProject -> tell(R.string.task_no_project)
            AgentApprovalReply.Gone -> tell(R.string.agent_prompt_gone)
            is AgentApprovalReply.State -> reply.approval?.let { display(it, reply.waiting) }
                ?: tell(R.string.agent_approval_none)
        }
    }

    private fun display(approval: AgentApproval, waiting: Long) {
        val time = if (approval.seconds < 60) context.getString(R.string.task_seconds, approval.seconds)
            else context.getString(R.string.task_minutes, approval.seconds / 60, approval.seconds % 60)
        val more = if (waiting > 1) context.getString(R.string.agent_approval_more, waiting) else null
        status.text = listOfNotNull(more, context.getString(R.string.agent_approval_info, time)).joinToString(" ")
        heading.text = inOrder(approval.title)
        detail.text = inOrder(approval.detail)
        shown = approval
        declineButton.isEnabled = true
        // Also a text of the same height needs a new layout, or the end would never be checked.
        detail.requestLayout()
    }

    /**
     * Shows every character in the order it is stored. Without this, right-to-left letters could move the signs
     * around them.
     */
    private fun inOrder(text: String) = text.split('\n').joinToString("\n") { "\u202D$it\u202C" }

    private fun checkLater() {
        handler.removeCallbacks(checkEnd)
        handler.post(checkEnd)
    }

    private fun checkEnd() {
        if (seenEnd || shown == null || !dialog.isShowing || detail.isLayoutRequested) return
        val visible = Rect()
        if (detail.height == 0 || !detail.getLocalVisibleRect(visible) || visible.bottom < detail.height) return
        seenEnd = true
        allowButton.isEnabled = true
    }

    private fun answer(allow: Boolean) {
        val approval = shown ?: return
        if (allow && !seenEnd) return
        // One tap is one answer.
        shown = null
        allowButton.isEnabled = false
        declineButton.isEnabled = false
        val sent = menu.submit(AgentAnswerRequest(session, approval.id, allow)) { reply ->
            if (dialog.isShowing) when (reply) {
                AgentAnswerReply.ANSWERED -> back()
                AgentAnswerReply.GONE -> tell(R.string.agent_approval_gone)
                AgentAnswerReply.NO_PROJECT -> tell(R.string.task_no_project)
            }
        }
        if (sent) return
        // Nothing left the tablet, so the person decides again.
        shown = approval
        status.setText(R.string.agent_approval_not_sent)
        allowButton.isEnabled = seenEnd
        declineButton.isEnabled = true
    }

    private fun tell(message: Int) {
        menu.show(AlertDialog.Builder(menu.context)
            .setTitle(context.getString(R.string.agent_approval_title, agent, project))
            .setMessage(message)
            .setPositiveButton(android.R.string.ok) { _, _ -> back() })
            .setOnCancelListener { back() }
    }

    private fun dp(value: Int) = (value * context.resources.displayMetrics.density).toInt()

    private companion object {
        const val RETRY_MILLIS = 500L
    }
}
