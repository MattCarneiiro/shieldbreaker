package io.github.mattcarneiiro.shieldbreaker

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapShader
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RadialGradient
import android.graphics.RectF
import android.graphics.Shader
import android.util.AttributeSet
import android.view.View
import android.view.ViewGroup
import android.widget.FrameLayout
import android.widget.LinearLayout
import kotlin.math.max
import kotlin.random.Random

/**
 * The whole screen is one matte plate made of a few large planes that meet where the shell was hit. The plate is drawn
 * once, at half the size, because every frame of a scroll paints all of it again. Its soft planes don't show that.
 */
class PlateLayout(context: Context, attrs: AttributeSet) : FrameLayout(context, attrs) {
    private val smooth = Paint(Paint.FILTER_BITMAP_FLAG)
    private val whole = RectF()
    private var plate: Bitmap? = null

    init {
        setWillNotDraw(false)
    }

    internal fun applyTheme() {
        plate = null
        invalidate()
    }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        super.onSizeChanged(w, h, oldw, oldh)
        whole.set(0f, 0f, w.toFloat(), h.toFloat())
        plate = null
    }

    override fun onDraw(canvas: Canvas) {
        if (DeckTheme.current == DeckTheme.HIGH_CONTRAST) return canvas.drawColor(context.role(R.color.canvas))
        canvas.drawBitmap(plate ?: render().also { plate = it }, null, whole, smooth)
    }

    private fun render(): Bitmap {
        val w = (width / 2f).coerceAtLeast(1f)
        val h = (height / 2f).coerceAtLeast(1f)
        val bitmap = Bitmap.createBitmap(w.toInt(), h.toInt(), Bitmap.Config.ARGB_8888)
        bitmap.setHasAlpha(false)
        val canvas = Canvas(bitmap)
        val paint = Paint(Paint.ANTI_ALIAS_FLAG or Paint.DITHER_FLAG)
        paint.shader = LinearGradient(0f, 0f, w * .5f, h, intArrayOf(
            blend(context.role(R.color.shell), context.role(R.color.shell_high), .25f), context.role(R.color.shell_low),
            context.role(R.color.canvas)), floatArrayOf(0f, .45f, 1f), Shader.TileMode.CLAMP)
        canvas.drawRect(0f, 0f, w, h, paint)
        paint.shader = null
        fun plane(color: Int, vararg points: Float) {
            paint.color = color
            canvas.drawPath(Path().apply {
                moveTo(w * .48f, h * .28f)
                for (i in points.indices step 2) lineTo(points[i], points[i + 1])
                close()
            }, paint)
        }
        plane(0x08FFFFFF, w * .62f, 0f, w, 0f, w, h * .2f)
        plane(0x29000000, w, h * .62f, w, h, w * .7f, h)
        plane(0x05FFFFFF, 0f, h * .55f, 0f, h, w * .25f, h)
        plane(0x06FFFFFF, 0f, 0f, w * .2f, 0f)
        paint.color = Color.BLACK
        paint.shader = BitmapShader(noise(), Shader.TileMode.REPEAT, Shader.TileMode.REPEAT)
        canvas.drawRect(0f, 0f, w, h, paint)
        return bitmap
    }

    private fun noise(): Bitmap {
        val random = Random(5)
        val pixels = IntArray(SIZE * SIZE) {
            val white = random.nextBoolean()
            fade(if (white) Color.WHITE else Color.BLACK, random.nextFloat() * .032f)
        }
        return Bitmap.createBitmap(pixels, SIZE, SIZE, Bitmap.Config.ARGB_8888)
    }

    private companion object {
        const val SIZE = 128
    }
}

/** Rows of pieces with a fixed number of columns. The seams between them lean towards the strike. */
class ShardGrid @JvmOverloads constructor(context: Context, attrs: AttributeSet? = null) : ViewGroup(context, attrs) {
    var columns = attrs?.getAttributeIntValue(ANDROID, "columnCount", 3) ?: 3
        set(value) {
            field = value
            requestLayout()
        }

    /** The share of the width of each column. Empty means equal columns. */
    var weights: FloatArray = FloatArray(0)

    /** A last row with fewer pieces shares the whole width among them. */
    var fills = false

    /** The rows of the screen, each with its own number of pieces and height. Null means rows of [columns]. */
    internal var plan: List<PlanRow>? = null
        set(value) {
            if (field == value) return
            field = value
            requestLayout()
        }

    private val gap = dp(1)

    private fun shown() = (0 until childCount).map(::getChildAt).filter { it.visibility != View.GONE }

    /** The pieces of each row, with its height, or 0 for the height of its tallest piece. */
    private fun rows(): List<Pair<List<View>, Int>> {
        val pieces = shown()
        val given = plan ?: return pieces.chunked(columns).map { it to 0 }
        var from = 0
        return given.mapNotNull { row ->
            val part = pieces.subList(from.coerceAtMost(pieces.size), (from + row.count).coerceAtMost(pieces.size))
            from += row.count
            if (part.isEmpty()) null else part to row.height
        }
    }

    private fun edges(width: Int, pieces: Int): FloatArray {
        val count = if (fills || plan != null) pieces else columns
        val shares = if (weights.size == count) weights else FloatArray(count) { 1f }
        val total = shares.sum()
        val result = FloatArray(count + 1)
        for (i in 0 until count) result[i + 1] = result[i] + width * shares[i] / total
        return result
    }

    /** The horizontal offset of a seam between the top and the bottom of a row. */
    private fun lean(x: Float, width: Int, height: Int): Float {
        if (x < 1f || x > width - 1f) return 0f
        val distance = dp(260).toFloat()
        val slope = ((x - width / 2f) / distance * .6f).coerceIn(-MAX_LEAN, MAX_LEAN)
        return slope * height
    }

    override fun onMeasure(widthSpec: Int, heightSpec: Int) {
        val width = MeasureSpec.getSize(widthSpec)
        val inside = width - paddingLeft - paddingRight
        var height = paddingTop + paddingBottom
        for ((row, fixed) in rows()) {
            val edges = edges(inside, row.size)
            var tall = fixed
            if (fixed == 0) for ((i, child) in row.withIndex()) {
                child.measure(MeasureSpec.makeMeasureSpec((edges[i + 1] - edges[i]).toInt(), MeasureSpec.EXACTLY),
                    MeasureSpec.makeMeasureSpec(0, MeasureSpec.UNSPECIFIED))
                tall = max(tall, child.measuredHeight)
            }
            // The slanted sides reach into the neighbour, so a piece is wider than its column.
            for ((i, child) in row.withIndex()) {
                val (left, right) = sides(edges, i, inside, tall)
                // A panel keeps what it holds inside of its slanted sides, so it must know them first.
                if (child is ShardPanel) child.lean(lean(edges[i], inside, tall), lean(edges[i + 1], inside, tall))
                child.measure(MeasureSpec.makeMeasureSpec((right - left).toInt(), MeasureSpec.EXACTLY),
                    MeasureSpec.makeMeasureSpec(tall, MeasureSpec.EXACTLY))
            }
            height += tall + gap
        }
        setMeasuredDimension(width, height)
    }

    private fun sides(edges: FloatArray, column: Int, width: Int, height: Int): Pair<Float, Float> {
        val a = kotlin.math.abs(lean(edges[column], width, height)) / 2
        val b = kotlin.math.abs(lean(edges[column + 1], width, height)) / 2
        return edges[column] - a to edges[column + 1] + b
    }

    override fun onLayout(changed: Boolean, l: Int, t: Int, r: Int, b: Int) {
        val inside = width - paddingLeft - paddingRight
        var top = paddingTop
        for ((row, fixed) in rows()) {
            val edges = edges(inside, row.size)
            val tall = if (fixed == 0) row.maxOf { it.measuredHeight } else fixed
            for ((i, child) in row.withIndex()) {
                val (left, right) = sides(edges, i, inside, tall)
                val from = lean(edges[i], inside, tall)
                val to = lean(edges[i + 1], inside, tall)
                val x = paddingLeft + left.toInt()
                val light = floatArrayOf(inside / 2f - left, -dp(240).toFloat())
                if (child is ShardButton) {
                    child.strike = light
                    child.shard = { w, h -> Shard.slanted(w, h, from, to, dp(5).toFloat()) }
                } else if (child is ShardPanel) child.lean(from, to)
                child.layout(x, top, x + (right - left).toInt(), top + tall)
            }
            top += tall + gap
        }
    }

    internal fun applyTheme() = eachShard { it.applyTheme() }

    override fun generateDefaultLayoutParams() = LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.WRAP_CONTENT)

    private companion object {
        const val ANDROID = "http://schemas.android.com/apk/res/android"
        const val MAX_LEAN = .17f
    }
}

/** A raised piece of the shell that holds other controls. */
open class ShardPanel @JvmOverloads constructor(context: Context, attrs: AttributeSet? = null) : LinearLayout(context, attrs) {
    private var left = 0f
    private var right = 0f
    private val plate = GlassDrawable(context, Material.SHELL) { w, h, dp -> Shard.slanted(w, h, left, right, 5 * dp) }

    init {
        background = plate
    }

    internal open fun lean(left: Float, right: Float) {
        if (this.left == left && this.right == right) return
        this.left = left
        this.right = right
        plate.bounds.let { if (!it.isEmpty) plate.setBounds(it.left, it.top, it.right + 1, it.bottom) }
        plate.setBounds(0, 0, width, height)
    }

    internal fun applyTheme() = plate.glass.redraw()
}

internal fun ViewGroup.eachShard(action: (ShardButton) -> Unit) {
    for (i in 0 until childCount) when (val child = getChildAt(i)) {
        is ShardButton -> action(child)
        is ViewGroup -> child.eachShard(action)
    }
}
