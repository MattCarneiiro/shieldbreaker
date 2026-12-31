package io.github.mattcarneiiro.shieldbreaker

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.Path
import android.text.Layout
import android.text.StaticLayout
import android.text.TextPaint
import android.text.TextUtils
import android.text.format.DateFormat
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.widget.LinearLayout
import java.util.Date
import kotlin.math.abs
import kotlin.math.hypot
import kotlin.math.max
import kotlin.math.min

/**
 * The largest text of [sizes] pixels that shows all of [text] without breaking a word. A text that no size can show,
 * such as a very long name of a file, ends in an ellipsis at the smallest one.
 */
private fun fit(text: CharSequence, paint: TextPaint, width: Int, height: Float, lines: Int, sizes: ClosedRange<Float>,
                align: Layout.Alignment): StaticLayout {
    var size = max(sizes.endInclusive, sizes.start)
    while (true) {
        paint.textSize = size
        val drawn = StaticLayout.Builder.obtain(text, 0, text.length, paint, width.coerceAtLeast(1))
            .setAlignment(align).setMaxLines(lines).setEllipsize(TextUtils.TruncateAt.END)
            .setEllipsizedWidth(width.coerceAtLeast(1)).setIncludePad(false).build()
        val whole = (0 until drawn.lineCount).none { drawn.getEllipsisCount(it) > 0 } &&
            (0 until drawn.lineCount - 1).none { drawn.text[drawn.getLineEnd(it) - 1].let { c -> !c.isWhitespace() && c !in "-/_." } }
        if (size <= sizes.start || whole && drawn.height <= height) return drawn
        size = max(sizes.start, size - 1.5f)
    }
}

private fun cut(drawn: StaticLayout) = (0 until drawn.lineCount).any { drawn.getEllipsisCount(it) > 0 }

private fun Canvas.text(drawn: StaticLayout, x: Float, y: Float) {
    save()
    translate(x, y)
    drawn.draw(this)
    restore()
}

private fun View.sp(value: Float) =
    TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_SP, value, resources.displayMetrics)

/**
 * A piece that is tapped: an action, a program or a tool. It takes the room that it gets: a large one stands around a
 * broken emblem with the light of the strike running to its edges, and a low one is a key with its icon beside the name.
 * A program has its first letter in place of an icon. The text is the name and [detail] a line about it.
 */
@SuppressLint("ViewConstructor")
internal class PieceTile(context: Context, private val initial: Boolean) : ShardButton(context) {
    private val dp = resources.displayMetrics.density
    private val name = TextPaint(Paint.ANTI_ALIAS_FLAG).apply { typeface = Type.facet(context) }
    private val small = TextPaint(Paint.ANTI_ALIAS_FLAG)
    private val letter = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        typeface = Type.facet(context)
        textAlign = Paint.Align.CENTER
    }
    private val fill = Paint(Paint.ANTI_ALIAS_FLAG)
    private val lock = context.getDrawable(R.drawable.glyph_lock)!!.mutate()
    private var glyph = 0
    private var picture: android.graphics.drawable.Drawable? = null

    /** What is drawn now, for the tests that look for a cut name. */
    internal var title: StaticLayout? = null
        private set
    private var note: StaticLayout? = null

    init {
        form = Form.FREE
        glass.energy = .6f
    }

    override fun onMeasure(widthSpec: Int, heightSpec: Int) {
        val height = if (MeasureSpec.getMode(heightSpec) == MeasureSpec.EXACTLY) MeasureSpec.getSize(heightSpec)
            else (LEAST_HEIGHT * dp).toInt()
        setMeasuredDimension(MeasureSpec.getSize(widthSpec), height)
    }

    @SuppressLint("MissingSuperCall")
    override fun onDraw(canvas: Canvas) {
        glass.draw(canvas)
        val off = !isEnabled || blocked
        name.color = context.role(if (off) R.color.ink_soft else R.color.ink)
        small.color = context.role(if (off) R.color.ink_faint else R.color.ink_soft)
        val left = glass.shard?.span(height / 2f)?.first ?: 0f
        val right = glass.shard?.span(height / 2f)?.second ?: width.toFloat()
        if (height >= STACKED * dp && width >= 120 * dp) stacked(canvas, left, right, off)
        else key(canvas, left, right, off)
        if (mark == Mark.LOCK) {
            val size = (if (height >= STACKED * dp) 26 else 17) * dp
            val top = 11 * dp
            val end = (glass.shard?.span(top + size / 2)?.second ?: width.toFloat()) - 11 * dp
            lock.setTint(context.role(R.color.ink_soft))
            lock.setBounds((end - size).toInt(), top.toInt(), end.toInt(), (top + size).toInt())
            lock.draw(canvas)
        }
        if (isFocused) glass.drawFocus(canvas)
    }

    /** The emblem, the name and the line about it, one below the other in the middle. */
    private fun stacked(canvas: Canvas, left: Float, right: Float, off: Boolean) {
        val room = (right - left - 24 * dp).toInt()
        var emblem = min(min(room * .46f, height * .38f), 190 * dp).coerceAtLeast(40 * dp)
        val biggest = (emblem * .24f).coerceIn(sp(17f), sp(34f))
        val line = detail?.takeIf { it.isNotEmpty() }?.takeIf { height >= 150 * dp }
        small.textSize = (emblem * .13f).coerceIn(sp(13f), sp(17f))
        val note = line?.let { fit(it, small, room, small.textSize * 2.6f, 2, small.textSize..small.textSize,
            Layout.Alignment.ALIGN_CENTER) }?.takeIf { !cut(it) }
        val under = note?.let { it.height + 8 * dp } ?: 0f
        val title = fit(text, name, room, height - emblem - under - 30 * dp, 3, sp(13f)..biggest,
            Layout.Alignment.ALIGN_CENTER)
        emblem = min(emblem, height - title.height - under - 26 * dp).coerceAtLeast(32 * dp)
        this.title = title
        this.note = note
        val gap = emblem * .14f
        val top = (height - emblem - gap - title.height - under) / 2
        val middle = (left + right) / 2
        if (emblem >= 92 * dp) cracks(canvas, middle, top + emblem / 2, emblem / 2, off)
        emblem(canvas, middle - emblem / 2, top, emblem, off)
        val x = middle - room / 2f
        canvas.text(title, x, top + emblem + gap)
        note?.let { canvas.text(it, x, top + emblem + gap + title.height + 8 * dp) }
    }

    /** A low piece: the icon beside the name. */
    private fun key(canvas: Canvas, left: Float, right: Float, off: Boolean) {
        val narrow = width < 170 * dp
        val start = left + (if (narrow) 9 else 16) * dp
        val size = (if (initial) (if (narrow) 30 else 40) else (if (narrow) 22 else 28)) * dp
        val from = start + size + (if (narrow) 8 else 14) * dp
        val room = (right - from - (if (mark == Mark.LOCK) 30 else if (narrow) 6 else 12) * dp).toInt()
        val sizes = sp(12f)..sp(if (narrow) 16f else 18f)
        var title = fit(text, name, room, height - 12 * dp, 2, sizes, Layout.Alignment.ALIGN_NORMAL)
        if (height >= 92 * dp && cut(title))
            title = fit(text, name, room, height - 12 * dp, 3, sizes, Layout.Alignment.ALIGN_NORMAL)
        small.textSize = sp(13f)
        val note = detail?.takeIf { it.isNotEmpty() }?.let {
            fit(it, small, room, small.textSize * 2.8f, 2, small.textSize..small.textSize, Layout.Alignment.ALIGN_NORMAL)
        }?.takeIf { !cut(it) && title.height + it.height + 18 * dp <= height }
        this.title = title
        this.note = note
        val top = (height - title.height - (note?.let { it.height + 2 * dp } ?: 0f)) / 2
        emblem(canvas, start, (height - size) / 2, size, off, plain = !initial)
        canvas.text(title, from, top)
        note?.let { canvas.text(it, from, top + title.height + 2 * dp) }
    }

    private fun tint(off: Boolean): Int = context.role(if (off) R.color.ink_faint else if (tone == Tone.HEAT) R.color.heat
        else if (initial) LIGHTS[Math.floorMod(first().hashCode(), LIGHTS.size)] else R.color.light)

    private fun first(): String {
        val value = text.toString()
        if (value.isEmpty()) return ""
        val point = value.codePoints().toArray().firstOrNull(Character::isLetterOrDigit) ?: value.codePointAt(0)
        return String(Character.toChars(Character.toUpperCase(point)))
    }

    /** A shard that broke off the plate, with the icon or the first letter on it. A [plain] one is only the icon. */
    private fun emblem(canvas: Canvas, x: Float, y: Float, size: Float, off: Boolean, plain: Boolean = false) {
        val color = tint(off)
        if (!plain) {
            val contrast = DeckTheme.current == DeckTheme.HIGH_CONTRAST
            fun shard(vararg points: Float) = Path().apply {
                for (i in points.indices step 2) {
                    if (i == 0) moveTo(x + points[i] * size, y + points[i + 1] * size)
                    else lineTo(x + points[i] * size, y + points[i + 1] * size)
                }
                close()
            }
            val body = shard(.04f, 0f, .76f, 0f, 1f, .24f, .96f, 1f, .2f, 1f, 0f, .8f)
            fill.style = Paint.Style.FILL
            fill.color = context.role(if (contrast) R.color.canvas else R.color.shell_high)
            canvas.drawPath(body, fill)
            fill.color = fade(color, if (off) .4f else .85f)
            canvas.drawPath(shard(.79f, 0f, 1f, .21f, .72f, .27f), fill)
            fill.style = Paint.Style.STROKE
            fill.strokeWidth = max(1.5f * dp, size * .012f)
            fill.color = if (contrast) context.role(R.color.edge) else fade(color, .55f)
            canvas.drawPath(body, fill)
        }
        if (initial) {
            letter.textSize = size * .52f
            letter.color = color
            canvas.drawText(first(), x + size / 2, y + size / 2 - (letter.ascent() + letter.descent()) / 2, letter)
            return
        }
        if (glyph != icon) {
            glyph = icon
            picture = if (icon == 0) null else context.getDrawable(icon)!!.mutate()
        }
        val half = size * if (plain) .5f else .28f
        picture?.apply {
            setTint(if (off) context.role(R.color.ink_faint) else if (plain) context.role(R.color.ink) else color)
            setBounds((x + size / 2 - half).toInt(), (y + size / 2 - half).toInt(), (x + size / 2 + half).toInt(),
                (y + size / 2 + half).toInt())
            draw(canvas)
        }
    }

    /** Light leaves the emblem through the seams of the piece, as it does through the plate behind it. */
    private fun cracks(canvas: Canvas, x: Float, y: Float, radius: Float, off: Boolean) {
        if (DeckTheme.current == DeckTheme.HIGH_CONTRAST) return
        val shape = glass.shard ?: return
        canvas.save()
        canvas.clipPath(shape.path)
        fill.style = Paint.Style.FILL
        fill.color = if (off) 0x8C030605.toInt() else fade(tint(false), .28f)
        for (ray in RAYS) {
            val (dx, dy, bend) = ray
            val length = hypot(dx, dy)
            val ux = dx / length
            val uy = dy / length
            val reach = hypot(width.toFloat(), height.toFloat())
            val from = radius * 1.18f
            val mid = from + radius * .7f
            val half = 1.6f * dp
            canvas.drawPath(Path().apply {
                moveTo(x + ux * from - uy * half, y + uy * from + ux * half)
                lineTo(x + ux * mid - uy * (half * .5f + bend * dp), y + uy * mid + ux * (half * .5f + bend * dp))
                lineTo(x + ux * reach, y + uy * reach)
                lineTo(x + ux * mid - uy * (bend * dp - half * .5f), y + uy * mid + ux * (bend * dp - half * .5f))
                lineTo(x + ux * from + uy * half, y + uy * from - ux * half)
                close()
            }, fill)
        }
        canvas.restore()
    }

    private companion object {
        const val LEAST_HEIGHT = 72
        /** From this height on the emblem stands above the name. */
        const val STACKED = 120
        val LIGHTS = intArrayOf(R.color.light, R.color.core, R.color.depth)
        /** Directions of the cracks and how far each one bends. */
        val RAYS = listOf(Triple(-1f, -.62f, 9f), Triple(.94f, -.8f, -7f), Triple(1f, .46f, 8f), Triple(-.86f, .9f, -10f))
    }
}

/** A heading, a value as large as the room allows, and a line below it. */
@SuppressLint("ViewConstructor")
internal class Readout(context: Context, private val heading: CharSequence) : View(context) {
    private val dp = resources.displayMetrics.density
    private val head = TextPaint(Paint.ANTI_ALIAS_FLAG)
    private val big = TextPaint(Paint.ANTI_ALIAS_FLAG).apply { typeface = Type.facet(context) }
    private val below = TextPaint(Paint.ANTI_ALIAS_FLAG)
    private var value: CharSequence = ""
    private var line: CharSequence = ""
    private var role = R.color.ink

    /** What is drawn now, for the tests that look for a cut text. */
    internal var drawn: List<StaticLayout> = emptyList()
        private set

    init {
        isFocusable = true
    }

    fun show(value: CharSequence, line: CharSequence = "", role: Int = R.color.ink) {
        this.value = value
        this.line = line
        this.role = role
        contentDescription = listOf(heading, value, line).filter { it.isNotEmpty() }.joinToString(", ")
        invalidate()
    }

    val shown get() = value

    override fun onDraw(canvas: Canvas) {
        val room = width.coerceAtLeast(1)
        head.color = context.role(R.color.ink_soft)
        big.color = context.role(role)
        below.color = context.role(R.color.ink_soft)
        val small = (height * .07f).coerceIn(sp(13f), sp(20f))
        val top = fit(heading, head, room, height * .3f, 2, sp(12f)..small, Layout.Alignment.ALIGN_CENTER)
        val under = if (line.isEmpty()) null
            else fit(line, below, room, height * .3f, 2, sp(12f)..small, Layout.Alignment.ALIGN_CENTER)
        val left = height - top.height - (under?.height ?: 0) - 12 * dp
        // A narrow value such as the time can be large; a sentence wraps first.
        val most = min(min(left, width * .28f), 120 * dp)
        val sizes = sp(14f)..max(most, sp(18f))
        val single = fit(value, big, room, left, 1, sizes, Layout.Alignment.ALIGN_CENTER)
        // A sentence that only fits tiny on one line takes two.
        val main = if (single.getEllipsisCount(0) == 0 && big.textSize >= sp(26f)) single
            else fit(value, big, room, left, 2, sizes, Layout.Alignment.ALIGN_CENTER)
        drawn = listOfNotNull(top, main, under)
        var y = (height - drawn.sumOf { it.height } - 6 * dp * (drawn.size - 1)) / 2
        for (part in drawn) {
            canvas.text(part, 0f, y)
            y += part.height + 6 * dp
        }
    }
}

/**
 * A piece that is used or read in place: the volume, the clock, the connection, the uptime and the state of the PC. It
 * is a raised part of the shell, and what is in it follows the size that it gets.
 */
@SuppressLint("ViewConstructor")
internal open class LiveTile(context: Context, private val side: Int = 16, private val ends: Int = 10) :
    ShardPanel(context) {
    init {
        orientation = VERTICAL
        gravity = Gravity.CENTER
        setPadding(dp(side), dp(ends), dp(side), dp(ends))
    }

    override fun lean(from: Float, to: Float) {
        super.lean(from, to)
        setPadding(dp(side) + abs(from).toInt(), dp(ends), dp(side) + abs(to).toInt(), dp(ends))
    }
}

/** Time, connection or uptime. */
@SuppressLint("ViewConstructor")
internal class ReadoutTile(context: Context, private val piece: LivePiece, label: CharSequence) : LiveTile(context) {
    val readout = Readout(context, label)

    init {
        addView(readout, LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.MATCH_PARENT))
    }

    fun show(status: LiveStatus) {
        when (piece) {
            LivePiece.CONNECTION -> readout.show(status.connection, role = status.color)
            LivePiece.UPTIME -> status.uptimeSeconds.let { s ->
                if (s == null) readout.show(context.getString(R.string.widget_offline), role = R.color.ink_soft)
                else readout.show(context.getString(R.string.widget_uptime_value,
                    s / 86400, s / 3600 % 24, s / 60 % 60, s % 60))
            }
            else -> Unit
        }
    }

    fun show(now: Long) {
        if (piece != LivePiece.CLOCK) return
        val time = Date(now)
        readout.show(DateFormat.getTimeFormat(context).format(time), DateFormat.getLongDateFormat(context).format(time))
    }
}

/** The volume of the PC. */
@SuppressLint("ViewConstructor")
internal class VolumeTile(context: Context, label: CharSequence) : LiveTile(context, side = 12, ends = 8) {
    val level = LevelView(context, null)

    init {
        level.bar.title = label.toString()
        addView(level, LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.WRAP_CONTENT))
    }

    override fun onMeasure(widthSpec: Int, heightSpec: Int) {
        if (MeasureSpec.getMode(heightSpec) == MeasureSpec.EXACTLY) {
            val inside = MeasureSpec.getSize(heightSpec) - paddingTop - paddingBottom
            level.bar.layoutParams.height = inside.coerceIn(dp(64), dp(232))
        }
        super.onMeasure(widthSpec, heightSpec)
    }
}

/**
 * Processor and memory in a small piece, all four gauges in a large one, and in two rows when it is taller than wide.
 */
@SuppressLint("ViewConstructor")
internal class PcTile(context: Context, private val label: CharSequence, private val onExplain: () -> Unit) :
    LiveTile(context, side = 12, ends = 6) {
    private var clusters = emptyList<PcCluster>()
    private var kind = ""
    private var state: PcState = PcState.Offline

    init {
        // Small until the piece is measured.
        build(0f, 0f)
    }

    fun show(next: PcState) {
        state = next
        clusters.forEach { it.update(next) }
    }

    override fun onMeasure(widthSpec: Int, heightSpec: Int) {
        val density = resources.displayMetrics.density
        val width = (MeasureSpec.getSize(widthSpec) - paddingLeft - paddingRight) / density
        val height = MeasureSpec.getSize(heightSpec) / density
        if (MeasureSpec.getMode(heightSpec) == MeasureSpec.EXACTLY) build(width, height)
        super.onMeasure(widthSpec, heightSpec)
    }

    private fun build(width: Float, height: Float) {
        val compact = width < 320 || height < 250
        val square = !compact && height > width * .85f && height >= 430
        // The gauges grow with the piece, as far as their words and the uptime leave room.
        val widest = when {
            compact -> min(min((width - 16) / 2, (height - 80) * 1.1f), 96f)
            square -> min(min((width - 16) / 2, (height - 230) / 1.75f), 210f)
            else -> min(min((width - 16) / 4, height - 150), 170f)
        }.coerceAtLeast(44f).toInt()
        val next = "$compact $square ${widest / 4}"
        if (next == kind) return
        kind = next
        removeAllViews()
        val groups = if (compact) listOf(listOf(PcMeter.CPU, PcMeter.MEMORY))
            else if (square) listOf(listOf(PcMeter.CPU, PcMeter.MEMORY), listOf(PcMeter.DISK, PcMeter.BATTERY))
            else listOf(PcMeter.entries)
        addView(Look.text(context, R.color.ink_soft, if (compact) 13f else 17f, facet = !compact).apply {
            text = label
            gravity = Gravity.CENTER
            importantForAccessibility = IMPORTANT_FOR_ACCESSIBILITY_NO
        }, LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.WRAP_CONTENT))
        clusters = groups.mapIndexed { index, meters ->
            PcCluster(context, meters, compact, widest, showLine = index == groups.lastIndex).also {
                it.onExplain = onExplain
                addView(it, LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.WRAP_CONTENT).apply {
                    topMargin = dp(if (compact) 2 else 10)
                })
                it.update(state)
            }
        }
    }
}
