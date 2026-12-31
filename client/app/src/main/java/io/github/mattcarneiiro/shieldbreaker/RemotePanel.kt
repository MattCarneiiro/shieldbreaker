package io.github.mattcarneiiro.shieldbreaker

import android.app.Activity
import android.graphics.Typeface
import android.os.SystemClock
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
    private val offer = activity.findViewById<ShardButton>(R.id.action_offer)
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
    private val hide = Runnable { dismiss() }
    // The button on the bar, and a question that waits on the PC and returns after other messages.
    private var offered: Offer? = null
    private var standing: Standing? = null
    /** Asks the PC for a permission. Without it the bar has no button. */
    var onAsk: ((String, CharSequence) -> Unit)? = null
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
        result.setOnClickListener { dismiss() }
        offer.setOnClickListener { offered?.tap?.invoke() }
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
        if (blocked(action)) return refused(text(R.string.pc_denied, label(action)), text(R.string.pc_grant, action.id),
            action.id, label(action))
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
        if (uncertain == null) dismiss()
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
            ActionStatus.DENIED -> refused(text(R.string.pc_denied, label(action)),
                text(when {
                    action.opensTarget -> R.string.target_grant
                    action.feedbackKind == ActionFeedbackKind.SCRIPT -> R.string.script_grant
                    action.feedbackKind == ActionFeedbackKind.MACRO -> R.string.macro_grant
                    else -> R.string.pc_grant
                }, action.id), action.id, label(action))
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
        standing = null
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
        if (uncertain == null) dismiss()
    }

    /** The PC blocked [what], so the bar says it and offers to ask. */
    fun refused(title: String, detail: String, what: String, name: CharSequence) {
        // The question for it is open already.
        if (standing?.what == what) return dismiss()
        val ask = onAsk
        warn(title, detail, offer = ask?.let {
            Offer(R.string.ask_pc, text(R.string.ask_pc_for, name)) { it(what, name) }
        })
    }

    /** A question waits on the PC. It stays on the bar until [endWaiting]. */
    fun waiting(what: String, name: CharSequence, cancel: () -> Unit) {
        val since = SystemClock.uptimeMillis()
        standing = Standing(what) {
            show(text(R.string.ask_waiting), text(R.string.ask_waiting_detail, name), R.drawable.glyph_clock,
                offer = Offer(android.R.string.cancel, text(R.string.ask_cancel)) {
                    // Cancel takes the place of "Ask the PC", so a double tap must not cancel what it asked.
                    if (SystemClock.uptimeMillis() - since >= CANCEL_GUARD_MILLIS) cancel()
                })
            slide(true)
        }
        standing?.show?.invoke()
    }

    val waitingForPc: Boolean get() = standing != null

    fun endWaiting() {
        if (standing == null) return
        standing = null
        slide(false)
    }

    /** The PC allowed it. The lock goes now, without waiting for the next state. */
    fun granted(what: String) {
        val action = RemoteAction.entries.firstOrNull { it.id == what } ?: return
        allowed = allowed?.plus(action)
        enable()
    }

    fun allowed(name: CharSequence) {
        show(text(R.string.ask_allowed), text(R.string.ask_allowed_detail, name), R.drawable.glyph_check, R.color.core)
        slide(true)
        result.postDelayed(hide, ALLOWED_MILLIS)
    }

    fun caution(title: Int, detail: Int) = warn(text(title), text(detail))

    private fun dismiss() {
        standing?.show?.invoke() ?: slide(false)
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
    private fun warn(title: String, detail: String, passing: Boolean = false, offer: Offer? = null) {
        show(title, detail, R.drawable.glyph_warn, R.color.heat, Tone.HEAT, offer)
        slide(true)
        if (passing) result.postDelayed(hide, DONE_MILLIS)
    }

    private fun show(title: String, detail: String, icon: Int, color: Int = R.color.ink, tone: Tone = Tone.LIVE,
                     offer: Offer? = null) {
        // A message that follows another one does not keep its time.
        result.removeCallbacks(hide)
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
        offered = offer
        placeOffer()
    }

    /** The button lies on the end of the bar, and the words stop before it. */
    private fun placeOffer() {
        val shown = offered
        var room = result.dp(20)
        if (shown != null) {
            offer.setText(shown.label)
            offer.contentDescription = shown.description
            offer.measure(View.MeasureSpec.UNSPECIFIED, View.MeasureSpec.UNSPECIFIED)
            room = offer.measuredWidth + result.dp(22)
        }
        if (result.paddingEnd != room) {
            result.setPaddingRelative(result.paddingStart, result.paddingTop, room, result.paddingBottom)
        }
        offer.visibility = if (shown != null && result.visibility == View.VISIBLE) View.VISIBLE else View.GONE
        if (result.visibility == View.VISIBLE) (result.parent as View).post { makeRoom() }
    }

    /** The bar lies over the content, so no button moves under a finger. */
    private fun slide(visible: Boolean) {
        result.removeCallbacks(reveal)
        result.removeCallbacks(hide)
        if (visible == (result.visibility == View.VISIBLE)) return
        result.animate().cancel()
        offer.animate().cancel()
        val away = result.dp(24).toFloat()
        // What scrolls below the bar must not be read together with it.
        (result.parent as View).setBackgroundResource(if (visible) R.drawable.bar_scrim else 0)
        // The end of a long screen can still be read above the bar.
        (result.parent as View).post { makeRoom() }
        result.visibility = if (visible) View.VISIBLE else View.GONE
        offer.visibility = if (visible && offered != null) View.VISIBLE else View.GONE
        if (visible) for (piece in listOf(result, offer)) {
            piece.alpha = 0f
            piece.translationY = away
            piece.animate().alpha(1f).translationY(0f).setDuration(200).setInterpolator(Motion.out).start()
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

    private class Offer(val label: Int, val description: CharSequence, val tap: () -> Unit)

    private class Standing(val what: String, val show: () -> Unit)

    private companion object {
        val SHORTCUTS = setOf(RemoteAction.PC_DESKTOP, RemoteAction.PC_TASK_VIEW, RemoteAction.PC_SCREENSHOT)
        const val ALLOWED_MILLIS = 4_000L
        const val CANCEL_GUARD_MILLIS = 600L
        const val MAX_QUEUED = 10
        const val REVEAL_MILLIS = 350L
        const val DONE_MILLIS = 2_600L
        const val POWER_MILLIS = 620L
    }
}
