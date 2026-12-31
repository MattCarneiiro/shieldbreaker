package io.github.mattcarneiiro.shieldbreaker

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.Path
import android.util.AttributeSet
import android.util.TypedValue
import android.view.MotionEvent
import android.view.View
import android.widget.Button
import kotlin.math.min

internal enum class Pad(val actionId: String, val viewId: Int, val label: Int) {
    TRIANGLE("local.triangle", R.id.triangle, R.string.triangle),
    CIRCLE("local.circle", R.id.circle, R.string.circle),
    SQUARE("local.square", R.id.square, R.string.square),
    CROSS("local.cross", R.id.cross, R.string.cross)
}

/** One of the four pieces of the touch test. A tested pad lets the light through. */
class PadButton(context: Context, attrs: AttributeSet) : View(context, attrs) {
    private lateinit var pad: Pad
    private val dp = resources.displayMetrics.density
    private val glass = Glass(context).apply {
        look(Material.SHELL, animate = false)
        energy = .9f
        invalidate = ::invalidate
    }
    private val shape = Path()
    private val sign = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeJoin = Paint.Join.MITER
        strokeCap = Paint.Cap.BUTT
    }
    private val caption = Paint(Paint.ANTI_ALIAS_FLAG).apply { typeface = Type.facet(context) }
    private val textSize = TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_SP, 16f, resources.displayMetrics)
    private var label = ""
    private var tally = ""
    private var displayedCount = -1

    internal fun applyTheme() = glass.redraw()

    internal fun bind(pad: Pad, onActivate: (Pad) -> Unit) {
        this.pad = pad
        label = context.getString(pad.label)
        displayedCount = -1
        setOnClickListener { onActivate(pad) }
    }

    internal fun showCount(count: Int) {
        if (count == displayedCount) return
        displayedCount = count
        isActivated = count > 0
        glass.look(if (count > 0) Material.GLASS else Material.SHELL, animate = isLaidOut)
        // Some system locales select the singular fallback for zero.
        tally = if (count == 0) context.getString(R.string.pad_zero)
            else resources.getQuantityString(R.plurals.pad_taps, count, count)
        contentDescription = context.getString(R.string.pad_count, label, tally)
        invalidate()
    }

    // Touch, keyboard and accessibility all use Android's click recognition.
    override fun performClick(): Boolean {
        if (!isEnabled || !isClickable) return false
        glass.tap()
        return super.performClick()
    }

    @SuppressLint("ClickableViewAccessibility")
    override fun onTouchEvent(event: MotionEvent): Boolean {
        if (event.actionMasked == MotionEvent.ACTION_DOWN && isEnabled) {
            glass.hold(event.x, event.y)
            animate().scaleX(.975f).scaleY(.975f).setDuration(90).setInterpolator(Motion.out).start()
        } else if (event.actionMasked == MotionEvent.ACTION_UP || event.actionMasked == MotionEvent.ACTION_CANCEL) {
            glass.release()
            animate().scaleX(1f).scaleY(1f).setDuration(420).setInterpolator(Motion.spring).start()
        }
        return super.onTouchEvent(event)
    }

    override fun getAccessibilityClassName(): CharSequence = Button::class.java.name

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        super.onSizeChanged(w, h, oldw, oldh)
        if (w == 0 || h == 0 || !::pad.isInitialized) return
        // The four meet in the middle, where the light is.
        val x = if (pad == Pad.TRIANGLE || pad == Pad.SQUARE) w.toFloat() else 0f
        val y = if (pad == Pad.TRIANGLE || pad == Pad.CIRCLE) h.toFloat() else 0f
        glass.shape(Shard.melted(floatArrayOf(0f, 0f, w.toFloat(), 0f, w.toFloat(), h.toFloat(), 0f, h.toFloat()),
            x, y, min(w, h) * .9f, 5 * dp, 64 * dp), x, y)
    }

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        if (!::pad.isInitialized) return
        glass.draw(canvas)
        val w = width.toFloat()
        val h = height.toFloat()
        val color = context.role(if (isActivated) R.color.core else R.color.ink_soft)
        val size = min(w, h) * .15f
        sign.color = color
        sign.strokeWidth = size * .24f
        shape.rewind()
        when (pad) {
            Pad.TRIANGLE -> polygon(0f, -size, size, size * .8f, -size, size * .8f)
            // The round one has facets too.
            Pad.CIRCLE -> polygon(-size * .42f, -size, size * .42f, -size, size, -size * .42f, size, size * .42f,
                size * .42f, size, -size * .42f, size, -size, size * .42f, -size, -size * .42f)
            Pad.SQUARE -> polygon(-size * .9f, -size * .9f, size * .9f, -size * .9f, size * .9f, size * .9f, -size * .9f, size * .9f)
            Pad.CROSS -> {
                shape.moveTo(-size, -size)
                shape.lineTo(size, size)
                shape.moveTo(size, -size)
                shape.lineTo(-size, size)
            }
        }
        canvas.save()
        canvas.translate(w / 2, h * .43f)
        canvas.drawPath(shape, sign)
        canvas.restore()
        drawCaption(canvas, w, h)
        if (isFocused) glass.drawFocus(canvas)
    }

    private fun polygon(vararg points: Float) {
        for (i in points.indices step 2) if (i == 0) shape.moveTo(points[0], points[1]) else shape.lineTo(points[i], points[i + 1])
        shape.close()
    }

    private fun drawCaption(canvas: Canvas, w: Float, h: Float) {
        val margin = min(20 * dp, w * 0.08f)
        caption.textSize = min(textSize, h * 0.12f)
        val needed = caption.measureText(label) + caption.measureText(tally)
        val available = w - 2 * margin - 12 * dp
        if (available <= 0) return
        if (needed > available) caption.textSize *= available / needed
        val baseline = h - margin - caption.descent()
        caption.textAlign = Paint.Align.LEFT
        caption.color = context.role(R.color.ink)
        canvas.drawText(label, margin, baseline, caption)
        caption.textAlign = Paint.Align.RIGHT
        caption.color = context.role(if (isActivated) R.color.core else R.color.ink_soft)
        canvas.drawText(tally, w - margin, baseline, caption)
    }
}
