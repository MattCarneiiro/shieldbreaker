package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.text.Editable
import android.text.InputType
import android.text.TextWatcher
import android.view.Gravity
import android.view.View
import android.view.inputmethod.EditorInfo
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import java.util.UUID

/** Why the PC took the prompt or not. */
internal enum class PromptStatus(val wire: String, val message: Int) {
    ACCEPTED("accepted", R.string.agent_prompt_sent),
    NO_PROJECT("no_project", R.string.task_no_project),
    NOT_FOUND("not_found", R.string.agent_prompt_not_found),
    GONE("gone", R.string.agent_prompt_gone),
    BUSY("busy", R.string.agent_prompt_busy),
    LIMIT("limit", R.string.agent_prompt_limit),
    FAILED("failed", R.string.agent_prompt_failed)
}

/** The session number is only known for an accepted prompt. */
internal data class AgentPromptReply(val status: PromptStatus, val session: Long? = null)

/** Session 0 starts a new session. The text must pass [validPrompt]. */
internal class AgentPromptRequest(agent: String, session: Long, text: String, id: UUID = UUID.randomUUID()) :
    DevRequest<AgentPromptReply>("agent_prompt",
        mapOf("agent" to agent, "session" to session.toString(), "text" to text), id = id) {

    override fun read(status: String, data: Map<String, Any?>?): AgentPromptReply? {
        val result = PromptStatus.entries.find { it.wire == status } ?: return null
        if (result != PromptStatus.ACCEPTED) return if (data == null) AgentPromptReply(result) else null
        if (data?.keys != setOf("session")) return null
        val session = (data["session"] as? Long)?.takeIf { it > 0 } ?: return null
        return AgentPromptReply(result, session)
    }
}

internal const val MAX_PROMPT_CHARS = 500

/** The Host's rules for the text of one prompt. */
internal fun validPrompt(text: String): Boolean =
    text.length <= MAX_PROMPT_CHARS &&
        !text.all { it.isWhitespace() || Character.isSpaceChar(it) } &&
        text.none { it != '\n' && it.isISOControl() } &&
        // Encoding would replace half of a character with a question mark.
        String(text.toByteArray()) == text

/** Writes one prompt and sends it once. The text stays in the field until the PC accepts it. */
internal class AgentPromptForm(
    private val menu: DevMenu,
    private val project: String,
    private val agent: String,
    /** 0 starts a new session. */
    private val session: Long,
    private val onClosed: () -> Unit = {},
    private val onSent: (Long) -> Unit
) {
    private val builder = AlertDialog.Builder(menu.context)
    private val context = builder.context
    private val key = project to agent
    private val input = EditText(context).apply {
        inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_MULTI_LINE or
            InputType.TYPE_TEXT_FLAG_CAP_SENTENCES
        imeOptions = EditorInfo.IME_FLAG_NO_EXTRACT_UI
        minLines = 3
        maxLines = 8
        gravity = Gravity.TOP or Gravity.START
        setHint(R.string.agent_prompt_hint)
        setText(drafts[key])
        setSelection(text.length)
    }
    private val counter = TextView(context).apply { gravity = Gravity.END }
    private val problem = TextView(context).apply {
        setTextColor(context.getColor(R.color.amber))
        visibility = View.GONE
    }
    private lateinit var dialog: AlertDialog

    fun show() {
        count()
        input.addTextChangedListener(object : TextWatcher {
            override fun beforeTextChanged(text: CharSequence, start: Int, count: Int, after: Int) = Unit
            override fun onTextChanged(text: CharSequence, start: Int, before: Int, count: Int) = Unit
            override fun afterTextChanged(text: Editable) {
                drafts[key] = text.toString()
                problem.visibility = View.GONE
                count()
            }
        })
        val content = LinearLayout(context).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(24), dp(8), dp(24), 0)
            if (session == NEW) addView(TextView(context).apply { setText(R.string.agent_prompt_replaces) })
            addView(input, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT,
                LinearLayout.LayoutParams.WRAP_CONTENT))
            addView(counter)
            addView(problem)
        }
        val title = if (session == NEW) R.string.agent_prompt_new_title else R.string.agent_prompt_title
        dialog = menu.show(builder
            .setTitle(context.getString(title, agent, project))
            .setView(ScrollView(context).apply { addView(content) })
            .setPositiveButton(R.string.agent_prompt_send, null)
            .setNegativeButton(android.R.string.cancel) { _, _ -> onClosed() })
        dialog.setOnCancelListener { onClosed() }
        // A plain button listener would close the form, and the text must survive a refusal.
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener { send() }
    }

    private fun send() {
        val text = input.text.toString().replace("\r\n", "\n").replace('\t', ' ')
        if (!validPrompt(text)) return warn(R.string.agent_prompt_invalid)
        val request = AgentPromptRequest(agent, session, text)
        if (request.encode().size > ProbeRequest.MAX_BYTES) return warn(R.string.agent_prompt_too_large)
        val sent = menu.submit(request) { reply ->
            if (reply.status == PromptStatus.ACCEPTED) drafts.remove(key)
            // A form that the user closed stays closed.
            if (dialog.isShowing) {
                if (reply.status == PromptStatus.ACCEPTED) {
                    dialog.dismiss()
                    onSent(reply.session!!)
                } else {
                    busy(false)
                    warn(reply.status.message)
                }
            }
        }
        if (sent) busy(true) else warn(R.string.agent_prompt_not_sent)
    }

    private fun busy(waiting: Boolean) {
        input.isEnabled = !waiting
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).isEnabled = !waiting
    }

    private fun warn(message: Int) {
        problem.setText(message)
        problem.visibility = View.VISIBLE
    }

    private fun count() {
        val length = input.text.length
        counter.text = context.getString(R.string.agent_prompt_count, length, MAX_PROMPT_CHARS)
        counter.setTextColor(context.getColor(if (length > MAX_PROMPT_CHARS) R.color.amber else R.color.secondary))
    }

    private fun dp(value: Int) = (value * context.resources.displayMetrics.density).toInt()

    companion object {
        const val NEW = 0L

        /** Unsent texts by project and agent. Kept in memory only, so a lost connection doesn't lose them. */
        val drafts = mutableMapOf<Pair<String, String>, String>()
    }
}

/** Starts a new session of an agent with its first prompt. */
internal object NewSessionOption : AgentOption {
    override val label = R.string.agent_new_session

    override fun open(menu: DevMenu, project: String, agent: AgentInfo) {
        AgentPromptForm(menu, project, agent.name, AgentPromptForm.NEW) {
            menu.show(AlertDialog.Builder(menu.context)
                .setTitle(menu.context.getString(R.string.agent_title, agent.name, project))
                .setMessage(R.string.agent_prompt_sent)
                .setPositiveButton(android.R.string.ok, null))
        }.show()
    }
}
