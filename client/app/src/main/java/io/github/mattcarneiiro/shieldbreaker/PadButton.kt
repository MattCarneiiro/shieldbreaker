package io.github.mattcarneiiro.shieldbreaker

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.graphics.Typeface
import android.util.AttributeSet
import android.util.TypedValue
import android.view.View
import android.widget.Button
import kotlin.math.min

internal enum class Pad(val actionId: String, val viewId: Int, val label: Int, val color: Int) {
    TRIANGLE("local.triangle", R.id.triangle, R.string.triangle, 0xFFC2FA70.toInt()),
    CIRCLE("local.circle", R.id.circle, R.string.circle, 0xFF71D6FF.toInt()),
    SQUARE("local.square", R.id.square, R.string.square, 0xFFB29BFF.toInt()),
    CROSS("local.cross", R.id.cross, R.string.cross, 0xFFFFA57E.toInt())
}

class PadButton(context: Context, attrs: AttributeSet) : View(context, attrs) {
    private var palette = DeckTheme.ORIGINAL

    internal fun applyTheme(theme: DeckTheme) {
        palette = theme
        invalidate()
    }
    private lateinit var pad: Pad
    private val dp = resources.displayMetrics.density
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
    }
    private val path = Path()
    private val caption = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL)
    }
    private val textSize = TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_SP, 16f, resources.displayMetrics)
    private var label = ""
    private var tally = ""
    private var displayedCount = -1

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
        // Some system locales select the singular fallback for zero.
        tally = if (count == 0) context.getString(R.string.pad_zero)
            else resources.getQuantityString(R.plurals.pad_taps, count, count)
        contentDescription = context.getString(R.string.pad_count, label, tally)
        invalidate()
    }

    // Touch, keyboard and accessibility all use Android's click recognition.
    override fun performClick(): Boolean = isEnabled && isClickable && super.performClick()

    override fun getAccessibilityClassName(): CharSequence = Button::class.java.name

    override fun drawableStateChanged() {
        super.drawableStateChanged()
        invalidate()
    }

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        if (!::pad.isInitialized) return
        val tone = pad.color
        val inset = 2 * dp
        val radius = 20 * dp
        val w = width.toFloat()
        val h = height.toFloat()

        paint.style = Paint.Style.FILL
        paint.color = palette.color(context, R.color.deck_surface)
        canvas.drawRoundRect(inset, inset, w - inset, h - inset, radius, radius, paint)
        paint.color = tone
        paint.alpha = when {
            isPressed -> 90
            isActivated -> 38
            else -> 8
        }
        canvas.drawRoundRect(inset, inset, w - inset, h - inset, radius, radius, paint)

        paint.style = Paint.Style.STROKE
        paint.color = when {
            isFocused -> Color.WHITE
            isPressed || isActivated -> tone
            palette == DeckTheme.HIGH_CONTRAST -> palette.color(context, R.color.divider)
            else -> 0xFF373E4C.toInt()
        }
        paint.strokeWidth = if (isFocused || isActivated) 2 * dp else dp
        canvas.drawRoundRect(inset, inset, w - inset, h - inset, radius, radius, paint)

        paint.color = tone
        val size = min(w, h) * if (isPressed) 0.125f else 0.15f
        paint.strokeWidth = size * 0.2f
        canvas.save()
        canvas.translate(w / 2, h * 0.43f)
        when (pad) {
            Pad.TRIANGLE -> {
                path.rewind()
                path.moveTo(0f, -size)
                path.lineTo(size, size * 0.8f)
                path.lineTo(-size, size * 0.8f)
                path.close()
                canvas.drawPath(path, paint)
            }
            Pad.CIRCLE -> canvas.drawCircle(0f, 0f, size, paint)
            Pad.SQUARE -> canvas.drawRoundRect(-size, -size, size, size, size / 5, size / 5, paint)
            Pad.CROSS -> {
                canvas.drawLine(-size, -size, size, size, paint)
                canvas.drawLine(size, -size, -size, size, paint)
            }
        }
        canvas.restore()

        drawCaption(canvas, w, h, tone)
        if (isActivated) {
            val x = w - 25 * dp
            val y = 25 * dp
            paint.style = Paint.Style.FILL
            canvas.drawCircle(x, y, 10 * dp, paint)
            paint.style = Paint.Style.STROKE
            paint.strokeWidth = 2 * dp
            paint.color = 0xFF10151B.toInt()
            canvas.drawLine(x - 4 * dp, y, x - dp, y + 3 * dp, paint)
            canvas.drawLine(x - dp, y + 3 * dp, x + 4 * dp, y - 3 * dp, paint)
        }
    }

    private fun drawCaption(canvas: Canvas, w: Float, h: Float, tone: Int) {
        val margin = min(18 * dp, w * 0.08f)
        caption.textSize = min(textSize, h * 0.12f)
        val needed = caption.measureText(label) + caption.measureText(tally)
        val available = w - 2 * margin - 12 * dp
        if (available <= 0) return
        if (needed > available) caption.textSize *= available / needed
        val baseline = h - margin - caption.descent()
        caption.textAlign = Paint.Align.LEFT
        caption.color = palette.color(context, R.color.primary)
        canvas.drawText(label, margin, baseline, caption)
        caption.textAlign = Paint.Align.RIGHT
        caption.color = if (isActivated) tone else palette.color(context, R.color.secondary)
        canvas.drawText(tally, w - margin, baseline, caption)
    }
}
