package io.github.mattcarneiiro.shieldbreaker

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.text.InputType
import android.view.HapticFeedbackConstants
import android.view.MotionEvent
import android.view.View
import android.view.ViewConfiguration
import android.view.ViewGroup
import android.view.inputmethod.EditorInfo
import android.widget.EditText
import android.widget.LinearLayout
import kotlin.math.hypot

/** The surface that works as the mouse: one finger moves, a tap clicks, two fingers scroll or click right. */
@SuppressLint("ViewConstructor")
internal class TouchSurface(context: Context) : View(context) {
    var onMove: (Int, Int) -> Unit = { _, _ -> }
    var onScroll: (Int) -> Unit = {}
    var onTap: (PointerAction) -> Unit = {}

    /** The first finger of a new gesture came down. */
    var onBegin: () -> Unit = {}

    private val slop = ViewConfiguration.get(context).scaledTouchSlop
    private val plate = GlassDrawable(context, Material.SUNKEN) { w, h, dp -> Shard.cut(w, h, 22 * dp, 6 * dp) }
    private val light = Paint(Paint.ANTI_ALIAS_FLAG)
    private val icon = context.getDrawable(R.drawable.glyph_mouse)!!.mutate()
    private var lastX = 0f
    private var lastY = 0f
    private var way = 0f
    private var most = 0
    private var began = 0L
    private var restX = 0f
    private var restY = 0f
    private var down = false

    var locked = false
        set(value) {
            if (field == value) return
            field = value
            invalidate()
        }
    private val lock = context.getDrawable(R.drawable.glyph_lock)!!.mutate()

    init {
        background = plate
        isClickable = true
        isFocusable = true
        contentDescription = context.getString(R.string.input_surface)
    }

    fun applyTheme() {
        plate.glass.redraw()
        invalidate()
    }

    /** The middle of the fingers, without the one that is leaving. */
    private fun middle(event: MotionEvent): Pair<Float, Float> {
        val leaving = if (event.actionMasked == MotionEvent.ACTION_POINTER_UP) event.actionIndex else -1
        val fingers = (0 until event.pointerCount).filter { it != leaving }
        return fingers.map(event::getX).average().toFloat() to fingers.map(event::getY).average().toFloat()
    }

    @SuppressLint("ClickableViewAccessibility")
    override fun onTouchEvent(event: MotionEvent): Boolean {
        val (x, y) = middle(event)
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                // The page must not scroll with the pointer.
                parent?.requestDisallowInterceptTouchEvent(true)
                down = true
                way = 0f
                most = 1
                began = event.eventTime
                restX = 0f
                restY = 0f
                onBegin()
            }
            MotionEvent.ACTION_POINTER_DOWN -> most = maxOf(most, event.pointerCount)
            MotionEvent.ACTION_MOVE -> {
                val dx = x - lastX
                val dy = y - lastY
                val before = way
                way += hypot(dx, dy)
                // The first small steps can still become a tap.
                if (way > slop) {
                    val part = if (before > slop) 1f else (way - slop) / (way - before)
                    slide(event.pointerCount, dx * part, dy * part)
                }
            }
            MotionEvent.ACTION_UP -> {
                down = false
                if (way <= slop && event.eventTime - began < TAP_MILLIS) {
                    if (most == 1) performClick()
                    else if (most == 2) tap(PointerAction.RIGHT_CLICK)
                }
            }
            MotionEvent.ACTION_CANCEL -> down = false
        }
        lastX = x
        lastY = y
        invalidate()
        return true
    }

    private fun slide(fingers: Int, dx: Float, dy: Float) {
        restX += dx * SPEED
        restY += dy * if (fingers == 1) SPEED else WHEEL
        val stepX = restX.toInt()
        val stepY = restY.toInt()
        restX -= stepX
        restY -= stepY
        // The page follows the fingers, as on the tablet itself.
        if (fingers > 1) {
            restX = 0f
            if (stepY != 0) onScroll(stepY)
        } else if (stepX != 0 || stepY != 0) onMove(stepX, stepY)
    }

    private fun tap(action: PointerAction) {
        performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY)
        onTap(action)
    }

    override fun performClick(): Boolean {
        super.performClick()
        tap(PointerAction.CLICK)
        return true
    }

    override fun onDraw(canvas: Canvas) {
        val glyph = if (locked) lock else icon
        val half = dp(17)
        glyph.setTint(context.role(R.color.ink_faint))
        glyph.setBounds(width / 2 - half, height / 2 - half, width / 2 + half, height / 2 + half)
        glyph.draw(canvas)
        if (!down) return
        light.color = fade(context.role(if (locked) R.color.heat else R.color.light), .28f)
        canvas.drawCircle(lastX, lastY, dp(26).toFloat(), light)
    }

    private companion object {
        const val SPEED = 1.3f
        const val WHEEL = 1.6f
        const val TAP_MILLIS = 260L
    }
}

/** The left button. It stays down on the PC as long as the finger is on it. */
@SuppressLint("ViewConstructor")
internal class HoldButton(context: Context) : ShardButton(context) {
    var onHold: (Boolean) -> Unit = {}
    private var holding = false

    @SuppressLint("ClickableViewAccessibility")
    override fun onTouchEvent(event: MotionEvent): Boolean {
        val mine = super.onTouchEvent(event)
        when (event.actionMasked) {
            // Nothing more comes for a touch that the slanted side gave to the neighbour.
            MotionEvent.ACTION_DOWN -> if (mine && isEnabled) {
                parent?.requestDisallowInterceptTouchEvent(true)
                hold(true)
            }
            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> post { hold(false) }
        }
        return mine
    }

    private fun hold(on: Boolean) {
        if (holding == on) return
        holding = on
        onHold(on)
    }

    /** A keyboard and a screen reader press it without a touch. */
    override fun performClick(): Boolean {
        if (holding || !isEnabled) return false
        super.performClick()
        onHold(true)
        onHold(false)
        return true
    }

    fun drop() = hold(false)
}

/** The mouse and the keyboard of the PC. */
internal class InputScreen(private val container: LinearLayout, private val remote: RemotePanel, wide: Boolean) {
    private val context = container.context
    private var queue: InputQueue? = null
    private val surface = TouchSurface(context)
    private val leftKey = HoldButton(context).apply {
        form = ShardButton.Form.KEY
        setText(R.string.input_left)
        glass.energy = .6f
    }
    private val rightKey = piece(R.string.input_right)
    private val send = piece(R.string.input_send).apply { glass.energy = .8f }
    private val keys = PcKey.entries.map { key ->
        piece(key.label).apply {
            tag = key
            icon = key.icon
            // An arrow says it by itself, and the four fit next to each other.
            if (key in ARROWS) {
                text = ""
                contentDescription = context.getString(key.label)
            }
            setOnClickListener { queue?.key(key) }
        }
    }

    internal val field = EditText(context).apply {
        id = R.id.input_text
        hint = context.getString(R.string.input_hint)
        // One line for the keyboard, so that it has Send, but long texts still wrap.
        inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_CAP_SENTENCES or InputType.TYPE_TEXT_FLAG_AUTO_CORRECT
        setHorizontallyScrolling(false)
        maxLines = 3
        imeOptions = EditorInfo.IME_ACTION_SEND or EditorInfo.IME_FLAG_NO_EXTRACT_UI or EditorInfo.IME_FLAG_NO_FULLSCREEN
        setOnEditorActionListener { _, action, event ->
            val sends = action == EditorInfo.IME_ACTION_SEND ||
                event?.keyCode == android.view.KeyEvent.KEYCODE_ENTER && event.action == android.view.KeyEvent.ACTION_DOWN
            if (sends) sendText()
            sends
        }
    }

    /** What the PC has not typed yet, while a text is on its way. */
    private var rest: String? = null
    private var part = ""

    // After a refusal the rest of the same touch stays quiet.
    private var refused = false

    // The bar says why the PC refused. It ends when the PC accepts again.
    private var warned = false
    private val keepDown = object : Runnable {
        override fun run() {
            // A refused button is not down, and each new question would show the refusal again.
            if (refused) return
            queue?.move(0, 0)
            container.postDelayed(this, KEEP_MILLIS)
        }
    }

    init {
        Look.field(field)
        surface.id = R.id.input_surface
        send.id = R.id.input_send
        leftKey.id = R.id.input_left
        rightKey.id = R.id.input_right
        container.isMotionEventSplittingEnabled = true
        val writing = LinearLayout(context).apply {
            gravity = android.view.Gravity.CENTER_VERTICAL
            addView(field, LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f).apply { marginEnd = dp(6) })
            addView(send, LinearLayout.LayoutParams(dp(112), dp(60)))
        }
        val buttons = ShardGrid(context).apply {
            columns = 2
            addView(leftKey)
            addView(rightKey)
        }
        val board = ShardGrid(context).apply { columns = 4 }
        keys.forEach(board::addView)
        fun fill(height: Int = LinearLayout.LayoutParams.WRAP_CONTENT, top: Int = 0) =
            LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, height).apply { topMargin = container.dp(top) }
        if (wide) {
            container.orientation = LinearLayout.HORIZONTAL
            container.isBaselineAligned = false
            container.addView(column {
                addView(surface, fill(dp(330), 8))
                addView(buttons, fill(top = 8))
            }, LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 54f).apply { marginEnd = container.dp(18) })
            container.addView(column {
                addView(writing, fill(top = 8))
                addView(board, fill(top = 14))
            }, LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 46f))
        } else {
            container.orientation = LinearLayout.VERTICAL
            container.addView(writing, fill(top = 6))
            container.addView(surface, fill(container.dp(360), 10))
            container.addView(buttons, fill(top = 8))
            container.addView(board, fill(top = 12))
        }

        surface.onBegin = {
            refused = false
            if (queue == null) remote.offline()
        }
        surface.onMove = { x, y -> if (!refused) queue?.move(x, y) }
        surface.onScroll = { if (!refused) queue?.scroll(it) }
        surface.onTap = { if (!refused) queue?.press(it) }
        leftKey.onHold = ::hold
        rightKey.setOnClickListener {
            refused = false
            queue?.press(PointerAction.RIGHT_CLICK)
        }
        send.setOnClickListener { sendText() }
        for (button in keys + listOf(leftKey, rightKey, send)) button.onRefused = { remote.offline() }
        detach()
    }

    private fun piece(label: Int) = ShardButton(context).apply {
        form = ShardButton.Form.KEY
        setText(label)
        glass.energy = .4f
    }

    private fun column(fill: LinearLayout.() -> Unit) = LinearLayout(context).apply {
        orientation = LinearLayout.VERTICAL
        fill()
    }

    fun attach(queue: InputQueue) {
        this.queue = queue
        queue.onReply = { kind, outcome -> if (this.queue === queue) answered(kind, outcome) }
        enable()
        if (container.isShown) opened()
    }

    fun detach() {
        queue = null
        leftKey.drop()
        container.removeCallbacks(keepDown)
        surface.locked = false
        lockKeys(false)
        rest?.let {
            // The connection ended before the answer, so the last part may be there already.
            finish(it)
            remote.caution(context.getString(R.string.input_unknown), context.getString(R.string.input_unknown_hint))
        }
        enable()
    }

    /** Asks for the permission with a step of nothing, so that the lock is there before the first touch. */
    fun opened() {
        refused = false
        queue?.move(0, 0)
    }

    fun closed() = leftKey.drop()

    fun applyTheme() {
        Look.field(field)
        surface.applyTheme()
    }

    private fun enable() {
        val live = queue != null
        for (button in keys + listOf(leftKey, rightKey)) button.isEnabled = live
        send.isEnabled = live && rest == null
        field.isEnabled = rest == null
    }

    private fun hold(on: Boolean) {
        container.removeCallbacks(keepDown)
        if (on) refused = false
        queue?.press(if (on) PointerAction.DOWN else PointerAction.UP)
        if (on) container.postDelayed(keepDown, KEEP_MILLIS)
    }

    private fun sendText() {
        if (queue == null) return remote.offline()
        if (rest != null) return
        val text = InputRequest.clean(field.text.toString())
        if (text.isEmpty()) return
        rest = text
        send.waiting(true)
        next()
        enable()
    }

    private fun next() {
        part = InputRequest.chunk(requireNotNull(rest))
        if (queue?.text(part) != true) finish(requireNotNull(rest))
    }

    private fun finish(left: String) {
        rest = null
        send.waiting(false)
        field.setText(left)
        field.setSelection(left.length)
        enable()
    }

    private fun answered(kind: InputKind, outcome: DevOutcome<InputStatus>) {
        val status = (outcome as? DevOutcome.Reply)?.value
        if (kind == InputKind.POINTER) surface.locked = outcome == DevOutcome.Blocked
        else lockKeys(outcome == DevOutcome.Blocked)
        if (status == InputStatus.DONE) {
            if (warned) remote.leave()
            warned = false
            if (kind == InputKind.TEXT) rest?.let {
                val left = it.removePrefix(part)
                rest = left
                if (left.isNotEmpty()) next() else {
                    finish("")
                    send.succeeded()
                    if (field.isShown) field.requestFocus()
                }
            }
            return
        }
        if (kind == InputKind.POINTER) refused = true
        warned = true
        queue?.clear()
        rest?.let {
            finish(it)
            send.failed()
        }
        val pointer = kind == InputKind.POINTER
        when {
            outcome == DevOutcome.Blocked -> remote.refused(context.getString(R.string.input_blocked),
                context.getString(R.string.pc_grant, context.getString(if (pointer) R.string.input_mouse_grant else R.string.input_keyboard_grant)),
                if (pointer) MOUSE else KEYBOARD, context.getString(if (pointer) R.string.ask_name_mouse else R.string.ask_name_keyboard))
            // While a question is open the PC takes no input, and the bar says that it waits there.
            status == InputStatus.PROTECTED && remote.waitingForPc -> remote.leave()
            status == InputStatus.PROTECTED -> remote.caution(context.getString(R.string.input_protected),
                context.getString(R.string.input_protected_hint))
            else -> remote.caution(context.getString(if (pointer) R.string.input_mouse_failed else R.string.input_keyboard_failed),
                context.getString(R.string.input_failed_hint))
        }
    }

    /** The PC just allowed it, so the lock goes before the next touch. */
    fun granted(what: String) {
        when (what) {
            MOUSE -> surface.locked = false
            KEYBOARD -> lockKeys(false)
            else -> return
        }
        refused = false
        warned = false
    }

    /** The small keys turn dark. Only Send has room for the lock. */
    private fun lockKeys(blocked: Boolean) {
        for (button in keys + send) button.blocked = blocked
        send.mark = if (blocked) ShardButton.Mark.LOCK else ShardButton.Mark.NONE
    }

    private companion object {
        // Well below the two seconds after which the PC lets the button go.
        const val KEEP_MILLIS = 500L
        const val MOUSE = "input.mouse"
        const val KEYBOARD = "input.keyboard"
        val ARROWS = setOf(PcKey.LEFT, PcKey.UP, PcKey.DOWN, PcKey.RIGHT)
    }
}
