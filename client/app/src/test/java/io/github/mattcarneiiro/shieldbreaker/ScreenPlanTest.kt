package io.github.mattcarneiiro.shieldbreaker

import org.junit.Assert.*
import org.junit.Test

/** Units are dp: a tablet of 600 by 960 held both ways, without the header. */
class ScreenPlanTest {
    private val tile = Need(136, 72)
    private val volume = Need(280, 100)
    private val pc = Need(250, 190)
    private val sizes = listOf("portrait" to (568 to 880), "landscape" to (928 to 520))

    private fun check(needs: List<Need>, width: Int, height: Int, plan: ScreenPlan, what: String) {
        assertEquals("$what: every piece once", needs.size, plan.rows.sumOf { it.count })
        var from = 0
        for (row in plan.rows) {
            assertTrue("$what: no empty row", row.count > 0)
            val pieces = needs.subList(from, from + row.count)
            from += row.count
            assertTrue("$what: ${row.height} is high enough", row.height >= pieces.maxOf { it.height })
            if (row.count > 1) assertTrue("$what: ${row.count} fit side by side",
                row.count * pieces.maxOf { it.width } <= width)
        }
        val total = plan.rows.sumOf { it.height + 1 }
        if (plan.scrolls) assertTrue("$what: scrolls only when needed", total > height)
        else assertEquals("$what: fills the screen", height, total)
    }

    private fun run(needs: List<Need>, width: Int, height: Int, what: String) =
        arrange(needs, width, height, gap = 1, comfort = 112).also { check(needs, width, height, it, what) }

    @Test fun oneToTwentyFourPiecesFillBothPositionsWithoutHoles() {
        for ((name, size) in sizes) for (count in 1..24) {
            val plan = run(List(count) { tile }, size.first, size.second, "$name $count")
            assertFalse("$name $count fits", plan.scrolls)
        }
    }

    @Test fun mixedPiecesAreNeverSmallerThanTheyNeed() {
        for ((name, size) in sizes) for (count in 1..24) {
            val needs = List(count) { listOf(volume, tile, pc, tile, tile)[it % 5] }
            run(needs, size.first, size.second, "$name $count mixed")
        }
    }

    @Test fun onePieceTakesAllAndTwoShare() {
        assertEquals(listOf(PlanRow(1, 879)), arrange(listOf(tile), 568, 880, 1).rows)
        assertEquals(listOf(1, 1), arrange(listOf(tile, tile), 568, 880, 1).rows.map { it.count })
        assertEquals(listOf(2), arrange(listOf(tile, tile), 928, 520, 1).rows.map { it.count })
    }

    @Test fun theFirstPiecesAreTheLargerOnes() {
        for ((_, size) in sizes) for (count in 2..12) {
            val rows = arrange(List(count) { tile }, size.first, size.second, 1).rows
            assertTrue("$count in $size: $rows", rows.zipWithNext().all { (a, b) -> a.count <= b.count })
        }
    }

    @Test fun manyLargePiecesScroll() {
        val needs = List(24) { pc }
        val plan = run(needs, 568, 880, "24 large")
        assertTrue(plan.scrolls)
        assertTrue(plan.rows.all { it.height == 190 })
    }

    @Test fun nothingMakesNoRows() = assertEquals(ScreenPlan(emptyList(), false), arrange(emptyList(), 100, 100))
}
