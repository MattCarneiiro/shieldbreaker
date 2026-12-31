package io.github.mattcarneiiro.shieldbreaker

import kotlin.math.ln
import kotlin.math.max

/** The least room that a piece needs. */
internal data class Need(val width: Int, val height: Int)

/** One row of the screen: how many pieces share its width, and its height. */
internal data class PlanRow(val count: Int, val height: Int)

internal data class ScreenPlan(val rows: List<PlanRow>, val scrolls: Boolean)

/** A tile looks best a little wider than it is high. */
private const val BEST_SHAPE = 1.4f

/**
 * Lays [needs] out, in their order, in rows that always fill the width, so there is never a hole. The rows share the
 * height when everything fits, with the shapes of the pieces close to [BEST_SHAPE] and the first ones at least as large
 * as the later ones. When not even the densest arrangement fits, the rows get a [comfort] height and the page scrolls.
 */
internal fun arrange(needs: List<Need>, width: Int, height: Int, gap: Int = 0, comfort: Int = 0): ScreenPlan {
    val count = needs.size
    if (count == 0) return ScreenPlan(emptyList(), false)

    fun fits(from: Int, size: Int) = size == 1 || size * (from until from + size).maxOf { needs[it].width } <= width
    fun least(from: Int, size: Int) = (from until from + size).maxOf { needs[it].height }

    // The lowest total height: the arrangement that fits when any one does. Even rows win a tie.
    val lowest = IntArray(count + 1)
    val spread = IntArray(count + 1)
    val take = IntArray(count)
    for (from in count - 1 downTo 0) {
        lowest[from] = Int.MAX_VALUE
        var size = 1
        while (from + size <= count && fits(from, size)) {
            val total = lowest[from + size] + least(from, size) + gap
            val uneven = spread[from + size] + size * size
            if (total < lowest[from] || total == lowest[from] && uneven < spread[from]) {
                lowest[from] = total
                spread[from] = uneven
                take[from] = size
            }
            size++
        }
    }
    val densest = buildList {
        var from = 0
        while (from < count) {
            add(take[from])
            from += take[from]
        }
    }

    fun starts(sizes: List<Int>) = sizes.runningFold(0, Int::plus).dropLast(1)

    if (lowest[0] > height) {
        val rows = densest.zip(starts(densest)).map { (size, from) -> PlanRow(size, max(least(from, size), comfort)) }
        return ScreenPlan(rows, true)
    }

    // Each row is at least as high as its pieces need, and the rest of the height goes to the lowest ones first.
    fun heights(sizes: List<Int>): List<Int> {
        val mins = starts(sizes).zip(sizes).map { (from, size) -> least(from, size) }
        val room = height - gap * sizes.size
        var low = 0
        var high = room
        while (low < high) {
            val level = (low + high + 1) / 2
            if (mins.sumOf { max(it, level).toLong() } <= room) low = level else high = level - 1
        }
        val result = mins.map { max(it, low) }.toMutableList()
        var left = room - result.sum()
        for (i in result.indices) if (left > 0 && result[i] == low) {
            result[i]++
            left--
        }
        return result
    }

    fun shape(size: Int, rowHeight: Int): Float {
        val off = ln(width.toFloat() / size / rowHeight.coerceAtLeast(1) / BEST_SHAPE)
        return off * off
    }

    // For each number of rows, the split whose tiles have the best shape at equal heights.
    fun split(rows: Int): List<Int>? {
        val even = count.toFloat() / rows
        val rowHeight = (height / rows).coerceAtLeast(1)
        val cost = Array(rows + 1) { FloatArray(count + 1) { Float.MAX_VALUE } }
        val pick = Array(rows) { IntArray(count) }
        cost[rows][count] = 0f
        for (row in rows - 1 downTo 0) for (from in count - 1 downTo 0) {
            var size = 1
            while (from + size <= count && fits(from, size)) {
                val rest = cost[row + 1][from + size]
                if (rest != Float.MAX_VALUE) {
                    // The last terms prefer even rows, and the fuller ones at the end.
                    val total = rest + size * shape(size, rowHeight) + .15f * (size - even) * (size - even) -
                        .001f * row * size
                    if (total < cost[row][from]) {
                        cost[row][from] = total
                        pick[row][from] = size
                    }
                }
                size++
            }
        }
        if (cost[0][0] == Float.MAX_VALUE) return null
        var from = 0
        return List(rows) { row -> pick[row][from].also { from += it } }
    }

    var best = densest
    var score = Float.MAX_VALUE
    for (sizes in (1..count).mapNotNull(::split) + listOf(densest)) {
        val tall = heights(sizes)
        if (tall.sum() + gap * sizes.size > height) continue
        val total = sizes.indices.sumOf { (sizes[it] * shape(sizes[it], tall[it])).toDouble() }.toFloat() / count
        if (total < score) {
            score = total
            best = sizes
        }
    }
    return ScreenPlan(best.zip(heights(best)).map { (size, tall) -> PlanRow(size, tall) }, false)
}
