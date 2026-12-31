package io.github.mattcarneiiro.shieldbreaker

import android.animation.Animator
import android.animation.AnimatorListenerAdapter
import android.animation.ValueAnimator
import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Canvas
import android.graphics.Typeface
import android.graphics.drawable.Drawable
import android.text.Layout
import android.text.StaticLayout
import android.text.TextPaint
import android.text.TextUtils
import android.util.AttributeSet
import android.util.TypedValue
import android.view.HapticFeedbackConstants
import android.view.MotionEvent
import android.view.View
import android.view.accessibility.AccessibilityNodeInfo
import android.widget.Button
import kotlin.math.max
import kotlin.math.min

/** The faceted title font. It is loaded here because a font in the theme breaks button inflation on Android 7. */
internal object Type {
    private var facet: Typeface? = null

    fun facet(context: Context): Typeface =
        facet ?: Typeface.createFromAsset(context.applicationContext.assets, "ShieldBreakerFacet.ttf").also { facet = it }
}

/** A title in the faceted font. */
class FacetText @JvmOverloads constructor(context: Context, attrs: AttributeSet? = null) :
    android.widget.TextView(context, attrs) {
    init {
        typeface = Type.facet(context)
        if (attrs == null) setTextSize(TypedValue.COMPLEX_UNIT_SP, 18f)
    }
}

/**
 * Every control of the app. The light starts under the finger in the same frame, before the tap is complete and long
 * before the PC answers. What the PC says later is shown on the same piece.
 */
open class ShardButton @JvmOverloads constructor(context: Context, attrs: AttributeSet? = null) :
    Button(context, attrs, 0) {

    internal enum class Form { TILE, KEY, PIECE, CHIP, ICON, FREE }
    internal enum class Mark(val glyph: Int) { NONE(0), LOCK(R.drawable.glyph_lock), CHECK(R.drawable.glyph_check), PLUS(R.drawable.glyph_plus), EDIT(R.drawable.glyph_edit) }

    private val dp = resources.displayMetrics.density
    internal val glass = Glass(context)
    private val ink = TextPaint(TextPaint.ANTI_ALIAS_FLAG)
    private val small = TextPaint(TextPaint.ANTI_ALIAS_FLAG)
    private val line = android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG)
    private var glyph: Drawable? = null
    private var markGlyph: Drawable? = null
    private var title: StaticLayout? = null
    private var note: StaticLayout? = null
    private var orbit: ValueAnimator? = null
    private var sweep: ValueAnimator? = null
    private var flash: ValueAnimator? = null
    private val dim = Runnable { applyLook(true) }
    private var ready = false
    /** The name of a key needs the place of the icon. */
    private var bare = false

    /** Where the light comes from, in pixels. Null means above the middle. */
    internal var strike: FloatArray? = null

    /** Set by the container. Null means a plain slanted chip or a straight piece. */
    internal var shard: ((Float, Float) -> Shard)? = null
        set(value) {
            field = value
            reshape(width, height)
        }

    internal var form = Form.TILE
        set(value) {
            field = value
            rebuild()
        }

    internal var tone = Tone.LIVE
        set(value) {
            field = value
            applyLook(false)
        }

    /** The middle of the content of a free piece, as parts of its width and height. */
    internal var anchorX = .5f
    internal var anchorY = .5f
    internal var glyphSize = 27f

    internal var icon = 0
        set(value) {
            if (field == value) return
            field = value
            glyph = if (value == 0) null else context.getDrawable(value)!!.mutate()
            rebuild()
        }

    internal var detail: CharSequence? = null
        set(value) {
            if (field?.toString() == value?.toString()) return
            field = value
            rebuild()
        }

    internal var mark = Mark.NONE
        set(value) {
            if (field == value) return
            field = value
            markGlyph = if (value == Mark.NONE) null else context.getDrawable(value.glyph)!!.mutate()
            invalidate()
        }

    /** The PC refuses it. It stays touchable, because the tap explains how to allow it. */
    internal var blocked = false
        set(value) {
            if (field == value) return
            field = value
            applyLook(true)
        }

    /** Says why a control that is off does nothing. */
    internal var onRefused: (() -> Unit)? = null

    /** The selected one of several. */
    internal var chosen = false
        set(value) {
            field = value
            isSelected = value
            invalidate()
        }

    init {
        isClickable = true
        isFocusable = true
        background = null
        minWidth = 0
        minHeight = 0
        ink.typeface = Type.facet(context)
        glass.invalidate = ::invalidate
        attrs?.getAttributeIntValue(APP, "form", 0)?.let { form = Form.entries[it] }
        attrs?.getAttributeResourceValue(ANDROID, "drawableStart", 0)?.let { if (it != 0) icon = it }
        // Only the drawing below uses the icon.
        setCompoundDrawablesRelative(null, null, null, null)
        ready = true
        applyLook(false)
    }

    private fun sp(value: Float) = TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_SP, value, resources.displayMetrics)

    internal fun applyTheme() {
        glass.redraw()
        invalidate()
    }

    private fun applyLook(animate: Boolean) {
        if (!ready) return
        val solid = blocked || !isEnabled
        glass.look(if (solid) Material.SHELL else Material.GLASS, tone, animate && isLaidOut)
        invalidate()
    }

    override fun setEnabled(enabled: Boolean) {
        if (enabled == isEnabled) return super.setEnabled(enabled)
        super.setEnabled(enabled)
        if (!ready) return
        removeCallbacks(dim)
        // A wait for a quick answer must not make the whole deck flicker.
        if (enabled || !isShown) applyLook(true) else postDelayed(dim, DIM_MILLIS)
    }

    // Layout -----------------------------------------------------------------------------------------------------

    private fun rebuild() {
        title = null
        note = null
        requestLayout()
        invalidate()
    }

    override fun onTextChanged(text: CharSequence?, start: Int, before: Int, after: Int) {
        super.onTextChanged(text, start, before, after)
        if (ready) rebuild()
    }

    private fun textSize(): Float = sp(when (form) {
        Form.TILE -> 16.5f
        Form.KEY -> 15.5f
        Form.PIECE -> 14.5f
        Form.CHIP, Form.ICON -> 15f
        Form.FREE -> 15f
    })

    /** A short word stays on one line in a small key. */
    private fun tight(width: Int) = width < 140 * dp

    private fun room(width: Int): Int = when (form) {
        Form.TILE -> width - (34 * dp).toInt() - slack
        Form.KEY -> {
            val used = if (glyph == null || bare) (32 * dp).toInt() + slack else if (tight(width)) (52 * dp).toInt() else (62 * dp).toInt() + slack
            width - used - if (mark == Mark.NONE) 0 else (20 * dp).toInt()
        }
        Form.PIECE -> width - (16 * dp).toInt() - slack
        Form.CHIP -> width - ((if (glyph == null) 24 else 52) * dp).toInt()
        Form.ICON, Form.FREE -> min(width, (150 * dp).toInt())
    }.coerceAtLeast(1)

    /** The part of the width that a slanted side takes. */
    private val slack get() = shard?.let { (8 * dp).toInt() } ?: 0

    private fun lines(width: Int) {
        val centred = form != Form.TILE && form != Form.KEY
        ink.textSize = textSize()
        small.textSize = sp(13f)
        bare = false
        var room = room(width)
        // A word never breaks in a key. One that is too long, as some are in Portuguese, takes the icon's place
        // and then the side margin.
        if (form == Form.KEY && text.isNotEmpty()) {
            val word = text.split(' ').maxOf { ink.measureText(it) }
            if (word > room) {
                bare = true
                room = room(width)
                if (word > room) room = (width - ((if (tight(width)) 24 else 32) * dp).toInt()).coerceAtLeast(1)
            }
        }
        if (title?.width == room) return
        title = layout(text, ink, room, if (form == Form.CHIP) 1 else 2, centred)
        note = detail?.takeIf { it.isNotEmpty() }?.let { layout(it, small, room, if (form == Form.KEY) 2 else 1, centred) }
    }

    private fun layout(text: CharSequence, paint: TextPaint, room: Int, lines: Int, centred: Boolean) =
        StaticLayout.Builder.obtain(text, 0, text.length, paint, room)
            .setAlignment(if (centred) Layout.Alignment.ALIGN_CENTER else Layout.Alignment.ALIGN_NORMAL)
            .setMaxLines(lines).setEllipsize(TextUtils.TruncateAt.END).setEllipsizedWidth(room)
            .setIncludePad(false).build()

    override fun onMeasure(widthSpec: Int, heightSpec: Int) {
        ink.textSize = textSize()
        val wish = when (form) {
            Form.CHIP -> ink.measureText(text.toString()) + (if (glyph == null) 36 else 64) * dp
            Form.ICON -> 48 * dp
            else -> 150 * dp
        }
        val width = when (MeasureSpec.getMode(widthSpec)) {
            MeasureSpec.EXACTLY -> MeasureSpec.getSize(widthSpec)
            MeasureSpec.AT_MOST -> min(wish.toInt(), MeasureSpec.getSize(widthSpec))
            else -> wish.toInt()
        }.coerceAtLeast((48 * dp).toInt())
        lines(width)
        val text = (title?.height ?: 0) + (note?.height?.plus((2 * dp).toInt()) ?: 0)
        val needed = when (form) {
            Form.TILE -> max(92 * dp, (18 + 27 + 8 + 16) * dp + text)
            Form.KEY -> max(60 * dp, text + 24 * dp)
            Form.PIECE -> max(90 * dp, (12 + 30 + 6 + 14) * dp + text)
            Form.CHIP -> max(48 * dp, text + 24 * dp)
            Form.ICON, Form.FREE -> 48 * dp
        }.toInt()
        val height = when (MeasureSpec.getMode(heightSpec)) {
            MeasureSpec.EXACTLY -> MeasureSpec.getSize(heightSpec)
            MeasureSpec.AT_MOST -> min(needed, MeasureSpec.getSize(heightSpec))
            else -> needed
        }
        setMeasuredDimension(width, height)
    }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        super.onSizeChanged(w, h, oldw, oldh)
        reshape(w, h)
    }

    internal fun reshape(w: Int, h: Int) {
        if (w <= 0 || h <= 0) return
        val piece = shard?.invoke(w.toFloat(), h.toFloat()) ?: if (form == Form.CHIP || form == Form.ICON) {
            // A chip is a little lower than its touch area.
            val slim = h - 4 * dp
            val slant = slim * .17f
            Shard.of(floatArrayOf(slant, 2 * dp, w.toFloat(), 2 * dp, w - slant, h - 2 * dp, 0f, h - 2 * dp), 9 * dp)
        } else Shard.slanted(w.toFloat(), h.toFloat(), 0f, 0f, 5 * dp)
        val at = strike
        glass.shape(piece, at?.get(0) ?: (w / 2f), at?.get(1) ?: (-3f * h))
    }

    // Drawing ----------------------------------------------------------------------------------------------------

    @SuppressLint("MissingSuperCall")
    override fun onDraw(canvas: Canvas) {
        glass.draw(canvas)
        lines(width)
        val theme = DeckTheme.current
        if (chosen && form == Form.CHIP) underline(canvas)
        val off = !isEnabled || blocked
        val color = theme.color(context, if (off) R.color.ink_faint else R.color.ink)
        ink.color = if (tone == Tone.HEAT && !off) theme.color(context, R.color.heat) else theme.color(context, if (off) R.color.ink_soft else R.color.ink)
        small.color = theme.color(context, if (off) R.color.ink_faint else R.color.ink_soft)
        val iconColor = if (chosen && !off) theme.color(context, R.color.core) else color
        val title = title ?: return
        val noteHeight = note?.let { it.height + 2 * dp } ?: 0f
        val middle = glass.shard?.span(height / 2f)?.first ?: 0f
        when (form) {
            Form.TILE -> {
                val top = height - 15 * dp - title.height - noteHeight
                // One edge for the whole text, clear of the leaning side.
                val start = max(edge(16 * dp), edge(height - 15 * dp)) + 15 * dp
                icon(canvas, start, 16 * dp, 27f, iconColor)
                text(canvas, title, start, top)
                note?.let { text(canvas, it, start, top + title.height + 2 * dp) }
                corner(canvas, iconColor)
            }
            Form.KEY -> {
                // Without a name to draw, the icon is all there is.
                val start = if (text.isEmpty()) (width - 24 * dp) / 2 else middle + (if (tight(width)) 13 else 18) * dp
                if (!bare) icon(canvas, start, height / 2f - 12 * dp, 24f, iconColor)
                val left = if (glyph == null || bare) start else start + (if (tight(width)) 31 else 34) * dp
                val top = (height - title.height - noteHeight) / 2
                text(canvas, title, left, top)
                note?.let { text(canvas, it, left, top + title.height + 2 * dp) }
                corner(canvas, iconColor)
            }
            Form.PIECE -> {
                val block = 30 * dp + 7 * dp + title.height + noteHeight
                val top = (height - block) / 2
                icon(canvas, width / 2f - 15 * dp, top, 30f, iconColor)
                text(canvas, title, (width - title.width) / 2f, top + 37 * dp)
                note?.let { text(canvas, it, (width - it.width) / 2f, top + 37 * dp + title.height + 2 * dp) }
                corner(canvas, iconColor)
            }
            Form.CHIP -> {
                val wide = title.getLineWidth(0)
                val all = wide + if (glyph == null) 0f else 28 * dp
                val left = (width - all) / 2
                icon(canvas, left, height / 2f - 10 * dp, 20f, iconColor)
                text(canvas, title, left + all - wide - (title.width - wide) / 2, (height - title.height) / 2f)
            }
            Form.ICON -> icon(canvas, (width - 23 * dp) / 2, (height - 23 * dp) / 2, 23f, iconColor)
            Form.FREE -> {
                val x = width * anchorX
                val below = if (text.isEmpty()) 0f else 8 * dp + title.height
                val top = height * anchorY - (glyphSize * dp + below) / 2
                icon(canvas, x - glyphSize * dp / 2, top, glyphSize, iconColor)
                text(canvas, title, x - title.width / 2f, top + (glyphSize + 8) * dp)
            }
        }
        if (isFocused) glass.drawFocus(canvas)
    }

    /** The same line as under the current place in the dock, so that brightness is not the only sign. */
    private fun underline(canvas: Canvas) {
        val y = height - 6.5f * dp
        line.color = DeckTheme.current.color(context, R.color.light)
        canvas.drawRect(edge(y) + 12 * dp, y, (glass.shard?.span(y)?.second ?: width.toFloat()) - 12 * dp, y + 2.5f * dp, line)
    }

    private fun edge(y: Float) = glass.shard?.span(y)?.first ?: 0f

    private fun text(canvas: Canvas, layout: StaticLayout, x: Float, y: Float) {
        canvas.save()
        canvas.translate(x, y)
        layout.draw(canvas)
        canvas.restore()
    }

    private fun icon(canvas: Canvas, x: Float, y: Float, size: Float, color: Int, what: Drawable? = glyph) {
        what ?: return
        what.setTint(color)
        what.setBounds(x.toInt(), y.toInt(), (x + size * dp).toInt(), (y + size * dp).toInt())
        what.draw(canvas)
    }

    private fun corner(canvas: Canvas, color: Int) {
        if (mark == Mark.NONE) return
        val core = DeckTheme.current.color(context, R.color.core)
        val y = if (form == Form.KEY) height / 2f - 8 * dp else 14 * dp
        val right = (glass.shard?.span(y + 8 * dp)?.second ?: width.toFloat()) - 29 * dp
        icon(canvas, right, y, 16f, if (mark == Mark.CHECK) core else color, markGlyph)
    }

    // Touch ------------------------------------------------------------------------------------------------------

    @SuppressLint("ClickableViewAccessibility")
    override fun onTouchEvent(event: MotionEvent): Boolean {
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                // Neighbours share a slanted side, so a finger outside this piece belongs to the other one.
                if (glass.shard?.contains(event.x, event.y) == false) return false
                // A tap that can't work is felt too, and the release tells why.
                if (isEnabled || onRefused != null) hold(event.x, event.y)
            }
            MotionEvent.ACTION_MOVE -> if (glass.held && glass.shard?.box?.contains(event.x, event.y) == false) release()
            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                val refused = glass.held && !isEnabled && event.actionMasked == MotionEvent.ACTION_UP
                release()
                if (refused) onRefused?.invoke()
            }
        }
        return super.onTouchEvent(event)
    }

    private fun hold(x: Float, y: Float) {
        performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY)
        glass.hold(x, y)
        animate().scaleX(PRESSED).scaleY(PRESSED).setDuration(PRESS_MILLIS).setInterpolator(Motion.out).start()
    }

    private fun release() {
        if (!glass.held) return
        glass.release()
        animate().scaleX(1f).scaleY(1f).setDuration(SPRING_MILLIS).setInterpolator(Motion.spring).start()
    }

    override fun performClick(): Boolean {
        if (!isEnabled || !isClickable) return false
        glass.tap()
        return super.performClick()
    }

    // What the PC says -------------------------------------------------------------------------------------------

    /** Light runs around the edge until the answer. */
    internal fun waiting(on: Boolean) {
        if (on == (orbit != null)) return
        orbit?.cancel()
        orbit = null
        glass.orbitAt = -1f
        invalidate()
        if (!on || !isShown) return
        orbit = ValueAnimator.ofFloat(0f, 1f).apply {
            duration = 900
            startDelay = 90
            repeatCount = MAX_TURNS
            interpolator = Motion.linear
            addUpdateListener {
                glass.orbitAt = it.animatedValue as Float
                invalidate()
            }
            start()
        }
    }

    internal fun succeeded() {
        waiting(false)
        sweep?.cancel()
        sweep = Motion.run(420) {
            glass.sweepAt = it
            invalidate()
        }.also { it.addListener(End { glass.sweepAt = -1f }) }
    }

    internal fun failed() {
        waiting(false)
        glass.flashColor = DeckTheme.current.color(context, R.color.heat)
        flash?.cancel()
        flash = Motion.run(700) {
            glass.flash = 1f - it
            translationX = kotlin.math.sin(it * 18f) * (1f - it) * 6 * dp
            invalidate()
        }.also { it.addListener(End { translationX = 0f }) }
    }

    private inner class End(private val then: () -> Unit) : AnimatorListenerAdapter() {
        override fun onAnimationEnd(animation: Animator) {
            then()
            invalidate()
        }
    }

    override fun onDetachedFromWindow() {
        super.onDetachedFromWindow()
        listOf(orbit, sweep, flash).forEach { it?.cancel() }
        orbit = null
        glass.rest()
        glass.orbitAt = -1f
        removeCallbacks(dim)
    }

    override fun onInitializeAccessibilityNodeInfo(info: AccessibilityNodeInfo) {
        super.onInitializeAccessibilityNodeInfo(info)
        if (contentDescription == null && !detail.isNullOrEmpty())
            info.text = context.getString(R.string.tile_accessibility, text, detail)
    }

    override fun getAccessibilityClassName(): CharSequence = Button::class.java.name

    private companion object {
        const val ANDROID = "http://schemas.android.com/apk/res/android"
        const val APP = "http://schemas.android.com/apk/res-auto"
        const val PRESSED = 0.965f
        const val PRESS_MILLIS = 90L
        const val SPRING_MILLIS = 420L
        const val DIM_MILLIS = 220L

        // An answer or a lost connection comes long before. The limit keeps a forgotten wait from drawing for ever.
        const val MAX_TURNS = 40
    }
}

internal fun View.dp(value: Int) = (value * resources.displayMetrics.density).toInt()
