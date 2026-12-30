package io.github.mattcarneiiro.shieldbreaker

import android.animation.ValueAnimator
import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Matrix
import android.graphics.Paint
import android.graphics.Path
import android.graphics.PixelFormat
import android.graphics.ColorFilter
import android.graphics.RadialGradient
import android.graphics.Shader
import android.graphics.SweepGradient
import android.graphics.drawable.Drawable
import android.os.SystemClock
import android.view.animation.Interpolator
import android.view.animation.LinearInterpolator
import android.view.animation.PathInterpolator
import kotlin.math.abs
import kotlin.math.cos
import kotlin.math.exp
import kotlin.math.hypot
import kotlin.math.max

/** Shell is structure, or something that can't be used now. Glass can be touched now. */
internal enum class Material { SHELL, SUNKEN, GLASS }

/** What the light of a piece says. */
internal enum class Tone(val role: Int) { LIVE(R.color.light), HEAT(R.color.heat), DANGER(R.color.danger) }

internal object Motion {
    val out: Interpolator = PathInterpolator(0.16f, 1f, 0.3f, 1f)
    val linear: Interpolator = LinearInterpolator()

    /** Overshoots once and settles, like something that was pressed and let go. */
    val spring = Interpolator { t -> 1 - exp(-7f * t) * cos(10f * t) }

    fun run(millis: Long, interpolator: Interpolator = out, update: (Float) -> Unit): ValueAnimator =
        ValueAnimator.ofFloat(0f, 1f).apply {
            duration = millis
            this.interpolator = interpolator
            addUpdateListener { update(it.animatedValue as Float) }
            start()
        }
}

internal fun fade(color: Int, alpha: Float) =
    color and 0xFFFFFF or ((alpha.coerceIn(0f, 1f) * 255).toInt() shl 24)

internal fun blend(a: Int, b: Int, t: Float) = Color.rgb(
    (Color.red(a) + (Color.red(b) - Color.red(a)) * t).toInt(),
    (Color.green(a) + (Color.green(b) - Color.green(a)) * t).toInt(),
    (Color.blue(a) + (Color.blue(b) - Color.blue(a)) * t).toInt())

/**
 * Draws one shard. The still picture is drawn once into a bitmap, so an idle screen costs nothing and a moving one
 * only pays for the light on top. Every layer fills the same path, because clipping has rough edges on Android 7.
 */
internal class Glass(private val context: Context) {
    private val dp = context.resources.displayMetrics.density
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG or Paint.DITHER_FLAG)
    private val moving = Paint(Paint.ANTI_ALIAS_FLAG)
    private val matrix = Matrix()
    private var picture: Bitmap? = null
    private var before: Bitmap? = null
    private var change = 1f
    private var changing: ValueAnimator? = null
    private var outer: Shard? = null
    private var inner: Shard? = null
    private var flood: Shader? = null
    private var orbit: Shader? = null
    private var sweep: Shader? = null
    private var shaderTone = 0
    var invalidate: () -> Unit = {}

    var material = Material.GLASS
        private set
    var tone = Tone.LIVE
        private set

    /** The light comes from here, in pixels of the piece. */
    var strikeX = 0f
        private set
    var strikeY = 0f
        private set

    /** How much of it arrives, from 0 to 1. */
    var energy = 0.6f
        set(value) {
            if (field == value) return
            field = value
            redraw()
        }

    /** The middle piece has light on every side. */
    var core = false

    /** Moving light. All of it is 0 while nothing happens. */
    var press = 0f
    var reach = 0f
    var touchX = 0f
    var touchY = 0f
    var sweepAt = -1f
    var orbitAt = -1f
    var flash = 0f
    var flashColor = 0

    val shard get() = outer

    fun shape(shard: Shard, strikeX: Float, strikeY: Float) {
        outer = shard
        inner = shard.inset(GAP * dp)
        this.strikeX = strikeX
        this.strikeY = strikeY
        redraw()
    }

    fun redraw() {
        changing?.cancel()
        picture = null
        before = null
        change = 1f
        shaderTone = 0
        invalidate()
    }

    fun look(material: Material, tone: Tone = this.tone, animate: Boolean = true) {
        if (material == this.material && tone == this.tone) return
        val old = picture
        this.material = material
        this.tone = tone
        redraw()
        if (!animate || old == null) return
        before = old
        change = 0f
        changing = Motion.run(CHANGE_MILLIS) {
            change = it
            if (it >= 1f) before = null
            invalidate()
        }
    }

    private var glow: ValueAnimator? = null
    private var since = 0L
    val held get() = since != 0L

    /** The finger is down. The next frame already shows the light, so nothing waits for the animation to begin. */
    fun hold(x: Float, y: Float) {
        since = SystemClock.uptimeMillis()
        glow?.cancel()
        touchX = x
        touchY = y
        press = 1f
        reach = FIRST_REACH
        invalidate()
        glow = Motion.run(FLOOD_MILLIS) {
            reach = FIRST_REACH + (1.05f - FIRST_REACH) * it
            invalidate()
        }
    }

    /** A short tap still lets the light reach the edges. */
    fun release() {
        if (since == 0L) return
        val short = SystemClock.uptimeMillis() - since < FLOOD_MILLIS
        since = 0L
        glow?.cancel()
        val from = reach
        glow = Motion.run(RELEASE_MILLIS + if (short) 120 else 0) {
            reach = from + (1.15f - from) * it
            press = 1f - it
            invalidate()
        }
    }

    /** A keyboard or a screen reader gives no touch, so the light starts in the middle. */
    fun tap() {
        if (glow?.isRunning == true) return
        val box = outer?.box ?: return
        hold(box.centerX(), box.centerY())
        release()
    }

    fun rest() {
        glow?.cancel()
        press = 0f
        since = 0L
    }

    fun draw(canvas: Canvas) {
        val shape = inner ?: return
        val whole = outer ?: return
        val still = picture ?: render(whole, shape)?.also { picture = it } ?: return
        before?.let {
            moving.shader = null
            moving.style = Paint.Style.FILL
            moving.alpha = 255
            canvas.drawBitmap(it, 0f, 0f, moving)
            moving.alpha = (change * 255).toInt()
            canvas.drawBitmap(still, 0f, 0f, moving)
        } ?: canvas.drawBitmap(still, 0f, 0f, null)
        if (press > 0f || flash > 0f || sweepAt >= 0f || orbitAt >= 0f) light(canvas, shape)
    }

    private fun light(canvas: Canvas, shape: Shard) {
        val box = shape.box
        val color = DeckTheme.current.color(context, tone.role)
        val core = if (tone == Tone.LIVE) DeckTheme.current.color(context, R.color.core) else color
        if (shaderTone != color) {
            shaderTone = color
            flood = RadialGradient(0f, 0f, 1f, intArrayOf(fade(core, .85f), fade(color, .5f), fade(color, .16f), fade(color, 0f)),
                floatArrayOf(0f, .3f, .72f, 1f), Shader.TileMode.CLAMP)
            orbit = SweepGradient(0f, 0f, intArrayOf(fade(color, 0f), fade(color, 0f), core, fade(color, 0f)),
                floatArrayOf(0f, .55f, .94f, 1f))
            sweep = LinearGradient(0f, 0f, 1f, .35f, intArrayOf(fade(core, 0f), fade(core, .55f), fade(core, 0f)),
                floatArrayOf(0f, .5f, 1f), Shader.TileMode.CLAMP)
        }
        val span = hypot(box.width(), box.height())
        if (press > 0f) {
            matrix.setScale(span * max(.12f, reach), span * max(.12f, reach))
            matrix.postTranslate(touchX, touchY)
            fill(canvas, shape.path, flood!!, press)
            stroke(canvas, shape.path, color, press, 2.5f)
        }
        if (sweepAt >= 0f) {
            matrix.setScale(box.width() * .6f, box.width() * .6f)
            matrix.postTranslate(box.left - box.width() * .7f + box.width() * 1.8f * sweepAt, box.top)
            fill(canvas, shape.path, sweep!!, 1f)
        }
        if (orbitAt >= 0f) {
            matrix.setRotate(orbitAt * 360)
            matrix.postTranslate(box.centerX(), box.centerY())
            orbit!!.setLocalMatrix(matrix)
            moving.style = Paint.Style.STROKE
            moving.strokeWidth = 3 * dp
            moving.alpha = 255
            moving.shader = orbit
            canvas.drawPath(shape.path, moving)
        }
        if (flash > 0f) {
            moving.shader = null
            moving.style = Paint.Style.FILL
            moving.color = fade(flashColor, flash * .3f)
            canvas.drawPath(shape.path, moving)
            stroke(canvas, shape.path, flashColor, flash, 2.5f)
        }
    }

    private fun fill(canvas: Canvas, path: Path, shader: Shader, alpha: Float) {
        shader.setLocalMatrix(matrix)
        moving.style = Paint.Style.FILL
        moving.shader = shader
        moving.alpha = (alpha * 255).toInt()
        canvas.drawPath(path, moving)
    }

    private fun stroke(canvas: Canvas, path: Path, color: Int, alpha: Float, width: Float) {
        moving.shader = null
        moving.style = Paint.Style.STROKE
        moving.strokeWidth = width * dp
        moving.color = fade(color, alpha)
        canvas.drawPath(path, moving)
    }

    fun drawFocus(canvas: Canvas) {
        val shape = outer?.inset(5 * dp) ?: return
        stroke(canvas, shape.path, DeckTheme.current.color(context, R.color.canvas), 1f, 6f)
        stroke(canvas, shape.path, DeckTheme.current.color(context, R.color.ink), 1f, 2.5f)
    }

    private fun render(whole: Shard, shape: Shard): Bitmap? {
        val width = whole.box.right.toInt() + 1
        val height = whole.box.bottom.toInt() + 1
        if (width <= 1 || height <= 1) return null
        val bitmap = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888)
        val canvas = Canvas(bitmap)
        when {
            DeckTheme.current == DeckTheme.HIGH_CONTRAST -> plain(canvas, shape)
            material == Material.GLASS -> glass(canvas, whole, shape)
            else -> shell(canvas, whole, shape)
        }
        return bitmap
    }

    private fun color(role: Int) = DeckTheme.current.color(context, role)

    /** High contrast has no light, gloss or gradients: only a surface and an edge that means the same as the light. */
    private fun plain(canvas: Canvas, shape: Shard) {
        solid(canvas, shape.path, color(if (material == Material.GLASS) R.color.shell else R.color.canvas))
        paint.style = Paint.Style.STROKE
        paint.strokeWidth = (if (material == Material.GLASS) 2f else 1f) * dp
        paint.color = color(if (material == Material.GLASS) tone.role else R.color.edge)
        canvas.drawPath(shape.path, paint)
    }

    private fun solid(canvas: Canvas, path: Path, color: Int) {
        paint.shader = null
        paint.style = Paint.Style.FILL
        paint.color = color
        canvas.drawPath(path, paint)
    }

    private fun shaded(canvas: Canvas, path: Path, shader: Shader, stroke: Float = 0f) {
        paint.style = if (stroke > 0f) Paint.Style.STROKE else Paint.Style.FILL
        paint.strokeWidth = stroke * dp
        paint.color = Color.BLACK
        paint.shader = shader
        canvas.drawPath(path, paint)
        paint.shader = null
    }

    private fun line(x0: Float, y0: Float, x1: Float, y1: Float, stops: FloatArray, vararg colors: Int) =
        LinearGradient(x0, y0, x1, y1, colors, stops, Shader.TileMode.CLAMP)

    private fun shell(canvas: Canvas, whole: Shard, shape: Shard) {
        val b = shape.box
        val sunken = material == Material.SUNKEN
        solid(canvas, whole.path, fade(Color.BLACK, .42f))
        shaded(canvas, shape.path, line(b.left, b.top, b.left + b.width() * .3f, b.bottom, floatArrayOf(0f, 1f),
            color(if (sunken) R.color.canvas else R.color.shell_high), color(if (sunken) R.color.shell_low else R.color.shell)))
        facet(canvas, shape, .64f, .34f, false, line(b.left, b.top, b.right, b.top, floatArrayOf(0f, 1f),
            fade(Color.BLACK, .14f), fade(Color.BLACK, .14f)))
        shaded(canvas, shape.path, line(b.left, b.top, b.left + b.width() * .2f, b.bottom, floatArrayOf(0f, .3f, 1f),
            fade(Color.WHITE, if (sunken) .06f else .26f), fade(Color.WHITE, .07f),
            if (sunken) fade(Color.WHITE, .14f) else fade(Color.BLACK, .5f)), 1f)
    }

    /** One of the two planes that meet on a diagonal. */
    private fun facet(canvas: Canvas, shape: Shard, at: Float, lean: Float, left: Boolean, shader: Shader) {
        val b = shape.box
        val top = b.left + b.width() * at + b.height() * lean * .5f
        val bottom = b.left + b.width() * at - b.height() * lean * .5f
        val far = if (left) b.left - dp else b.right + dp
        val plane = Path().apply {
            moveTo(far, b.top - dp)
            lineTo(top, b.top - dp)
            lineTo(bottom, b.bottom + dp)
            lineTo(far, b.bottom + dp)
            close()
        }
        if (plane.op(shape.path, Path.Op.INTERSECT)) shaded(canvas, plane, shader)
    }

    private fun glass(canvas: Canvas, whole: Shard, shape: Shard) {
        val b = shape.box
        val cx = b.centerX()
        val cy = b.centerY()
        val distance = hypot(strikeX - cx, strikeY - cy).coerceAtLeast(1f)
        val ux = (strikeX - cx) / distance
        val uy = (strikeY - cy) / distance
        val half = abs(ux) * b.width() / 2 + abs(uy) * b.height() / 2
        val n = energy
        val depth = color(R.color.depth)
        val tint = if (tone == Tone.LIVE) blend(depth, color(R.color.light), (n * 1.25f).coerceAtMost(1f)) else color(tone.role)
        val hot = if (tone == Tone.LIVE) blend(color(R.color.light), color(R.color.core), .45f) else tint
        fun along(stops: FloatArray, vararg colors: Int) =
            line(cx + ux * half, cy + uy * half, cx - ux * half, cy - uy * half, stops, *colors)

        // The seam, then smoked glass, then the light that pours in from the broken side.
        solid(canvas, whole.path, 0xE6030605.toInt())
        solid(canvas, shape.path, 0xFF0A1613.toInt())
        shaded(canvas, shape.path, line(b.left, b.top, b.left, b.bottom, floatArrayOf(0f, 1f), 0x66314A42, 0x33101C18))
        if (core) {
            shaded(canvas, shape.path, RadialGradient(cx, cy, max(b.width(), b.height()) * .56f, intArrayOf(
                fade(tint, .1f), fade(tint, .14f), fade(tint, .42f * n), fade(hot, .7f * n)),
                floatArrayOf(0f, .5f, .84f, 1f), Shader.TileMode.CLAMP))
        } else {
            shaded(canvas, shape.path, along(floatArrayOf(0f, .16f, .42f, .8f, 1f), fade(tint, .5f * n), fade(tint, .28f * n),
                fade(blend(tint, depth, .6f), .15f * n), fade(depth, .05f * n), fade(depth, .1f * n)))
            shaded(canvas, shape.path, RadialGradient(cx + ux * half * .9f, cy + uy * half * .9f,
                (minOf(b.width(), b.height()) * .6f).coerceAtLeast(1f),
                intArrayOf(fade(hot, .34f * n), fade(tint, .12f * n), fade(tint, 0f)),
                floatArrayOf(0f, .5f, 1f), Shader.TileMode.CLAMP))
        }
        facet(canvas, shape, if (core) .42f else .55f, .34f, true, line(b.left, b.top, b.left + b.width() * .3f, b.bottom,
            floatArrayOf(0f, .5f, 1f), fade(Color.WHITE, .15f), fade(Color.WHITE, .05f), fade(Color.WHITE, .015f)))
        // The thickness: a thin inner bevel, a bright edge towards the strike and a white upper rim.
        shaded(canvas, shape.inset(3.5f * dp).path, along(floatArrayOf(0f, .35f, 1f),
            fade(Color.WHITE, .26f * n), fade(tint, .12f * n), fade(tint, .05f)), .5f)
        if (core) {
            paint.color = fade(tint, .75f * n)
            paint.shader = null
            paint.style = Paint.Style.STROKE
            paint.strokeWidth = 1.6f * dp
            canvas.drawPath(shape.path, paint)
        } else shaded(canvas, shape.path, along(floatArrayOf(0f, .3f, .6f, 1f), fade(hot, (.95f * n * 1.3f).coerceAtMost(.95f)),
            fade(tint, .4f * n), fade(depth, .08f), fade(depth, .24f * n)), 1.7f)
        shaded(canvas, shape.path, line(b.left, b.top, b.left + b.width() * .16f, b.bottom, floatArrayOf(0f, .28f, .7f, 1f),
            fade(Color.WHITE, .5f), fade(Color.WHITE, .1f), fade(Color.WHITE, .02f), fade(Color.WHITE, .12f)), 1f)
    }

    companion object {
        const val GAP = 2f
        private const val FIRST_REACH = .16f
        private const val FLOOD_MILLIS = 260L
        private const val RELEASE_MILLIS = 320L
        private const val CHANGE_MILLIS = 260L
    }
}

/** A still shard as the background of a panel, a field or a dialog. */
internal open class GlassDrawable(
    context: Context,
    material: Material,
    tone: Tone = Tone.LIVE,
    private val energy: Float = 0.5f,
    private val shape: (Float, Float, Float) -> Shard = { w, h, dp -> Shard.slanted(w, h, 0f, 0f, 5 * dp) }
) : Drawable() {
    private val density = context.resources.displayMetrics.density
    val glass = Glass(context).apply {
        look(material, tone, animate = false)
        invalidate = { invalidateSelf() }
    }

    override fun onBoundsChange(bounds: android.graphics.Rect) {
        if (bounds.isEmpty) return
        val w = bounds.width().toFloat()
        val h = bounds.height().toFloat()
        glass.energy = energy
        glass.shape(shape(w, h, density), w * .94f, -h * .05f)
    }

    override fun draw(canvas: Canvas) {
        canvas.save()
        canvas.translate(bounds.left.toFloat(), bounds.top.toFloat())
        glass.draw(canvas)
        canvas.restore()
    }

    override fun setAlpha(alpha: Int) = Unit
    override fun setColorFilter(filter: ColorFilter?) = Unit
    @Deprecated("Platform callback")
    override fun getOpacity() = PixelFormat.TRANSLUCENT
}

/** The same answer to a finger for the platform's own buttons and list rows. */
internal class GlassTouch(
    context: Context,
    private val material: Material = Material.GLASS,
    tone: Tone = Tone.LIVE,
    energy: Float = 0.5f,
    shape: (Float, Float, Float) -> Shard = { w, h, dp -> Shard.slanted(w, h, 0f, 0f, 5 * dp) }
) : GlassDrawable(context, material, tone, energy, shape) {
    private var ring = false

    override fun isStateful() = true

    override fun setHotspot(x: Float, y: Float) {
        glass.touchX = x - bounds.left
        glass.touchY = y - bounds.top
    }

    override fun onStateChange(state: IntArray): Boolean {
        val enabled = android.R.attr.state_enabled in state
        val pressed = enabled && android.R.attr.state_pressed in state
        ring = android.R.attr.state_window_focused in state &&
            (android.R.attr.state_focused in state || android.R.attr.state_selected in state)
        glass.look(if (enabled) material else Material.SHELL, animate = isVisible)
        if (pressed && !glass.held) glass.hold(glass.touchX, glass.touchY) else if (!pressed) glass.release()
        invalidateSelf()
        return true
    }

    override fun draw(canvas: Canvas) {
        super.draw(canvas)
        if (!ring) return
        canvas.save()
        canvas.translate(bounds.left.toFloat(), bounds.top.toFloat())
        glass.drawFocus(canvas)
        canvas.restore()
    }
}
