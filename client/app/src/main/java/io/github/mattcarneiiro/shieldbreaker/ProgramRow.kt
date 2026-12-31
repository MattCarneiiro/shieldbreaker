package io.github.mattcarneiiro.shieldbreaker

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.text.Layout
import android.text.StaticLayout
import android.text.TextPaint
import android.text.TextUtils
import android.util.TypedValue
import android.view.View
import android.view.accessibility.AccessibilityNodeInfo

/** How a program stands: it can be opened, or why not. */
internal enum class ProgramState {
    OPENS,
    /** A pinned program that the list of the PC no longer has. */
    GONE,
    /** Nothing is known of the PC now: no connection, or its list is not there yet. */
    AWAY,
    BLOCKED
}

internal data class ProgramEntry(val program: PcProgram, val pinned: Boolean, val state: ProgramState)

/**
 * One program: a shard with its first letter, its name and a mark when it is pinned. It is a piece of the app, so it
 * lights under the finger and shows what the PC says, but it is drawn here so that a list can reuse it. Binding it
 * never asks for a new layout, or a fast scroll would draw its glass again.
 */
@SuppressLint("ViewConstructor")
internal class ProgramRow(context: Context, private val onPin: (ProgramEntry) -> Unit) : ShardButton(context) {
    var entry: ProgramEntry? = null
        private set

    private val dp = resources.displayMetrics.density
    private val fill = Paint(Paint.ANTI_ALIAS_FLAG)
    private val letter = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        typeface = Type.facet(context)
        textAlign = Paint.Align.CENTER
        textSize = 21 * dp
    }
    private val name = TextPaint(Paint.ANTI_ALIAS_FLAG).apply {
        typeface = Type.facet(context)
        textSize = TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_SP, 15.5f, resources.displayMetrics)
    }
    private val tile = Shard.of(floatArrayOf(0f, 0f, 30 * dp, 0f, 40 * dp, 10 * dp, 40 * dp, 40 * dp,
        7 * dp, 40 * dp, 0f, 33 * dp), 3 * dp)
    private val facet = Shard.of(floatArrayOf(31 * dp, 0f, 40 * dp, 9 * dp, 29 * dp, 11 * dp), dp)
    private val pin = context.getDrawable(R.drawable.glyph_pin)!!.mutate()
    private val lock = context.getDrawable(R.drawable.glyph_lock)!!.mutate()
    private var title: StaticLayout? = null

    init {
        form = Form.KEY
        glass.energy = .3f
        setOnLongClickListener {
            entry?.let(onPin)
            true
        }
        accessibilityDelegate = object : View.AccessibilityDelegate() {
            override fun onInitializeAccessibilityNodeInfo(host: View, info: AccessibilityNodeInfo) {
                super.onInitializeAccessibilityNodeInfo(host, info)
                val pinned = entry?.pinned ?: return
                info.addAction(AccessibilityNodeInfo.AccessibilityAction(R.id.programs_pin_action,
                    context.getString(if (pinned) R.string.programs_unpin else R.string.programs_pin)))
            }

            override fun performAccessibilityAction(host: View, action: Int, args: android.os.Bundle?): Boolean {
                if (action != R.id.programs_pin_action) return super.performAccessibilityAction(host, action, args)
                entry?.let(onPin)
                return true
            }
        }
    }

    fun bind(next: ProgramEntry) {
        // Light that ran for another program must not stay on this one.
        if (entry?.program?.id != next.program.id) waiting(false)
        if (entry?.program?.name != next.program.name) title = null
        entry = next
        blocked = next.state != ProgramState.OPENS
        contentDescription = context.getString(when (next.state) {
            ProgramState.GONE -> R.string.programs_gone_state
            ProgramState.BLOCKED -> R.string.button_blocked
            else -> if (next.pinned) R.string.programs_pinned_state else R.string.programs_state
        }, next.program.name)
        invalidate()
    }

    override fun onMeasure(widthSpec: Int, heightSpec: Int) {
        val height = if (MeasureSpec.getMode(heightSpec) == MeasureSpec.EXACTLY) MeasureSpec.getSize(heightSpec)
            else (HEIGHT * dp).toInt()
        setMeasuredDimension(MeasureSpec.getSize(widthSpec), height)
    }

    @SuppressLint("MissingSuperCall")
    override fun onDraw(canvas: Canvas) {
        glass.draw(canvas)
        val shown = entry ?: return
        val off = shown.state != ProgramState.OPENS
        val top = (height - 40 * dp) / 2
        // The piece leans, so everything starts after its side at the middle.
        val left = (glass.shard?.span(height / 2f)?.first ?: 0f) + 13 * dp
        initial(canvas, shown.program.name, left, top, off)

        val start = left + 51 * dp
        val room = (width - start - MARK * dp).toInt().coerceAtLeast(1)
        name.color = context.role(if (off) R.color.ink_faint else R.color.ink)
        val text = title?.takeIf { it.width == room } ?: StaticLayout.Builder
            .obtain(shown.program.name, 0, shown.program.name.length, name, room)
            .setAlignment(Layout.Alignment.ALIGN_NORMAL).setMaxLines(2)
            .setEllipsize(TextUtils.TruncateAt.END).setEllipsizedWidth(room).setIncludePad(false).build()
            .also { title = it }
        canvas.save()
        canvas.translate(start, (height - text.height) / 2f)
        text.draw(canvas)
        canvas.restore()

        val mark = if (shown.state == ProgramState.BLOCKED) lock else if (shown.pinned) pin else null
        if (mark != null) {
            mark.setTint(context.role(if (off) R.color.ink_faint else R.color.core))
            val x = (width - (MARK - 4) * dp).toInt()
            val y = (height / 2f - 8 * dp).toInt()
            mark.setBounds(x, y, x + (16 * dp).toInt(), y + (16 * dp).toInt())
            mark.draw(canvas)
        }
        if (isFocused) glass.drawFocus(canvas)
    }

    /** The first letter in the title font, on a small shard of the same break as the mark of the app. */
    private fun initial(canvas: Canvas, text: String, left: Float, top: Float, off: Boolean) {
        val first = text.codePoints().toArray().firstOrNull(Character::isLetterOrDigit) ?: text.codePointAt(0)
        val sign = String(Character.toChars(Character.toUpperCase(first)))
        // One of the three lights of the app for each letter, so that neighbours are easy to tell apart.
        val light = context.role(if (off) R.color.ink_faint else LIGHTS[Math.floorMod(first, LIGHTS.size)])
        canvas.save()
        canvas.translate(left, top)
        val plain = DeckTheme.current == DeckTheme.HIGH_CONTRAST
        fill.style = Paint.Style.FILL
        fill.color = context.role(if (plain) R.color.canvas else R.color.shell_high)
        canvas.drawPath(tile.path, fill)
        fill.color = fade(light, if (off) .5f else .9f)
        canvas.drawPath(facet.path, fill)
        fill.style = Paint.Style.STROKE
        fill.strokeWidth = 1.5f * dp
        fill.color = if (plain) context.role(R.color.edge) else fade(light, .45f)
        canvas.drawPath(tile.path, fill)
        letter.color = light
        canvas.drawText(sign, 20 * dp, 20 * dp - (letter.ascent() + letter.descent()) / 2, letter)
        canvas.restore()
    }

    private companion object {
        const val HEIGHT = 64
        /** The room at the end for the pin or the lock. */
        const val MARK = 36
        val LIGHTS = intArrayOf(R.color.light, R.color.core, R.color.depth)
    }
}
