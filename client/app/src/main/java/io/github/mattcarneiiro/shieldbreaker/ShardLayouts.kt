package io.github.mattcarneiiro.shieldbreaker

import android.animation.ValueAnimator
import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapShader
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Matrix
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RadialGradient
import android.graphics.RectF
import android.graphics.Shader
import android.os.Build
import android.util.AttributeSet
import android.view.View
import android.view.ViewGroup
import android.view.WindowInsets
import android.widget.FrameLayout
import android.widget.LinearLayout
import kotlin.math.hypot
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

    /** The places give their room to the keyboard of the tablet. In landscape they would not fit above it. */
    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        findViewById<View>(R.id.dock)?.visibility = if (keyboard() > dp(100)) View.GONE else View.VISIBLE
        super.onMeasure(widthMeasureSpec, heightMeasureSpec)
    }

    // Asked from the window, because old versions of Android make this view smaller without telling it why.
    @Suppress("DEPRECATION")
    internal var keyboard: () -> Int = {
        val insets = rootWindowInsets
        when {
            insets == null -> 0
            Build.VERSION.SDK_INT >= Build.VERSION_CODES.R -> insets.getInsets(WindowInsets.Type.ime()).bottom
            else -> insets.systemWindowInsetBottom - insets.stableInsetBottom
        }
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

    /** The light comes from below, such as from the Add button. */
    var fromBelow = false

    private val gap = dp(1)

    private fun shown() = (0 until childCount).map(::getChildAt).filter { it.visibility != View.GONE }

    private fun edges(width: Int, pieces: Int): FloatArray {
        val count = if (fills) pieces else columns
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
        return (if (fromBelow) -slope else slope) * height
    }

    override fun onMeasure(widthSpec: Int, heightSpec: Int) {
        val width = MeasureSpec.getSize(widthSpec)
        val inside = width - paddingLeft - paddingRight
        var height = paddingTop + paddingBottom
        for (row in shown().chunked(columns)) {
            val edges = edges(inside, row.size)
            var tall = 0
            for ((i, child) in row.withIndex()) {
                child.measure(MeasureSpec.makeMeasureSpec((edges[i + 1] - edges[i]).toInt(), MeasureSpec.EXACTLY),
                    MeasureSpec.makeMeasureSpec(0, MeasureSpec.UNSPECIFIED))
                tall = max(tall, child.measuredHeight)
            }
            // The slanted sides reach into the neighbour, so a piece is wider than its column.
            for ((i, child) in row.withIndex()) {
                val (left, right) = sides(edges, i, inside, tall)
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
        for (row in shown().chunked(columns)) {
            val edges = edges(inside, row.size)
            val tall = row.maxOf { it.measuredHeight }
            for ((i, child) in row.withIndex()) {
                val (left, right) = sides(edges, i, inside, tall)
                val from = lean(edges[i], inside, tall)
                val to = lean(edges[i + 1], inside, tall)
                val x = paddingLeft + left.toInt()
                val light = floatArrayOf(inside / 2f - left, if (fromBelow) tall + dp(240).toFloat() else -dp(240).toFloat())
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
class ShardPanel @JvmOverloads constructor(context: Context, attrs: AttributeSet? = null) : LinearLayout(context, attrs) {
    private var left = 0f
    private var right = 0f
    private val plate = GlassDrawable(context, Material.SHELL) { w, h, dp -> Shard.slanted(w, h, left, right, 5 * dp) }

    init {
        background = plate
    }

    internal fun lean(left: Float, right: Float) {
        if (this.left == left && this.right == right) return
        this.left = left
        this.right = right
        plate.bounds.let { if (!it.isEmpty) plate.setBounds(it.left, it.top, it.right + 1, it.bottom) }
        plate.setBounds(0, 0, width, height)
    }

    internal fun applyTheme() = plate.glass.redraw()
}

/**
 * The media keys as a plate that broke: play and pause in the middle, louder above, quieter below, the previous and the
 * next track at the sides, and mute on the piece that came off.
 */
class ControllerView(context: Context, attrs: AttributeSet) : ViewGroup(context, attrs) {
    private class Piece(val action: RemoteAction, val icon: Int, val label: Int, val size: Float,
                        val x: Float, val y: Float, vararg val points: Float)

    internal val keys: List<Pair<ShardButton, RemoteAction>>
    private val pieces = listOf(
        Piece(RemoteAction.MEDIA_VOLUME_UP, R.drawable.glyph_volume_up, R.string.look_volume_up, 34f, 279f, 45f,
            118f, 0f, 430f, 0f, 336f, 98f, 226f, 106f),
        Piece(RemoteAction.MEDIA_PREVIOUS, R.drawable.glyph_previous, R.string.look_previous, 40f, 88f, 172f,
            40f, 0f, 118f, 0f, 226f, 106f, 192f, 170f, 236f, 240f, 148f, 344f, 62f, 344f, 0f, 268f, 0f, 44f),
        Piece(RemoteAction.MEDIA_NEXT, R.drawable.glyph_next, R.string.look_next, 40f, 478f, 206f,
            336f, 98f, 384f, 48f, 564f, 122f, 564f, 276f, 506f, 344f, 424f, 344f, 332f, 234f, 380f, 164f),
        Piece(RemoteAction.MEDIA_VOLUME_DOWN, R.drawable.glyph_volume_down, R.string.look_volume_down, 34f, 283f, 296f,
            236f, 240f, 332f, 234f, 424f, 344f, 148f, 344f),
        Piece(RemoteAction.MEDIA_MUTE, R.drawable.glyph_mute, R.string.look_mute, 28f, 489f, 47f,
            384f, 48f, 430f, 0f, 524f, 0f, 564f, 46f, 564f, 122f),
        Piece(RemoteAction.MEDIA_PLAY_PAUSE, R.drawable.glyph_play, R.string.look_play, 40f, 284f, 168f,
            226f, 106f, 336f, 98f, 380f, 164f, 332f, 234f, 236f, 240f, 192f, 170f)
    )
    private val seams = Paint(Paint.ANTI_ALIAS_FLAG)
    private val matrix = Matrix()
    private var paths = listOf<Path>()
    private var light: Shader? = null
    private var wave = 0f
    private var ripple: ValueAnimator? = null
    private var seen: Bitmap? = null
    private var seenPower = 0f

    /** 1 while the PC listens, and between the two while the light arrives or goes. */
    var power = 0f
        set(value) {
            field = value
            invalidate()
        }

    init {
        setWillNotDraw(false)
        clipChildren = false
        keys = pieces.map { piece ->
            ShardButton(context).apply {
                form = ShardButton.Form.FREE
                icon = piece.icon
                glyphSize = piece.size
                setText(piece.label)
                isEnabled = false
                glass.energy = .85f
                glass.core = piece.action == RemoteAction.MEDIA_PLAY_PAUSE
                addView(this)
            } to piece.action
        }
    }

    internal val strikeX get() = width * STRIKE_X / WIDTH
    internal val strikeY get() = height * STRIKE_Y / HEIGHT

    override fun onMeasure(widthSpec: Int, heightSpec: Int) {
        val width = MeasureSpec.getSize(widthSpec)
        val given = MeasureSpec.getSize(heightSpec)
        val height = if (MeasureSpec.getMode(heightSpec) == MeasureSpec.EXACTLY) given
            else (width * HEIGHT / WIDTH).toInt().coerceIn(dp(if (width < dp(330)) 250 else 300), dp(380))
        setMeasuredDimension(width, height)
        for ((i, piece) in pieces.withIndex()) {
            val box = scaled(piece).let { Shard.of(it, 0f).box }
            keys[i].first.measure(MeasureSpec.makeMeasureSpec(box.width().toInt() + 1, MeasureSpec.EXACTLY),
                MeasureSpec.makeMeasureSpec(box.height().toInt() + 1, MeasureSpec.EXACTLY))
        }
    }

    private fun scaled(piece: Piece) = FloatArray(piece.points.size) {
        piece.points[it] * if (it % 2 == 0) measuredWidth / WIDTH else measuredHeight / HEIGHT
    }

    override fun onLayout(changed: Boolean, l: Int, t: Int, r: Int, b: Int) {
        val reach = max(width, height) * .55f
        paths = pieces.mapIndexed { i, piece ->
            val points = scaled(piece)
            val key = keys[i].first
            val box = Shard.of(points, 0f).box
            val local = FloatArray(points.size) { points[it] - if (it % 2 == 0) box.left else box.top }
            val x = strikeX - box.left
            val y = strikeY - box.top
            val most = dp(if (key.glass.core) 58 else 44).toFloat()
            key.anchorX = (piece.x * width / WIDTH - box.left) / box.width()
            key.anchorY = (piece.y * height / HEIGHT - box.top) / box.height()
            key.strike = floatArrayOf(x, y)
            key.shard = { _, _ -> Shard.melted(local, x, y, reach, dp(5).toFloat(), most) }
            key.layout(box.left.toInt(), box.top.toInt(), box.left.toInt() + key.measuredWidth, box.top.toInt() + key.measuredHeight)
            Shard.melted(points, strikeX, strikeY, reach, dp(5).toFloat(), most).inset(-dp(1).toFloat()).path
        }
        paint()
    }

    private fun paint() {
        seen = null
        light = RadialGradient(0f, 0f, 1f, intArrayOf(context.role(R.color.core), context.role(R.color.light),
            fade(context.role(R.color.depth), .55f), fade(context.role(R.color.depth), .12f)),
            floatArrayOf(0f, .28f, .66f, 1f), Shader.TileMode.CLAMP)
    }

    internal fun applyTheme() {
        paint()
        keys.forEach { it.first.applyTheme() }
        invalidate()
    }

    /** The light of a tap runs through the seams, away from the middle. */
    internal fun ripple() {
        ripple?.cancel()
        ripple = Motion.run(520) {
            wave = 1f - it
            invalidate()
        }
    }

    /** The seams at rest are a picture. They are only drawn while their light moves. */
    override fun onDraw(canvas: Canvas) {
        if (wave > 0f || power > 0f && power < 1f) return draw(canvas, power)
        val still = seen?.takeIf { it.width == width && it.height == height && seenPower == power } ?: Bitmap.createBitmap(
            width.coerceAtLeast(1), height.coerceAtLeast(1), Bitmap.Config.ARGB_8888).also {
            seen = it
            seenPower = power
            draw(Canvas(it), power)
        }
        canvas.drawBitmap(still, 0f, 0f, null)
    }

    private fun draw(canvas: Canvas, power: Float) {
        seams.shader = null
        seams.color = 0xFF030605.toInt()
        paths.forEach { canvas.drawPath(it, seams) }
        if (power <= 0f || DeckTheme.current == DeckTheme.HIGH_CONTRAST) return
        val radius = max(width, height) * (.4f + .3f * wave) * power
        matrix.setScale(radius, radius)
        matrix.postTranslate(strikeX, strikeY)
        light!!.setLocalMatrix(matrix)
        seams.shader = light
        seams.alpha = ((.62f + .38f * wave) * power * 255).toInt()
        paths.forEach { canvas.drawPath(it, seams) }
    }

    override fun onDetachedFromWindow() {
        super.onDetachedFromWindow()
        ripple?.cancel()
        wave = 0f
    }

    private companion object {
        const val WIDTH = 564f
        const val HEIGHT = 344f
        const val STRIKE_X = 284f
        const val STRIKE_Y = 168f
    }
}

/** The content column. The cracks leave the visible controller and cross the plate to its edges. */
class CrackedColumn(context: Context, attrs: AttributeSet) : LinearLayout(context, attrs) {
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val matrix = Matrix()
    private var light: Shader? = null

    var power = 0f
        set(value) {
            field = value
            invalidate()
        }

    init {
        setWillNotDraw(false)
        clipChildren = false
        clipToPadding = false
    }

    internal fun applyTheme() {
        light = null
        invalidate()
    }

    override fun onDraw(canvas: Canvas) {
        val target = findController(this) ?: return
        if (DeckTheme.current == DeckTheme.HIGH_CONTRAST) return
        val origin = offset(target)
        val x = origin.first
        val y = origin.second
        val w = target.width.toFloat()
        val h = target.height.toFloat()
        val d = dp(1).toFloat()
        val cracks = listOfNotNull(
            if (y < 40 * d) null else crack(5 * d, 1.4f * d, x + w * .206f, y + 4 * d, x + w * .152f, y * .62f, x + w * .13f, 0f),
            if (y < 40 * d) null else crack(4.5f * d, 1.2f * d, x + w * .762f, y + 4 * d, x + w * .81f, y * .56f, x + w * .89f, 0f),
            // Other pieces lie beside a controller that is not as wide as the screen.
            if (w < width * .7f) null else crack(3 * d, 2 * d, x + w - 2 * d, y + h * .355f, width.toFloat(), y + h * .378f),
            crack(4 * d, 1.5f * d, x + 2 * d, y + h * .78f, 0f, y + h * .83f))
        paint.shader = null
        paint.color = 0xCC030605.toInt()
        cracks.forEach { canvas.drawPath(it, paint) }
        if (power <= 0f) return
        val shader = light ?: RadialGradient(0f, 0f, 1f, intArrayOf(context.role(R.color.light),
            fade(context.role(R.color.light), .7f), fade(context.role(R.color.depth), 0f)), floatArrayOf(0f, .6f, 1f),
            Shader.TileMode.CLAMP).also { light = it }
        val radius = hypot(w, h) * .82f * power
        matrix.setScale(radius, radius)
        matrix.postTranslate(x + target.strikeX, y + target.strikeY)
        shader.setLocalMatrix(matrix)
        paint.shader = shader
        paint.alpha = 255
        cracks.forEach { canvas.drawPath(it, paint) }
    }

    /** A line that gets thinner on its way out. */
    private fun crack(from: Float, to: Float, vararg p: Float) = Path().apply {
        val n = p.size / 2
        val up = mutableListOf<Pair<Float, Float>>()
        val down = mutableListOf<Pair<Float, Float>>()
        for (i in 0 until n) {
            val a = max(0, i - 1)
            val b = minOf(n - 1, i + 1)
            val dx = p[b * 2] - p[a * 2]
            val dy = p[b * 2 + 1] - p[a * 2 + 1]
            val length = hypot(dx, dy).coerceAtLeast(.01f)
            val half = (from + (to - from) * i / (n - 1)) / 2
            up += p[i * 2] - dy / length * half to p[i * 2 + 1] + dx / length * half
            down.add(0, p[i * 2] + dy / length * half to p[i * 2 + 1] - dx / length * half)
        }
        (up + down).forEachIndexed { i, (px, py) -> if (i == 0) moveTo(px, py) else lineTo(px, py) }
        close()
    }

    private fun offset(view: View): Pair<Float, Float> {
        var x = 0f
        var y = 0f
        var at: View = view
        while (at !== this) {
            x += at.left
            y += at.top
            at = at.parent as View
        }
        return x to y
    }

    private fun findController(group: ViewGroup): ControllerView? {
        for (i in 0 until group.childCount) {
            val child = group.getChildAt(i)
            if (child.visibility != View.VISIBLE) continue
            if (child is ControllerView) return child
            if (child is ViewGroup) findController(child)?.let { return it }
        }
        return null
    }
}

internal fun ViewGroup.eachShard(action: (ShardButton) -> Unit) {
    for (i in 0 until childCount) when (val child = getChildAt(i)) {
        is ShardButton -> action(child)
        is ViewGroup -> child.eachShard(action)
    }
}
