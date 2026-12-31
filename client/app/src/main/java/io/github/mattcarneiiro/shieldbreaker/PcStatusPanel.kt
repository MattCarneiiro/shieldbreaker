package io.github.mattcarneiiro.shieldbreaker

import android.animation.ValueAnimator
import android.content.Context
import android.content.res.ColorStateList
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.Path
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.view.accessibility.AccessibilityNodeInfo
import android.widget.LinearLayout
import android.widget.TextView
import java.text.DecimalFormat
import kotlin.math.cos
import kotlin.math.min
import kotlin.math.roundToInt
import kotlin.math.sin

/** What one gauge shows. Above [HOT] percent a load says so in words and in the color of heat. */
internal enum class PcMeter(val label: Int, val short: Int, val hot: Int) {
    CPU(R.string.pc_cpu, R.string.pc_cpu_short, R.string.pc_busy),
    MEMORY(R.string.pc_memory, R.string.pc_memory_short, R.string.pc_memory_full),
    DISK(R.string.pc_disk, R.string.pc_disk, R.string.pc_disk_full),
    BATTERY(R.string.pc_battery, R.string.pc_battery, 0);

    fun percent(load: PcLoad): Int? = when (this) {
        CPU -> load.cpu
        MEMORY -> part(load.memoryUsed, load.memoryTotal)
        DISK -> part(load.diskTotal - load.diskFree, load.diskTotal)
        BATTERY -> load.battery
    }

    /** A full battery is good news. */
    fun isHot(percent: Int?) = this != BATTERY && percent != null && percent > HOT

    fun detail(context: Context, load: PcLoad): String = when (this) {
        CPU -> ""
        MEMORY -> DecimalFormat("0.#").let {
            context.getString(R.string.pc_memory_detail, it.format(load.memoryUsed / 1024.0),
                it.format(load.memoryTotal / 1024.0))
        }
        DISK -> context.getString(R.string.pc_disk_detail, load.diskFree)
        BATTERY -> if (load.charging) context.getString(R.string.pc_charging) else ""
    }

    private fun part(used: Long, total: Long) = (used * 100.0 / total).roundToInt()

    companion object {
        const val HOT = 90
    }
}

/**
 * A fan of broken shards around a number. They light up to the value, which walks to each new one. A steady gauge
 * keeps its height when it gets less room than its widest, because the grid of the widgets measures it twice.
 */
internal class PcGauge(context: Context, private val widest: Int, private val steady: Boolean) : View(context) {
    private val dp = resources.displayMetrics.density
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val words = Paint(Paint.ANTI_ALIAS_FLAG).apply { typeface = Type.facet(context) }
    private val lock = context.getDrawable(R.drawable.glyph_lock)!!.mutate()
    private var shards = emptyList<Path>()
    private var walk: ValueAnimator? = null

    /** What the fan shows now, on the way to [value]. */
    internal var shown = 0f
        private set

    var value: Int? = null
        set(next) {
            if (field == next) return
            field = next
            walk?.cancel()
            val from = shown
            val to = next?.toFloat() ?: 0f
            // With animations off the value is there at once.
            if (next == null || !isShown) shown = to
            else walk = Motion.run(WALK_MILLIS) {
                shown = from + (to - from) * it
                invalidate()
            }
            invalidate()
        }

    var tone = Tone.LIVE
        set(next) {
            if (field == next) return
            field = next
            invalidate()
        }

    var locked = false
        set(next) {
            if (field == next) return
            field = next
            invalidate()
        }

    override fun onMeasure(widthSpec: Int, heightSpec: Int) {
        val width = MeasureSpec.getSize(widthSpec)
        setMeasuredDimension(width, ((if (steady) widest * dp else diameter(width)) * HEIGHT).toInt())
    }

    private fun diameter(width: Int) = min(width.toFloat(), widest * dp)

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        val radius = diameter(w) / 2 - dp
        val middle = diameter(w) / 2
        val step = SWEEP / LENGTHS.size
        shards = LENGTHS.mapIndexed { i, length ->
            val from = START + i * step + GAP / 2
            val to = from + step - GAP
            fun x(r: Float, angle: Float) = w / 2f + r * cos(Math.toRadians(angle.toDouble())).toFloat()
            fun y(r: Float, angle: Float) = middle + r * sin(Math.toRadians(angle.toDouble())).toFloat()
            val inner = radius * INNER
            val outer = radius * length
            // The outer corners lean, as the cracks of the shell do.
            Shard.of(floatArrayOf(x(inner, from), y(inner, from), x(outer, from + LEAN), y(outer, from + LEAN),
                x(outer * .95f, to + LEAN), y(outer * .95f, to + LEAN), x(inner, to), y(inner, to)), 1.5f * dp).path
        }
    }

    override fun onDraw(canvas: Canvas) {
        // In a steady gauge with less room, the smaller fan stays in the middle of its height.
        canvas.translate(0f, (height - diameter(width) * HEIGHT) / 2)
        val contrast = DeckTheme.current == DeckTheme.HIGH_CONTRAST
        val color = context.role(tone.role)
        val lit = shown / 100 * shards.size
        for ((i, shard) in shards.withIndex()) {
            val amount = (lit - i).coerceIn(0f, 1f)
            paint.style = Paint.Style.FILL
            paint.color = context.role(R.color.canvas)
            canvas.drawPath(shard, paint)
            paint.style = Paint.Style.STROKE
            paint.strokeWidth = dp
            paint.color = context.role(R.color.edge)
            canvas.drawPath(shard, paint)
            if (value == null || amount == 0f) continue
            // The light is deepest at the start of the fan and brightest at the last whole shard.
            val body = when {
                contrast || tone != Tone.LIVE -> color
                amount == 1f && lit - i < 2 -> context.role(R.color.core)
                else -> blend(context.role(R.color.depth), color, i / (shards.size - 1f))
            }
            if (!contrast) {
                paint.strokeWidth = 3 * dp
                paint.color = fade(body, .3f * amount)
                canvas.drawPath(shard, paint)
            }
            paint.style = Paint.Style.FILL
            paint.color = fade(body, amount)
            canvas.drawPath(shard, paint)
        }
        middle(canvas)
    }

    private fun middle(canvas: Canvas) {
        val diameter = diameter(width)
        val x = width / 2f
        val y = diameter / 2
        if (locked) {
            val half = (diameter * .16f).toInt()
            lock.setBounds(x.toInt() - half, y.toInt() - half, x.toInt() + half, y.toInt() + half)
            lock.setTint(context.role(R.color.ink_soft))
            lock.draw(canvas)
            return
        }
        val number = if (value == null) "–" else shown.roundToInt().toString()
        val sign = if (value == null) "" else "%"
        val size = diameter * .27f
        words.textSize = size
        val wide = words.measureText(number)
        words.textSize = size * .55f
        val left = x - (wide + words.measureText(sign)) / 2
        words.color = context.role(if (value == null) R.color.ink_faint else R.color.ink_soft)
        val base = y + size * .36f
        canvas.drawText(sign, left + wide, base, words)
        words.textSize = size
        if (value != null) words.color = context.role(R.color.ink)
        canvas.drawText(number, left, base, words)
    }

    override fun onDetachedFromWindow() {
        super.onDetachedFromWindow()
        walk?.cancel()
        shown = value?.toFloat() ?: 0f
    }

    private companion object {
        const val WALK_MILLIS = 700L
        const val HEIGHT = .87f
        const val INNER = .68f
        const val START = 135f
        const val SWEEP = 270f
        const val GAP = 4f
        const val LEAN = 2.5f
        /** How far out each shard reaches, because a broken rim is never even. */
        val LENGTHS = floatArrayOf(.92f, .97f, .9f, 1f, .94f, .9f, .99f, .93f, 1f, .91f, .97f, .94f, 1f)
    }
}

/**
 * Gauges side by side with one line about them. A screen reader hears them as one sentence when it asks, and is not
 * told about each change. The panel shows all of them, the compact widget only processor and memory.
 */
internal class PcCluster(context: Context, meters: List<PcMeter>, private val compact: Boolean) : LinearLayout(context) {
    private class Cell(val box: LinearLayout, val gauge: PcGauge, val detail: TextView, val warning: TextView)

    private val cells: Map<PcMeter, Cell>
    internal val line = Look.text(context, R.color.ink_soft, if (compact) 13f else 14f)
    private val lock = context.getDrawable(R.drawable.glyph_lock)!!.mutate()
    private var spoken: CharSequence = ""
    private var state: PcState = PcState.Offline

    /** A tap on a cluster that shows no values asks why. */
    var onExplain: () -> Unit = {}

    init {
        orientation = VERTICAL
        isFocusable = true
        importantForAccessibility = IMPORTANT_FOR_ACCESSIBILITY_YES
        val row = LinearLayout(context).apply {
            orientation = HORIZONTAL
            isBaselineAligned = false
        }
        fun text(role: Int, size: Float, facet: Boolean = false) = Look.text(context, role, size, facet).apply {
            gravity = Gravity.CENTER_HORIZONTAL
        }
        // The full names would break in the middle on a narrow screen.
        val short = compact || context.resources.configuration.screenWidthDp < 480
        cells = meters.associateWith { meter ->
            val gauge = PcGauge(context, if (compact) 68 else 116, steady = compact).apply { tag = meter }
            val detail = text(R.color.ink_soft, 13f)
            val warning = text(R.color.heat, if (compact) 12f else 13f, facet = true)
            val box = LinearLayout(context).apply {
                orientation = VERTICAL
                setPadding(dp(2), 0, dp(2), 0)
                addView(gauge, LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.WRAP_CONTENT))
                addView(text(R.color.ink, if (compact) 12f else 14f, facet = true).apply {
                    setText(if (short) meter.short else meter.label)
                })
                if (!compact) addView(detail)
                addView(warning)
            }
            row.addView(box, LayoutParams(0, LayoutParams.WRAP_CONTENT, 1f))
            Cell(box, gauge, detail, warning)
        }
        for (child in listOf<View>(row, line)) {
            child.importantForAccessibility = IMPORTANT_FOR_ACCESSIBILITY_NO_HIDE_DESCENDANTS
        }
        addView(row, LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.WRAP_CONTENT))
        lock.setBounds(0, 0, dp(18), dp(18))
        line.gravity = Gravity.CENTER
        line.compoundDrawablePadding = dp(8)
        addView(line, LayoutParams(LayoutParams.WRAP_CONTENT, LayoutParams.WRAP_CONTENT).apply {
            gravity = Gravity.CENTER_HORIZONTAL
            topMargin = dp(if (compact) 2 else 10)
        })
        setOnClickListener { onExplain() }
        update(state)
    }

    fun update(next: PcState) {
        state = next
        val load = (next as? PcState.Known)?.load
        val values = cells.keys.associateWith { meter -> load?.let(meter::percent) }
        val anyHot = values.any { (meter, percent) -> meter.isHot(percent) }
        val sentences = mutableListOf<String>()
        for ((meter, cell) in cells) {
            val percent = values[meter]
            val hot = meter.isHot(percent)
            // Only a PC with a battery has its gauge.
            cell.box.visibility = if (meter == PcMeter.BATTERY && percent == null) GONE else VISIBLE
            cell.gauge.tone = if (hot) Tone.HEAT else Tone.LIVE
            cell.gauge.value = percent
            cell.gauge.locked = next == PcState.Blocked
            cell.detail.text = load?.let { meter.detail(context, it) }.orEmpty()
            cell.warning.text = if (!hot) "" else context.getString(if (compact) R.string.pc_high else meter.hot)
            // The place stays, so that the gauges don't move when a load goes up and down.
            cell.warning.visibility = if (compact && !anyHot) GONE else if (hot) VISIBLE else INVISIBLE
            if (percent != null) sentences += listOfNotNull(
                context.getString(R.string.pc_spoken, context.getString(meter.label), percent),
                cell.detail.text.toString().takeIf { it.isNotEmpty() && !compact },
                if (hot) context.getString(meter.hot) else null
            ).joinToString(", ")
        }
        val message = when (next) {
            PcState.Offline -> context.getString(R.string.pc_offline)
            PcState.Reading -> context.getString(R.string.pc_reading)
            PcState.Blocked -> context.getString(if (compact) R.string.pc_blocked else R.string.pc_blocked_allow)
            PcState.Failed -> context.getString(R.string.pc_failed)
            is PcState.Known -> if (compact) "" else uptime(next.load.uptime)
        }
        line.text = message
        line.visibility = if (message.isEmpty()) GONE else VISIBLE
        // The gauges of the widget hold the lock. Its line has no room for a second one.
        line.setCompoundDrawablesRelative(if (next == PcState.Blocked && !compact) lock else null, null, null, null)
        line.compoundDrawableTintList = ColorStateList.valueOf(context.role(R.color.ink_soft))
        if (message.isNotEmpty()) sentences += message
        spoken = sentences.joinToString(". ")
        isClickable = next == PcState.Blocked || next == PcState.Offline
    }

    private fun uptime(seconds: Long): String {
        val days = seconds / 86_400
        val hours = seconds / 3_600 % 24
        val minutes = seconds / 60 % 60
        return if (days > 0) context.getString(R.string.pc_up_days, days, hours)
        else context.getString(R.string.pc_up_hours, hours, minutes)
    }

    fun applyTheme() {
        update(state)
        for (cell in cells.values) cell.gauge.invalidate()
    }

    override fun onInitializeAccessibilityNodeInfo(info: AccessibilityNodeInfo) {
        super.onInitializeAccessibilityNodeInfo(info)
        info.contentDescription = if (compact) "${context.getString(R.string.widget_pcload)}, $spoken" else spoken
    }
}

/** The load of the PC at the end of Control. */
internal class PcStatusPanel(container: ViewGroup, onExplain: () -> Unit) {
    internal val cluster = PcCluster(container.context, PcMeter.entries, compact = false)

    init {
        val context = container.context
        cluster.onExplain = onExplain
        container.addView(section(context, R.string.pc_title))
        container.addView(ShardPanel(context).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(14), dp(16), dp(14), dp(14))
            addView(cluster, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT,
                LinearLayout.LayoutParams.WRAP_CONTENT))
        })
    }

    fun update(state: PcState) = cluster.update(state)

    fun applyTheme() = cluster.applyTheme()
}
