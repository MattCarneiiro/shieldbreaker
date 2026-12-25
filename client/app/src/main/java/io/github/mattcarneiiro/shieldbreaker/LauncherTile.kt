package io.github.mattcarneiiro.shieldbreaker

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.util.AttributeSet
import android.view.Gravity
import android.view.View
import android.widget.Button
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.TextView
import kotlin.math.roundToInt

/** One focus target per shortcut. Only its label and current availability are announced. */
class LauncherTile(context: Context, attrs: AttributeSet) : LinearLayout(context, attrs) {
    private val density = resources.displayMetrics.density
    private fun dp(value: Int) = (value * density).roundToInt()
    private val symbol = ImageView(context)
    private val corner = ImageView(context)
    private val title = TextView(context)
    private val detail = TextView(context)
    private val rings = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeWidth = density
    }
    private val surface = GradientDrawable().apply {
        cornerRadius = dp(20).toFloat()
        orientation = GradientDrawable.Orientation.TR_BL
    }
    private var accent = Color.WHITE

    init {
        orientation = VERTICAL
        setPadding(dp(20), dp(16), dp(20), dp(16))
        background = surface
        clipToOutline = true
        val icons = LinearLayout(context).apply {
            addView(symbol, LayoutParams(dp(40), dp(40)))
            addView(View(context), LayoutParams(0, 1, 1f))
            addView(corner, LayoutParams(dp(22), dp(22)).apply { gravity = Gravity.TOP })
        }
        addView(icons)
        addView(View(context), LayoutParams(LayoutParams.MATCH_PARENT, 0, 1f))
        title.typeface = Typeface.create("sans-serif", Typeface.BOLD)
        title.textSize = 21f
        detail.textSize = 15f
        addView(title)
        addView(detail)
        for (index in 0 until childCount) getChildAt(index).importantForAccessibility = IMPORTANT_FOR_ACCESSIBILITY_NO_HIDE_DESCENDANTS
    }

    override fun onFinishInflate() {
        super.onFinishInflate()
        when (id) {
            R.id.increment_pc -> bind(R.string.increment_pc, R.drawable.deck_plus, context.getColor(R.color.lime))
            R.id.reset_pc_counter -> bind(R.string.reset_pc_counter, R.drawable.deck_reset, 0xFFFFAC86.toInt())
            R.id.open_touch -> bind(R.string.title, R.drawable.deck_touch, 0xFF71D6FF.toInt())
            R.id.open_tools -> bind(R.string.tools_title, R.drawable.deck_tools, 0xFFBCA7FF.toInt())
        }
    }

    private fun bind(label: Int, icon: Int, color: Int) {
        title.setText(label)
        symbol.setImageResource(icon)
        accent = color
        refreshStyle()
    }

    internal fun describe(caption: String, locked: Boolean = false) {
        detail.text = caption
        contentDescription = context.getString(R.string.tile_accessibility, title.text, caption)
        val local = id == R.id.open_touch || id == R.id.open_tools
        corner.setImageResource(if (locked) R.drawable.deck_lock else if (local) R.drawable.deck_arrow else 0)
        refreshStyle()
    }

    private fun refreshStyle() {
        val bright = id == R.id.increment_pc && isEnabled
        val ink = if (bright) context.getColor(R.color.canvas) else accent
        val tint = Color.rgb(26 + Color.red(accent) / 9, 30 + Color.green(accent) / 9, 39 + Color.blue(accent) / 9)
        surface.colors = when {
            bright -> intArrayOf(0xFFDBFFA6.toInt(), accent)
            !isEnabled -> intArrayOf(0xFF222832.toInt(), 0xFF171C25.toInt())
            else -> intArrayOf(tint, 0xFF191E28.toInt())
        }
        surface.setStroke(dp(if (isFocused) 3 else 1), when {
            isFocused -> Color.WHITE
            isPressed -> ink
            else -> (ink and 0xFFFFFF) or 0x35000000
        })
        symbol.setColorFilter(ink)
        symbol.alpha = if (isEnabled) 1f else 0.55f
        corner.setColorFilter(if (isEnabled) ink else context.getColor(R.color.secondary))
        title.setTextColor(context.getColor(if (bright) R.color.canvas else if (isEnabled) R.color.primary else R.color.secondary))
        detail.setTextColor(if (bright) 0xFF314B17.toInt() else context.getColor(R.color.secondary))
        rings.color = (ink and 0xFFFFFF) or (if (isEnabled) 0x24000000 else 0x10000000)
        invalidate()
    }

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        val x = if (layoutDirection == LAYOUT_DIRECTION_RTL) 0f else width.toFloat()
        for (radius in 56..140 step 14) canvas.drawCircle(x, 0f, dp(radius).toFloat(), rings)
    }

    override fun drawableStateChanged() {
        super.drawableStateChanged()
        if (childCount == 0) return
        scaleX = if (isPressed) 0.97f else 1f
        scaleY = scaleX
        refreshStyle()
    }

    override fun getAccessibilityClassName(): CharSequence = Button::class.java.name
    override fun performClick(): Boolean = isEnabled && isClickable && super.performClick()
}
