package io.github.mattcarneiiro.shieldbreaker

import android.graphics.Path
import android.graphics.RectF
import kotlin.math.hypot
import kotlin.math.min

/** A piece of the broken shell: a clockwise polygon whose corners can have different radii. Units are pixels. */
internal class Shard(val x: FloatArray, val y: FloatArray, private val radius: FloatArray) {
    val size get() = x.size
    val box = RectF(x.min(), y.min(), x.max(), y.max())
    val path: Path by lazy { round() }

    fun contains(px: Float, py: Float): Boolean {
        var inside = false
        var j = size - 1
        for (i in 0 until size) {
            if (y[i] > py != y[j] > py && px < (x[j] - x[i]) * (py - y[i]) / (y[j] - y[i]) + x[i]) inside = !inside
            j = i
        }
        return inside
    }

    /** Where the piece begins and ends at a height, because its sides lean. */
    fun span(py: Float): Pair<Float, Float> {
        val cuts = mutableListOf<Float>()
        var j = size - 1
        for (i in 0 until size) {
            if (y[i] > py != y[j] > py) cuts += (x[j] - x[i]) * (py - y[i]) / (y[j] - y[i]) + x[i]
            j = i
        }
        return if (cuts.size < 2) box.left to box.right else cuts.min() to cuts.max()
    }

    /** Moves every side inwards by the same distance. A negative distance moves them out. */
    fun inset(distance: Float): Shard {
        val nx = FloatArray(size)
        val ny = FloatArray(size)
        for (i in 0 until size) {
            val a = (i + size - 1) % size
            val b = (i + 1) % size
            val la = hypot(x[i] - x[a], y[i] - y[a]).coerceAtLeast(0.01f)
            val lb = hypot(x[b] - x[i], y[b] - y[i]).coerceAtLeast(0.01f)
            val ax = -(y[i] - y[a]) / la
            val ay = (x[i] - x[a]) / la
            val mx = ax - (y[b] - y[i]) / lb
            val my = ay + (x[b] - x[i]) / lb
            val q = (mx * ax + my * ay).coerceAtLeast(0.2f)
            nx[i] = x[i] + mx * distance / q
            ny[i] = y[i] + my * distance / q
        }
        return Shard(nx, ny, radius)
    }

    private fun round() = Path().apply {
        for (i in 0 until size) {
            val a = (i + size - 1) % size
            val b = (i + 1) % size
            val la = hypot(x[a] - x[i], y[a] - y[i]).coerceAtLeast(0.01f)
            val lb = hypot(x[b] - x[i], y[b] - y[i]).coerceAtLeast(0.01f)
            val r = min(radius[i], min(la, lb) * 0.45f)
            val sx = x[i] + (x[a] - x[i]) / la * r
            val sy = y[i] + (y[a] - y[i]) / la * r
            if (i == 0) moveTo(sx, sy) else lineTo(sx, sy)
            quadTo(x[i], y[i], x[i] + (x[b] - x[i]) / lb * r, y[i] + (y[b] - y[i]) / lb * r)
        }
        close()
    }

    companion object {
        fun of(points: FloatArray, radius: Float): Shard {
            val n = points.size / 2
            return Shard(FloatArray(n) { points[it * 2] }, FloatArray(n) { points[it * 2 + 1] },
                FloatArray(n) { radius })
        }

        /** The rule of the system: rigid far from the strike, liquid close to it. */
        fun melted(points: FloatArray, strikeX: Float, strikeY: Float, reach: Float, least: Float, most: Float): Shard {
            val n = points.size / 2
            val x = FloatArray(n) { points[it * 2] }
            val y = FloatArray(n) { points[it * 2 + 1] }
            return Shard(x, y, FloatArray(n) {
                val near = (1 - hypot(x[it] - strikeX, y[it] - strikeY) / reach).coerceAtLeast(0f)
                least + (most - least) * near * near
            })
        }

        /** A plain piece with slanted sides. The leans are the horizontal offsets of the lower corners. */
        fun slanted(width: Float, height: Float, left: Float, right: Float, radius: Float) = of(floatArrayOf(
            maxOf(0f, -left), 0f, width - maxOf(0f, right), 0f,
            width - maxOf(0f, -right), height, maxOf(0f, left), height), radius)

        /** A piece without its upper left and lower right corners, for panels. */
        fun cut(width: Float, height: Float, cut: Float, radius: Float) = of(floatArrayOf(
            cut, 0f, width, 0f, width, height - cut, width - cut, height, 0f, height, 0f, cut), radius)
    }
}
