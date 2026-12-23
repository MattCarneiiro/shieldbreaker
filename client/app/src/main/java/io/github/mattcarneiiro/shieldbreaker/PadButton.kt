package io.github.mattcarneiiro.shieldbreaker

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.util.AttributeSet
import android.view.View
import android.widget.Button
import kotlin.math.min

internal enum class Pad(val viewId: Int, val label: Int, val color: Int) {
    TRIANGLE(R.id.triangle, R.string.triangle, 0xFFC2FA70.toInt()),
    CIRCLE(R.id.circle, R.string.circle, 0xFF71D6FF.toInt()),
    SQUARE(R.id.square, R.string.square, 0xFFB29BFF.toInt()),
    CROSS(R.id.cross, R.string.cross, 0xFFFFA57E.toInt())
}

class PadButton(context: Context, attrs: AttributeSet) : View(context, attrs) {
    private lateinit var pad: Pad
    private val dp = resources.displayMetrics.density
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
    }
    private val path = Path()

    internal fun bind(pad: Pad) {
        this.pad = pad
        showTested(false)
    }

    internal fun showTested(tested: Boolean) {
        isActivated = tested
        val description = if (tested) R.string.pad_done else R.string.pad_ready
        contentDescription = context.getString(description, context.getString(pad.label))
    }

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
        paint.color = 0xFF191E28.toInt()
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
            else -> 0xFF373E4C.toInt()
        }
        paint.strokeWidth = if (isFocused || isActivated) 2 * dp else dp
        canvas.drawRoundRect(inset, inset, w - inset, h - inset, radius, radius, paint)

        paint.color = tone
        val size = min(w, h) * if (isPressed) 0.125f else 0.15f
        paint.strokeWidth = size * 0.2f
        canvas.save()
        canvas.translate(w / 2, h / 2)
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
}
