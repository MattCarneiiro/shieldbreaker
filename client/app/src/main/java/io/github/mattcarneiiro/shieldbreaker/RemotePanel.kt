package io.github.mattcarneiiro.shieldbreaker

import android.app.Activity
import android.content.res.ColorStateList
import android.graphics.Typeface
import android.text.SpannableString
import android.text.Spanned
import android.text.style.ForegroundColorSpan
import android.text.style.RelativeSizeSpan
import android.text.style.StyleSpan
import android.view.View
import android.widget.TextView

/** Main-thread controls for the current socket only. Local pads remain independent. */
internal class RemotePanel(activity: Activity, unresolved: RemoteAction? = null) {
    private val result = activity.findViewById<TextView>(R.id.action_result)
    private val buttons = mapOf(
        RemoteAction.INCREMENT to activity.findViewById<LauncherTile>(R.id.increment_pc),
        RemoteAction.RESET to activity.findViewById<LauncherTile>(R.id.reset_pc_counter)
    )
    private var current: RemoteActions? = null
    private var theme = DeckTheme.ORIGINAL
    private var feedbackColor = R.color.primary
    private var customControls: List<Pair<View, RemoteAction>> = emptyList()
    private var allowed: Set<RemoteAction>? = null
    private var pending: RemoteAction? = null
    private var uncertain = unresolved
    val unresolvedAction: RemoteAction? get() = pending ?: uncertain

    init {
        buttons.forEach { (action, button) ->
            button.setOnClickListener { execute(action) }
        }
        detach()
    }

    fun applyTheme(theme: DeckTheme) {
        this.theme = theme
        buttons.values.forEach { it.applyTheme(theme) }
        val context = result.context
        result.backgroundTintList = ColorStateList.valueOf(theme.color(context, R.color.deck_surface))
        result.setTextColor(theme.color(context, R.color.secondary))
        val content = SpannableString(result.text)
        for (span in content.getSpans(0, content.length, ForegroundColorSpan::class.java)) {
            val start = content.getSpanStart(span)
            val end = content.getSpanEnd(span)
            val flags = content.getSpanFlags(span)
            content.removeSpan(span)
            content.setSpan(ForegroundColorSpan(theme.color(context, feedbackColor)), start, end, flags)
        }
        result.text = content
        tintFeedbackIcon()
        customControls.forEach { (button, action) -> mark(button, action) }
    }

    fun bindCustom(controls: List<Pair<View, RemoteAction>>) {
        customControls = controls
        for ((button, action) in controls) {
            button.isEnabled = current != null && pending == null
            button.setOnClickListener { execute(action) }
            mark(button, action)
        }
    }

    private fun execute(action: RemoteAction) {
        if (pending != null || current?.submit(action) != true) return
        pending = action
        uncertain = null
        enable(false)
        show(text(R.string.pc_pending), label(action), R.drawable.action_wait)
    }

    fun attach(actions: RemoteActions) {
        current = actions
        result.visibility = View.VISIBLE
        if (uncertain == null) show(text(R.string.pc_ready), text(R.string.pc_hint))
        enable(true)
    }

    /** Grants shown on the buttons. The Host still checks every tap, so a stale mark never runs anything. */
    fun update(allowed: Set<RemoteAction>?) {
        if (current == null || allowed == this.allowed) return
        this.allowed = allowed
        enable(pending == null)
    }

    private fun blocked(action: RemoteAction) = current != null && allowed?.contains(action) == false

    // A blocked button stays tappable because the tap explains how to allow it.
    private fun mark(view: View, action: RemoteAction) {
        val button = view as? TextView ?: return
        val blocked = blocked(action)
        button.setCompoundDrawablesRelativeWithIntrinsicBounds(if (blocked) R.drawable.deck_lock else 0, 0, 0, 0)
        // The label color stays readable on every theme's button background.
        button.compoundDrawableTintList = button.textColors
        button.contentDescription = if (blocked) text(R.string.button_blocked, button.text) else null
    }

    fun complete(feedback: ActionFeedback) {
        val action = pending ?: return
        when (feedback.status) {
            ActionStatus.EXECUTED -> when (action.feedbackKind) {
                ActionFeedbackKind.COUNTER -> {
                    val detail = if (action == RemoteAction.RESET) R.string.pc_cleared else R.string.pc_incremented
                    show(text(R.string.pc_value, requireNotNull(feedback.counterValue)), text(detail),
                        R.drawable.action_done, R.color.lime)
                }
                ActionFeedbackKind.SHORTCUT -> show(text(R.string.shortcut_sent, label(action)),
                    text(R.string.shortcut_foreground), R.drawable.action_done, R.color.lime)
                ActionFeedbackKind.LAUNCH -> show(text(R.string.app_launch_requested, label(action)),
                    text(R.string.app_launch_accepted), R.drawable.action_done, R.color.lime)
                ActionFeedbackKind.SCRIPT -> show(text(R.string.script_started, label(action)),
                    text(R.string.script_on_pc), R.drawable.action_done, R.color.lime)
                ActionFeedbackKind.MACRO -> show(text(R.string.macro_started, label(action)),
                    text(R.string.macro_on_pc), R.drawable.action_done, R.color.lime)
                ActionFeedbackKind.MEDIA -> show(text(R.string.shortcut_sent, label(action)),
                    text(R.string.media_on_pc), R.drawable.action_done, R.color.lime)
            }
            ActionStatus.DENIED -> warn(text(R.string.pc_denied, label(action)),
                text(when {
                    action.opensTarget -> R.string.target_grant
                    action.feedbackKind == ActionFeedbackKind.SCRIPT -> R.string.script_grant
                    action.feedbackKind == ActionFeedbackKind.MACRO -> R.string.macro_grant
                    else -> R.string.pc_grant
                }, action.id))
            ActionStatus.DUPLICATE -> warn(text(R.string.pc_duplicate, label(action)), text(R.string.pc_check))
            ActionStatus.LIMIT -> warn(text(R.string.pc_limit), text(R.string.pc_restart))
            ActionStatus.FAILED -> {
                val title = when (action.feedbackKind) {
                    ActionFeedbackKind.LAUNCH -> R.string.app_launch_failed
                    ActionFeedbackKind.SCRIPT -> R.string.script_failed
                    ActionFeedbackKind.MACRO -> R.string.macro_failed
                    ActionFeedbackKind.MEDIA -> R.string.media_failed
                    else -> R.string.shortcut_failed
                }
                val detail = when (action.feedbackKind) {
                    ActionFeedbackKind.SCRIPT -> R.string.script_check
                    ActionFeedbackKind.MACRO -> R.string.macro_check
                    else -> R.string.pc_check
                }
                warn(text(title, label(action)), text(detail))
            }
        }
        pending = null
        enable(true)
    }

    fun detach() {
        current = null
        allowed = null
        uncertain = unresolvedAction
        pending = null
        enable(false)
        result.visibility = if (uncertain != null) View.VISIBLE else View.GONE
        uncertain?.let { warn(text(R.string.pc_unknown, label(it)), text(R.string.pc_check)) }
    }

    private fun text(id: Int, vararg args: Any) = result.context.getString(id, *args)

    private fun label(action: RemoteAction) = text(action.feedbackLabel)

    private fun warn(title: String, detail: String) =
        show(title, detail, R.drawable.action_attention, R.color.amber)

    private fun show(title: String, detail: String, icon: Int = 0, color: Int = R.color.primary) {
        feedbackColor = color
        result.setCompoundDrawablesRelativeWithIntrinsicBounds(icon, 0, 0, 0)
        tintFeedbackIcon()
        result.text = SpannableString("$title\n$detail").apply {
            val flags = Spanned.SPAN_EXCLUSIVE_EXCLUSIVE
            setSpan(StyleSpan(Typeface.BOLD), 0, title.length, flags)
            setSpan(RelativeSizeSpan(1.25f), 0, title.length, flags)
            setSpan(ForegroundColorSpan(theme.color(result.context, color)), 0, title.length, flags)
        }
    }

    private fun tintFeedbackIcon() {
        result.compoundDrawableTintList = if (theme == DeckTheme.ORIGINAL) null
            else ColorStateList.valueOf(theme.color(result.context, feedbackColor))
    }

    private fun enable(enabled: Boolean) {
        customControls.forEach { (button, action) ->
            button.isEnabled = enabled
            mark(button, action)
        }
        buttons.forEach { (action, tile) ->
            tile.isEnabled = enabled
            val caption = when {
                current == null -> R.string.deck_locked
                !enabled -> R.string.deck_wait
                blocked(action) -> R.string.deck_blocked
                action == RemoteAction.INCREMENT -> R.string.deck_increment
                else -> R.string.deck_reset
            }
            tile.describe(text(caption), locked = current == null || blocked(action))
        }
    }
}
