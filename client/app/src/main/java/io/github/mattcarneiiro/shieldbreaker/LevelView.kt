package io.github.mattcarneiiro.shieldbreaker

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.Path
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.util.AttributeSet
import android.util.TypedValue
import android.view.HapticFeedbackConstants
import android.view.KeyEvent
import android.view.MotionEvent
import android.view.View
import android.view.ViewConfiguration
import android.view.accessibility.AccessibilityNodeInfo
import android.widget.LinearLayout
import android.widget.SeekBar
import kotlin.math.min
import kotlin.math.abs
import kotlin.math.roundToInt

/** What the tablet knows about the volume of the PC. */
internal sealed interface VolumeState {
    data object Offline : VolumeState
    /** Connected, and the PC has not answered yet. */
    data object Waiting : VolumeState
    data class Known(val level: Int, val muted: Boolean) : VolumeState
    data object Blocked : VolumeState
    data object Unavailable : VolumeState
}

/** The piece below the controller: the mute key and the bar that shows and sets the level. */
class LevelView(context: Context, attrs: AttributeSet?) : LinearLayout(context, attrs) {
    internal val mute = ShardButton(context).apply {
        form = ShardButton.Form.ICON
        glyphSize = 24f
        glass.energy = .6f
    }
    internal val bar = LevelBar(context)

    init {
        orientation = HORIZONTAL
        clipChildren = false
        addView(mute, LayoutParams(dp(60), dp(56)).apply {
            gravity = android.view.Gravity.CENTER_VERTICAL
            marginEnd = dp(4)
        })
        addView(bar, LayoutParams(0, dp(76), 1f))
        show(VolumeState.Offline)
    }

    internal fun show(state: VolumeState) {
        bar.state = state
        val known = state as? VolumeState.Known
        val muted = known?.muted == true
        mute.icon = if (muted) R.drawable.glyph_mute else R.drawable.glyph_volume
        mute.tone = if (muted) Tone.HEAT else Tone.LIVE
        mute.blocked = state == VolumeState.Blocked
        mute.isEnabled = state != VolumeState.Offline
        mute.contentDescription = context.getString(if (muted) R.string.volume_unmute else R.string.volume_mute)
    }

    internal fun applyTheme() {
        mute.applyTheme()
        bar.applyTheme()
    }
}

/**
 * Splinters that rise from left to right and light up to the level, with a blade where the level is. It follows a
 * finger that moves sideways and leaves one that moves up or down to the screen, which scrolls.
 */
internal class LevelBar(context: Context) : View(context) {
    private val dp = resources.displayMetrics.density
    private val plate = GlassDrawable(context, Material.SUNKEN)
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val words = Paint(Paint.ANTI_ALIAS_FLAG)
    private val number = Paint(Paint.ANTI_ALIAS_FLAG).apply { textAlign = Paint.Align.RIGHT }
    private val shape = Path()
    private val lock = context.getDrawable(R.drawable.glyph_lock)!!.mutate()
    private val slop = ViewConfiguration.get(context).scaledTouchSlop
    private var downX = 0f
    private var downY = 0f
    private var moved = false

    /** The name of the owner for this piece, or null for "Volume". */
    var title: String? = null
        set(value) {
            field = value
            invalidate()
        }

    var dragging = false
        private set

    var state: VolumeState = VolumeState.Offline
        set(value) {
            field = value
            describe()
            invalidate()
        }

    /** The level that a finger, a key or a screen reader asks for. */
    var onLevel: (Int) -> Unit = {}

    /** A tap while there is no level to set. */
    var onTap: () -> Unit = {}

    init {
        isClickable = true
        isFocusable = true
        words.typeface = Type.facet(context)
        number.typeface = Type.facet(context)
        describe()
    }

    fun applyTheme() {
        plate.glass.redraw()
        invalidate()
    }

    private fun describe() {
        contentDescription = when (val now = state) {
            VolumeState.Offline -> context.getString(R.string.volume_offline)
            VolumeState.Waiting -> context.getString(R.string.volume_waiting)
            VolumeState.Blocked -> context.getString(R.string.volume_blocked)
            VolumeState.Unavailable -> context.getString(R.string.volume_unavailable)
            is VolumeState.Known ->
                context.getString(if (now.muted) R.string.volume_value_muted else R.string.volume_value, now.level)
        }
    }

    // A taller bar draws taller splinters, and a larger number when it is wide enough too.
    private val tall get() = ((height - 33 * dp) / (43 * dp)).coerceAtLeast(1f)
    private val grown get() = min(tall, width / (230 * dp)).coerceAtLeast(1f)

    // Where the splinters begin and end. The number has its own place at the right.
    private val first get() = 16 * dp
    private val last get() = width - 74 * dp * grown.coerceAtMost(1.8f)

    private fun levelAt(x: Float) = ((x - first) / (last - first) * 100).roundToInt().coerceIn(0, 100)

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        plate.setBounds(0, 0, w, h)
    }

    private fun sp(value: Float) = TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_SP, value, resources.displayMetrics)

    override fun onDraw(canvas: Canvas) {
        plate.draw(canvas)
        val known = state as? VolumeState.Known
        val muted = known?.muted == true
        val bottom = height - 13 * dp
        val level = known?.level ?: -1

        val pitch = 9 * dp
        val count = ((last - first) / pitch).toInt().coerceAtLeast(1)
        val step = (last - first) / count
        val lean = 3 * dp
        for (i in 0 until count) {
            val at = i / (count - 1f).coerceAtLeast(1f)
            val x = first + i * step
            val top = bottom - (9 * dp + at * 34 * dp) * tall
            val lit = level > 0 && at * 100 <= level
            paint.color = when {
                !lit -> fade(context.role(R.color.edge), if (known == null) .55f else .9f)
                muted -> fade(context.role(R.color.ink_faint), .75f)
                else -> blend(context.role(R.color.depth), context.role(R.color.light), at)
            }
            shape.rewind()
            shape.moveTo(x + lean, top)
            shape.lineTo(x + step - 3 * dp + lean, top)
            shape.lineTo(x + step - 3 * dp, bottom)
            shape.lineTo(x, bottom)
            shape.close()
            canvas.drawPath(shape, paint)
        }

        if (known != null) blade(canvas, first + (last - first) * known.level / 100f, muted)

        words.textSize = sp(14f) * grown.coerceAtMost(1.4f)
        words.color = context.role(if (muted) R.color.heat else R.color.ink_soft)
        val name = title ?: context.getString(R.string.volume_title)
        val said = when {
            state == VolumeState.Unavailable -> context.getString(R.string.volume_unavailable)
            state == VolumeState.Blocked -> context.getString(R.string.volume_locked, name)
            muted -> context.getString(R.string.volume_muted, name)
            else -> name
        }
        val line = android.text.TextUtils.ellipsize(said, android.text.TextPaint(words), last - first,
            android.text.TextUtils.TruncateAt.END)
        canvas.drawText(line, 0, line.length, first, 10 * dp + words.textSize * .8f, words)

        val right = width - 18 * dp
        if (state == VolumeState.Blocked) {
            lock.setTint(context.role(R.color.ink_soft))
            lock.setBounds((right - 28 * dp).toInt(), (height / 2 - 14 * dp).toInt(), right.toInt(), (height / 2 + 14 * dp).toInt())
            lock.draw(canvas)
        } else {
            number.textSize = (sp(28f) * grown.coerceAtMost(2f)).coerceAtMost(height * .5f)
            number.color = context.role(when {
                known == null -> R.color.ink_faint
                muted -> R.color.ink_soft
                else -> R.color.ink
            })
            canvas.drawText(known?.level?.toString() ?: "—", right, height / 2f + number.textSize * .36f, number)
        }
        if (isFocused) plate.glass.drawFocus(canvas)
    }

    private fun blade(canvas: Canvas, x: Float, muted: Boolean) {
        val top = 30 * dp
        val bottom = height - 7 * dp
        val lean = 5 * dp
        fun quad(half: Float) {
            shape.rewind()
            shape.moveTo(x - half + lean, top)
            shape.lineTo(x + half + lean, top)
            shape.lineTo(x + half - lean, bottom)
            shape.lineTo(x - half - lean, bottom)
            shape.close()
        }
        val color = context.role(if (muted) R.color.ink_soft else R.color.core)
        paint.color = fade(context.role(R.color.canvas), 1f)
        quad(6 * dp)
        canvas.drawPath(shape, paint)
        paint.color = color
        quad(if (dragging) 4.5f * dp else 3 * dp)
        canvas.drawPath(shape, paint)
    }

    @SuppressLint("ClickableViewAccessibility")
    override fun onTouchEvent(event: MotionEvent): Boolean {
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                downX = event.x
                downY = event.y
                moved = false
            }
            MotionEvent.ACTION_MOVE -> {
                val across = abs(event.x - downX)
                val down = abs(event.y - downY)
                if (across > slop || down > slop) moved = true
                if (!dragging && state is VolumeState.Known && across > slop && across > down) {
                    dragging = true
                    parent?.requestDisallowInterceptTouchEvent(true)
                    performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY)
                }
                if (dragging) set(levelAt(event.x))
            }
            MotionEvent.ACTION_UP -> {
                if (dragging) {
                    dragging = false
                    set(levelAt(event.x))
                    invalidate()
                } else if (!moved) {
                    if (state is VolumeState.Known) {
                        performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY)
                        set(levelAt(event.x))
                    } else performClick()
                }
            }
            MotionEvent.ACTION_CANCEL -> {
                dragging = false
                invalidate()
            }
        }
        return true
    }

    override fun performClick(): Boolean {
        super.performClick()
        if (state !is VolumeState.Known) onTap()
        return true
    }

    private fun set(level: Int) {
        if ((state as? VolumeState.Known)?.level != level) onLevel(level) else invalidate()
    }

    private fun nudge(by: Int): Boolean {
        val now = state as? VolumeState.Known ?: return false
        set((now.level + by).coerceIn(0, 100))
        return true
    }

    override fun onKeyDown(keyCode: Int, event: KeyEvent): Boolean = when (keyCode) {
        KeyEvent.KEYCODE_DPAD_LEFT -> nudge(-STEP) || super.onKeyDown(keyCode, event)
        KeyEvent.KEYCODE_DPAD_RIGHT -> nudge(STEP) || super.onKeyDown(keyCode, event)
        else -> super.onKeyDown(keyCode, event)
    }

    override fun getAccessibilityClassName(): CharSequence = SeekBar::class.java.name

    override fun onInitializeAccessibilityNodeInfo(info: AccessibilityNodeInfo) {
        super.onInitializeAccessibilityNodeInfo(info)
        val now = state as? VolumeState.Known ?: return
        @Suppress("DEPRECATION")
        info.rangeInfo = AccessibilityNodeInfo.RangeInfo.obtain(
            AccessibilityNodeInfo.RangeInfo.RANGE_TYPE_INT, 0f, 100f, now.level.toFloat())
        info.addAction(AccessibilityNodeInfo.AccessibilityAction.ACTION_SCROLL_FORWARD)
        info.addAction(AccessibilityNodeInfo.AccessibilityAction.ACTION_SCROLL_BACKWARD)
        info.addAction(AccessibilityNodeInfo.AccessibilityAction.ACTION_SET_PROGRESS)
    }

    override fun performAccessibilityAction(action: Int, arguments: Bundle?): Boolean = when (action) {
        AccessibilityNodeInfo.ACTION_SCROLL_FORWARD -> nudge(STEP)
        AccessibilityNodeInfo.ACTION_SCROLL_BACKWARD -> nudge(-STEP)
        AccessibilityNodeInfo.AccessibilityAction.ACTION_SET_PROGRESS.id -> {
            val wanted = arguments?.getFloat(AccessibilityNodeInfo.ACTION_ARGUMENT_PROGRESS_VALUE, -1f) ?: -1f
            if (state !is VolumeState.Known || wanted < 0f) false
            else {
                set(wanted.roundToInt().coerceAtMost(100))
                true
            }
        }
        else -> super.performAccessibilityAction(action, arguments)
    }

    private companion object {
        const val STEP = 5
    }
}

/**
 * Keeps both pieces and the PC in step. The finger is obeyed at once and only the newest level waits to be sent. An
 * answer never moves a value back that the user has changed since the question.
 */
internal class VolumeControl(private val remote: RemotePanel) : PcPart {
    /** The pieces of the screen that show the volume. */
    private var views = emptyList<LevelView>()
    private val handler = Handler(Looper.getMainLooper())
    private var requests: SmallRequests? = null
    private var state: VolumeState = VolumeState.Offline
    // How often the user changed each value, and the newest of those changes that the PC has answered.
    private var levelEdits = 0
    private var levelAnswered = 0
    private var muteEdits = 0
    private var muteAnswered = 0
    private val tick = object : Runnable {
        override fun run() {
            // A refused request writes a line on the PC, so a locked piece does not ask by the clock.
            if (state != VolumeState.Blocked) read()
            handler.postDelayed(this, EVERY_MILLIS)
        }
    }
    private val again = Runnable { read() }

    fun show(next: List<LevelView>) {
        views = next
        for (view in views) {
            view.bar.onLevel = ::level
            view.bar.onTap = ::tapped
            view.mute.setOnClickListener { mute() }
            view.mute.onRefused = remote::offline
            view.show(state)
        }
        screenChanged()
    }

    override fun attach(requests: SmallRequests) {
        this.requests = requests
        levelEdits = 0
        levelAnswered = 0
        muteEdits = 0
        muteAnswered = 0
        render(VolumeState.Waiting)
        read()
        schedule()
    }

    override fun detach() {
        requests = null
        handler.removeCallbacks(again)
        handler.removeCallbacks(tick)
        render(VolumeState.Offline)
    }

    fun applyTheme() = views.forEach { it.applyTheme() }

    /** A key has changed the volume. Windows applies it a moment after it has taken the press. */
    fun changedOnPc() {
        handler.removeCallbacks(again)
        handler.postDelayed(again, KEY_MILLIS)
    }

    /** The PC just allowed it, so the level comes before the next touch. */
    fun granted(what: String) {
        if (what == GRANT) read()
    }

    /** Another screen is on. A piece that is on it asks at once and then by the clock, while it is there. */
    fun screenChanged() {
        schedule()
        if (views.any { it.isShown }) read()
    }

    private fun schedule() {
        handler.removeCallbacks(tick)
        if (requests != null && views.any { it.isShown }) handler.postDelayed(tick, EVERY_MILLIS)
    }

    private fun render(state: VolumeState) {
        this.state = state
        views.forEach { it.show(state) }
    }

    private fun tapped() {
        when (state) {
            VolumeState.Offline -> remote.offline()
            // The owner may have allowed it since. Only a new refusal is explained.
            else -> read(explain = true)
        }
    }

    private fun level(level: Int) {
        val now = state as? VolumeState.Known ?: return
        val at = ++levelEdits
        render(now.copy(level = level))
        send("volume", AudioRequest.level(level), explain = true) { volume ->
            levelAnswered = at
            val known = state as? VolumeState.Known
            if (known != null && at == levelEdits && !dragging) render(known.copy(level = volume.level))
        }
    }

    private fun mute() {
        val now = state as? VolumeState.Known ?: return tapped()
        val at = ++muteEdits
        render(now.copy(muted = !now.muted))
        send("mute", AudioRequest.mute(!now.muted), explain = true) { volume ->
            muteAnswered = at
            val known = state as? VolumeState.Known
            if (known != null && at == muteEdits) render(known.copy(muted = volume.muted))
        }
    }

    private fun read(explain: Boolean = false) {
        val levelAt = levelEdits
        val muteAt = muteEdits
        send("volume-state", AudioRequest.state(), explain) { volume ->
            val known = state as? VolumeState.Known
            if (known == null) return@send render(VolumeState.Known(volume.level, volume.muted))
            // A reading that was overtaken by a change, or that waits before one in the queue, is old.
            val level = if (levelAt == levelEdits && levelAnswered == levelEdits && !dragging) volume.level else known.level
            val muted = if (muteAt == muteEdits && muteAnswered == muteEdits) volume.muted else known.muted
            render(VolumeState.Known(level, muted))
        }
    }

    private val dragging get() = views.any { it.bar.dragging }

    private fun send(key: String, request: AudioRequest, explain: Boolean, apply: (AudioReply.Volume) -> Unit) {
        val to = requests ?: return
        to.submit(key, request) { outcome ->
            if (to !== requests) return@submit
            when (outcome) {
                DevOutcome.Blocked -> {
                    render(VolumeState.Blocked)
                    if (explain) explainBlocked()
                }
                is DevOutcome.Reply -> when (val reply = outcome.value) {
                    AudioReply.Unavailable -> render(VolumeState.Unavailable)
                    is AudioReply.Volume -> apply(reply)
                }
            }
        }
    }

    private fun explainBlocked() {
        val context = views.firstOrNull()?.context ?: return
        val name = context.getString(R.string.volume_title)
        remote.refused(context.getString(R.string.pc_denied, name), context.getString(R.string.pc_grant, GRANT), GRANT, name)
    }

    private companion object {
        const val GRANT = "media.level"
        const val EVERY_MILLIS = 5_000L
        const val KEY_MILLIS = 250L
    }
}
