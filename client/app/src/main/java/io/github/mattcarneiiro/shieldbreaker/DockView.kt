package io.github.mattcarneiiro.shieldbreaker

import android.animation.ValueAnimator
import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.util.AttributeSet
import android.util.TypedValue
import android.view.HapticFeedbackConstants
import android.view.MotionEvent
import android.view.ViewGroup
import android.widget.Button

/** The places of the app, with Add in the middle. It lies below on a tall screen and at the side on a wide one. */
class DockView(context: Context, attrs: AttributeSet) : ViewGroup(context, attrs) {
    /** One place. It has no glass, so that the content stays the brightest thing on the screen. */
    @SuppressLint("ViewConstructor")
    internal class Place(context: Context, val glyph: Int, label: Int) : Button(context, null, 0) {
        private val dp = resources.displayMetrics.density
        private val icon = context.getDrawable(glyph)!!.mutate()
        private val ink = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            typeface = Type.facet(context)
            textAlign = Paint.Align.CENTER
            textSize = TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_SP, 14f, resources.displayMetrics)
                .coerceAtMost(20 * dp)
        }
        private val ring = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            style = Paint.Style.STROKE
            strokeWidth = 2.5f * dp
        }

        init {
            setText(label)
            background = null
            isClickable = true
            isFocusable = true
        }

        @SuppressLint("MissingSuperCall")
        override fun onDraw(canvas: Canvas) {
            val x = width / 2f
            val top = height / 2f - 26 * dp
            icon.setTint(context.role(if (isSelected) R.color.light else R.color.ink_soft))
            icon.setBounds((x - 14 * dp).toInt(), top.toInt(), (x + 14 * dp).toInt(), (top + 28 * dp).toInt())
            icon.draw(canvas)
            ink.color = context.role(if (isSelected) R.color.ink else R.color.ink_soft)
            canvas.drawText(text.toString(), x, top + 50 * dp, ink)
            if (isFocused) {
                ring.color = context.role(R.color.ink)
                canvas.drawRoundRect(4 * dp, 4 * dp, width - 4 * dp, height - 4 * dp, 6 * dp, 6 * dp, ring)
            }
        }

        @SuppressLint("ClickableViewAccessibility")
        override fun onTouchEvent(event: MotionEvent): Boolean {
            when (event.actionMasked) {
                MotionEvent.ACTION_DOWN -> {
                    performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY)
                    animate().scaleX(.9f).scaleY(.9f).setDuration(80).setInterpolator(Motion.out).start()
                }
                MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL ->
                    animate().scaleX(1f).scaleY(1f).setDuration(380).setInterpolator(Motion.spring).start()
            }
            return super.onTouchEvent(event)
        }

        override fun getAccessibilityClassName(): CharSequence = Button::class.java.name
    }

    internal val home = Place(context, R.drawable.glyph_home, R.string.place_home).apply { id = R.id.place_home }
    internal val control = Place(context, R.drawable.glyph_control, R.string.place_control).apply { id = R.id.place_control }
    internal val projects = Place(context, R.drawable.glyph_project, R.string.place_projects).apply { id = R.id.place_projects }
    internal val agents = Place(context, R.drawable.glyph_agent, R.string.place_agents).apply { id = R.id.place_agents }
    internal val add = ShardButton(context).apply {
        id = R.id.place_add
        form = ShardButton.Form.FREE
        glyphSize = 34f
        icon = R.drawable.glyph_plus
        contentDescription = context.getString(R.string.place_add)
        glass.energy = .8f
        chosen = false
        shard = { w, h ->
            val c = w * .27f
            val d = h * .22f
            Shard.of(floatArrayOf(0f, d, c, 0f, w - c, 0f, w, d, w, h - d, w - c, h, c, h, 0f, h - d), 22 * resources.displayMetrics.density)
        }
    }
    internal val places = listOf(home, control, projects, agents)
    private val line = Paint(Paint.ANTI_ALIAS_FLAG)
    private var from = 0f
    private var to = 0f
    private var chosen: Place? = null
    private var slide: ValueAnimator? = null
    private val upright get() = height > width

    init {
        setWillNotDraw(false)
        clipChildren = false
        listOf(home, control, add, projects, agents).forEach(::addView)
    }

    /** The light stretches to the new place and pulls its end along. */
    internal fun choose(place: Place?, adding: Boolean, animate: Boolean) {
        add.isActivated = adding
        add.icon = if (adding) R.drawable.glyph_close else R.drawable.glyph_plus
        add.contentDescription = context.getString(if (adding) R.string.place_add_close else R.string.place_add)
        places.forEach {
            it.isSelected = it === place
            it.invalidate()
        }
        val old = chosen
        chosen = place
        slide?.cancel()
        if (place == null || old == null || !animate || !isLaidOut) return settle()
        val start = middle(old)
        val end = middle(place)
        slide = Motion.run(340, Motion.linear) {
            val head = Motion.out.getInterpolation((it * 1.5f).coerceAtMost(1f))
            val tail = Motion.out.getInterpolation(((it - .22f) / .78f).coerceIn(0f, 1f))
            val half = dp(28)
            val lead = start + (end - start) * head
            val rest = start + (end - start) * tail
            from = minOf(lead, rest) - half
            to = maxOf(lead, rest) + half
            invalidate()
        }
    }

    private fun middle(place: Place) = if (upright) place.top + place.height / 2f else place.left + place.width / 2f

    private fun settle() {
        val place = chosen
        from = if (place == null) 0f else middle(place) - dp(28)
        to = if (place == null) 0f else middle(place) + dp(28)
        invalidate()
    }

    override fun onMeasure(widthSpec: Int, heightSpec: Int) {
        val width = MeasureSpec.getSize(widthSpec)
        val height = MeasureSpec.getSize(heightSpec)
        setMeasuredDimension(width, height)
        val tall = height > width
        for (i in 0 until childCount) {
            val child = getChildAt(i)
            if (child === add) child.measure(exactly(dp(82)), exactly(dp(82)))
            else if (tall) child.measure(exactly(width), exactly(((height - dp(110)) / 4).coerceAtMost(dp(104))))
            else child.measure(exactly((width - dp(110)) / 4), exactly(height))
        }
    }

    private fun exactly(size: Int) = MeasureSpec.makeMeasureSpec(size, MeasureSpec.EXACTLY)

    override fun onLayout(changed: Boolean, l: Int, t: Int, r: Int, b: Int) {
        if (upright) {
            val x = (width - add.measuredWidth) / 2
            val y = (height - add.measuredHeight) / 2
            add.layout(x, y, x + add.measuredWidth, y + add.measuredHeight)
            val tall = home.measuredHeight
            home.layout(0, y - dp(8) - 2 * tall, width, y - dp(8) - tall)
            control.layout(0, y - dp(8) - tall, width, y - dp(8))
            val low = y + add.measuredHeight + dp(8)
            projects.layout(0, low, width, low + tall)
            agents.layout(0, low + tall, width, low + 2 * tall)
        } else {
            val wide = home.measuredWidth
            home.layout(0, 0, wide, height)
            control.layout(wide, 0, 2 * wide, height)
            val x = (width - add.measuredWidth) / 2
            val y = height - add.measuredHeight - dp(10)
            add.layout(x, y, x + add.measuredWidth, y + add.measuredHeight)
            projects.layout(width - 2 * wide, 0, width - wide, height)
            agents.layout(width - wide, 0, width, height)
        }
        // The light of the screen is above the dock, or beside it.
        add.strike = if (upright) floatArrayOf(add.width * 4f, add.height / 2f) else floatArrayOf(add.width / 2f, -add.height * 3f)
        add.reshape(add.width, add.height)
        settle()
    }

    internal fun applyTheme() {
        add.applyTheme()
        places.forEach { it.invalidate() }
        invalidate()
    }

    override fun onDraw(canvas: Canvas) {
        if (upright) canvas.drawColor(fade(context.role(R.color.canvas), .55f))
        if (to <= from) return
        line.color = context.role(R.color.light)
        val d = dp(3).toFloat()
        if (upright) canvas.drawRect(0f, from, d, to, line) else canvas.drawRect(from, 0f, to, d, line)
    }
}
