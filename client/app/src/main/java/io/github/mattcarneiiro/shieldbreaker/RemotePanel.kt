package io.github.mattcarneiiro.shieldbreaker

import android.app.Activity
import android.graphics.Typeface
import android.text.SpannableString
import android.text.Spanned
import android.text.style.ForegroundColorSpan
import android.text.style.RelativeSizeSpan
import android.text.style.StyleSpan
import android.view.View
import android.widget.TextView

/**
 * Main-thread controls for the current socket only. Local pads remain independent.
 *
 * A control answers the finger by itself. Here it also shows the answer of the PC: light around its edge while the PC
 * works, a bright sweep when it is done and an amber flash when it isn't. The bar above the dock says it in words.
 */
internal class RemotePanel(activity: Activity, unresolved: RemoteAction? = null) {
    private val result = activity.findViewById<TextView>(R.id.action_result)
    private val counters = listOf<Pair<View, RemoteAction>>(
        activity.findViewById<ShardButton>(R.id.increment_pc) to RemoteAction.INCREMENT,
        activity.findViewById<ShardButton>(R.id.reset_pc_counter) to RemoteAction.RESET
    )
    private val controllers = listOf<ControllerView>(
        activity.findViewById(R.id.controller), activity.findViewById(R.id.control_pad))
    private val plate = GlassDrawable(activity, Material.SHELL) { w, h, dp -> Shard.cut(w, h, 12 * dp, 4 * dp) }
    private var current: RemoteActions? = null
    private var feedbackColor = R.color.ink
    private var fixedControls: List<Pair<View, RemoteAction>> = emptyList()
    private var customControls: List<Pair<View, RemoteAction>> = emptyList()
    private var allowed: Set<RemoteAction>? = null
    private var pending: RemoteAction? = null
    private var source: View? = null
    // Quick taps on the media keys, such as three times louder. Other actions are never kept for later.
    private val queued = ArrayDeque<Pair<View, RemoteAction>>()
    private var uncertain = unresolved
    private val reveal = Runnable { slide(true) }
    private val hide = Runnable { slide(false) }
    val unresolvedAction: RemoteAction? get() = pending ?: uncertain
    private var asking: android.app.AlertDialog? = null

    /** The PC has done an action. Parts that show its state read it again. */
    var onExecuted: (RemoteAction) -> Unit = {}
    /** What the PC has in its slots. An empty one is dimmed and says why. */
    var slots: PcSlots? = null
    /** Told when the grants of the PC change. */
    var onGrants: () -> Unit = {}

    init {
        result.background = plate
        result.setOnClickListener { slide(false) }
        (counters + controllers.flatMap { it.keys }).forEach(::listen)
        detach()
    }

    fun applyTheme() {
        plate.glass.redraw()
        result.setTextColor(result.context.role(R.color.ink_soft))
        val content = SpannableString(result.text)
        for (span in content.getSpans(0, content.length, ForegroundColorSpan::class.java)) {
            val start = content.getSpanStart(span)
            val end = content.getSpanEnd(span)
            val flags = content.getSpanFlags(span)
            content.removeSpan(span)
            content.setSpan(ForegroundColorSpan(result.context.role(feedbackColor)), start, end, flags)
        }
        result.text = content
        tintFeedbackIcon()
        controllers.forEach { it.applyTheme() }
    }

    /** The buttons of the page on the screen. */
    fun bindCustom(controls: List<Pair<View, RemoteAction>>) {
        customControls = controls
        controls.forEach(::listen)
        controls.forEach { (button, action) -> refresh(button, action) }
    }

    /** The buttons of the Control screen, which stay while the app runs. */
    fun bindFixed(controls: List<Pair<View, RemoteAction>>) {
        fixedControls = controls
        controls.forEach(::listen)
        controls.forEach { (button, action) -> refresh(button, action) }
    }

    private fun listen(control: Pair<View, RemoteAction>) {
        val (button, action) = control
        button.setOnClickListener { execute(button, action) }
        (button as? ShardButton)?.onRefused = { if (current == null) offline() }
    }

    fun offline() = warn(text(R.string.not_connected), text(R.string.not_connected_hint), passing = true)

    private fun execute(button: View, action: RemoteAction) {
        if (action == RemoteAction.PC_SLEEP) askSleep(button, action) else send(button, action)
    }

    // Sleep ends the connection, so it is never sent without this question. A piece that shows a lock only explains
    // itself: the PC may have allowed it a moment ago, and a tap must not put it to sleep unasked.
    private fun askSleep(button: View, action: RemoteAction) {
        if (current == null || pending != null || asking != null) return
        if (blocked(action)) return warn(text(R.string.pc_denied, label(action)), text(R.string.pc_grant, action.id))
        // show() of the builder gives the dialog the look of the app.
        asking = GlassDialog(button.context, Tone.HEAT)
            .setTitle(R.string.pc_sleep_ask)
            .setMessage(R.string.pc_sleep_warning)
            .setNegativeButton(android.R.string.cancel, null)
            .setPositiveButton(R.string.pc_sleep_short) { _, _ -> send(button, action) }
            .show().also { it.setOnDismissListener { asking = null } }
    }

    private fun send(button: View, action: RemoteAction) {
        (button.parent as? ControllerView)?.ripple()
        val where = whereToFill(ActionLook.of(action).group)
        if (where != null && slots?.missing(action) == true)
            return warn(text(R.string.slot_empty, (button as TextView).text), text(where))
        if (pending != null) {
            if (repeats(action) && queued.size < MAX_QUEUED) queued.add(button to action)
            return
        }
        if (current?.submit(action) != true) return
        pending = action
        source = button
        uncertain = null
        (button as? ShardButton)?.waiting(true)
        enable()
        show(text(R.string.pc_pending), label(action), R.drawable.glyph_clock)
        // A quick answer needs no words about waiting.
        result.removeCallbacks(reveal)
        result.postDelayed(reveal, REVEAL_MILLIS)
    }

    private fun repeats(action: RemoteAction) =
        action.feedbackKind == ActionFeedbackKind.MEDIA && pending?.feedbackKind == ActionFeedbackKind.MEDIA

    fun attach(actions: RemoteActions) {
        current = actions
        if (uncertain == null) slide(false)
        enable()
        power(1f)
    }

    /** Grants shown on the buttons. The Host still checks every tap, so a stale mark never runs anything. */
    fun update(allowed: Set<RemoteAction>?) {
        if (current == null || allowed == this.allowed) return
        this.allowed = allowed
        enable()
        onGrants()
    }

    /** The PC said what is in its slots, or the tablet can't know it any more. */
    fun slotsChanged() = enable()

    private fun blocked(action: RemoteAction) = current != null && allowed?.contains(action) == false

    // A blocked button stays tappable because the tap explains how to allow it.
    private fun refresh(view: View, action: RemoteAction) {
        // Nothing is locked in an empty slot. There is nothing to allow.
        val empty = slots?.missing(action) == true
        val blocked = !empty && blocked(action)
        view.isEnabled = current != null && (pending == null || repeats(action))
        (view as? ShardButton)?.let {
            it.blocked = blocked || empty
            if (blocked) it.mark = ShardButton.Mark.LOCK
            else if (it.mark == ShardButton.Mark.LOCK) it.mark = ShardButton.Mark.NONE
        }
        view.contentDescription = when {
            empty -> text(R.string.slot_empty_spoken, (view as TextView).text)
            blocked -> text(R.string.button_blocked, (view as TextView).text)
            else -> null
        }
    }

    fun complete(feedback: ActionFeedback) {
        val action = pending ?: return
        val done = feedback.status == ActionStatus.EXECUTED
        (source as? ShardButton)?.let { if (done) it.succeeded() else it.failed() }
        when (feedback.status) {
            ActionStatus.EXECUTED -> when (action.feedbackKind) {
                ActionFeedbackKind.COUNTER -> done(text(R.string.pc_value, requireNotNull(feedback.counterValue)),
                    if (action == RemoteAction.RESET) R.string.pc_cleared else R.string.pc_incremented)
                ActionFeedbackKind.SHORTCUT -> done(text(R.string.shortcut_sent, label(action)), R.string.shortcut_foreground)
                ActionFeedbackKind.LAUNCH -> done(text(R.string.app_launch_requested, label(action)), R.string.app_launch_accepted)
                ActionFeedbackKind.SCRIPT -> done(text(R.string.script_started, label(action)), R.string.script_on_pc)
                ActionFeedbackKind.MACRO -> done(text(R.string.macro_started, label(action)), R.string.macro_on_pc)
                ActionFeedbackKind.MEDIA -> done(text(R.string.shortcut_sent, label(action)), R.string.media_on_pc)
                ActionFeedbackKind.PC -> pcDone(action)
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
                    ActionFeedbackKind.PC -> R.string.pc_key_failed
                    else -> R.string.shortcut_failed
                }
                val detail = when (action.feedbackKind) {
                    ActionFeedbackKind.SCRIPT -> R.string.script_check
                    ActionFeedbackKind.MACRO -> R.string.macro_check
                    ActionFeedbackKind.PC -> if (action in SHORTCUTS) R.string.pc_shortcut_locked else R.string.pc_check
                    else -> R.string.pc_check
                }
                warn(text(title, label(action)), text(detail))
            }
        }
        pending = null
        source = null
        if (!done) queued.clear()
        enable()
        if (done) onExecuted(action)
        queued.removeFirstOrNull()?.let { (button, next) -> execute(button, next) }
    }

    private fun pcDone(action: RemoteAction) {
        val (title, detail) = when (action) {
            RemoteAction.PC_LOCK -> R.string.pc_locking to R.string.pc_locking_hint
            RemoteAction.PC_SCREEN_OFF -> R.string.pc_screen_going to R.string.pc_screen_going_hint
            RemoteAction.PC_DESKTOP -> R.string.pc_desktop_sent to R.string.pc_desktop_sent_hint
            RemoteAction.PC_TASK_VIEW -> R.string.pc_taskview_sent to R.string.pc_taskview_sent_hint
            RemoteAction.PC_SCREENSHOT -> R.string.pc_screenshot_sent to R.string.pc_screenshot_sent_hint
            else -> R.string.pc_sleeping to R.string.pc_sleeping_hint
        }
        done(text(title), detail)
    }

    fun detach() {
        // The question belongs to the connection that is gone.
        asking?.dismiss()
        asking = null
        current = null
        allowed = null
        uncertain = unresolvedAction
        pending = null
        queued.clear()
        (source as? ShardButton)?.waiting(false)
        source = null
        enable()
        power(0f)
        val open = uncertain
        if (open == null) slide(false) else warn(text(R.string.pc_unknown, label(open)), text(R.string.pc_check))
    }

    private fun power(value: Float) = controllers.forEach { controller ->
        val from = controller.power
        val column = generateSequence(controller.parent) { it.parent }.filterIsInstance<CrackedColumn>().firstOrNull()
        if (from == value && column?.power == value) return@forEach
        if (!controller.isShown) {
            controller.power = value
            column?.power = value
        } else Motion.run(POWER_MILLIS) {
            controller.power = from + (value - from) * it
            column?.power = controller.power
        }
    }

    private fun text(id: Int, vararg args: Any) = result.context.getString(id, *args)

    private fun label(action: RemoteAction) = slots?.name(action) ?: text(action.feedbackLabel)

    /** Another screen opened. What was said about the last tap no longer belongs to what is visible. */
    fun leave() {
        if (uncertain == null) slide(false)
    }

    /** A refusal of something that is not one of the actions here. */
    fun caution(title: String, detail: String) = warn(title, detail)

    /** Something that the tablet did by itself. */
    fun note(title: String, detail: Int) = done(title, detail)

    private fun done(title: String, detail: Int) {
        show(title, text(detail), R.drawable.glyph_check, R.color.core, Tone.LIVE)
        slide(true)
        result.postDelayed(hide, DONE_MILLIS)
    }

    /** A warning stays until it is tapped or something else happens, because it says what to do. */
    private fun warn(title: String, detail: String, passing: Boolean = false) {
        show(title, detail, R.drawable.glyph_warn, R.color.heat, Tone.HEAT)
        slide(true)
        if (passing) result.postDelayed(hide, DONE_MILLIS)
    }

    private fun show(title: String, detail: String, icon: Int, color: Int = R.color.ink, tone: Tone = Tone.LIVE) {
        feedbackColor = color
        plate.glass.look(Material.SHELL, tone, animate = false)
        result.setCompoundDrawablesRelativeWithIntrinsicBounds(icon, 0, 0, 0)
        tintFeedbackIcon()
        result.text = SpannableString("$title\n$detail").apply {
            val flags = Spanned.SPAN_EXCLUSIVE_EXCLUSIVE
            setSpan(StyleSpan(Typeface.BOLD), 0, title.length, flags)
            setSpan(RelativeSizeSpan(1.15f), 0, title.length, flags)
            setSpan(ForegroundColorSpan(result.context.role(color)), 0, title.length, flags)
        }
    }

    /** The bar lies over the content, so no button moves under a finger. */
    private fun slide(visible: Boolean) {
        result.removeCallbacks(reveal)
        result.removeCallbacks(hide)
        if (visible == (result.visibility == View.VISIBLE)) return
        result.animate().cancel()
        val away = result.dp(24).toFloat()
        // What scrolls below the bar must not be read together with it.
        (result.parent as View).setBackgroundResource(if (visible) R.drawable.bar_scrim else 0)
        // The end of a long screen can still be read above the bar.
        (result.parent as View).post { makeRoom() }
        if (visible) {
            result.visibility = View.VISIBLE
            result.alpha = 0f
            result.translationY = away
            result.animate().alpha(1f).translationY(0f).setDuration(200).setInterpolator(Motion.out).start()
        } else {
            result.visibility = View.GONE
        }
    }

    private fun makeRoom() {
        val scroll = result.rootView.findViewById<View>(R.id.panel_scroll) ?: return
        val room = if (result.visibility == View.VISIBLE) result.height + result.dp(14) else 0
        if (scroll.paddingBottom != room) scroll.setPadding(0, 0, 0, room)
    }

    private fun tintFeedbackIcon() {
        result.compoundDrawableTintList =
            android.content.res.ColorStateList.valueOf(result.context.role(feedbackColor))
    }

    private fun enable() {
        (customControls + fixedControls + counters + controllers.flatMap { it.keys })
            .forEach { (button, action) -> refresh(button, action) }
        for ((view, action) in counters) (view as ShardButton).detail = text(when {
            current == null -> R.string.deck_locked
            blocked(action) -> R.string.deck_blocked
            action == RemoteAction.INCREMENT -> R.string.deck_increment
            else -> R.string.deck_reset
        })
    }

    private companion object {
        val SHORTCUTS = setOf(RemoteAction.PC_DESKTOP, RemoteAction.PC_TASK_VIEW, RemoteAction.PC_SCREENSHOT)
        const val MAX_QUEUED = 10
        const val REVEAL_MILLIS = 350L
        const val DONE_MILLIS = 2_600L
        const val POWER_MILLIS = 620L
    }
}
