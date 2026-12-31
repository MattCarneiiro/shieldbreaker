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

    /**
     * The pieces in each row for 1 to 24 pieces, and an s where the page scrolls, in the pixels of a SHIELD Tablet K1.
     * ScreenTilesTests.cs has the same table for the tablet that the Windows program draws.
     */
    @Test fun theRowsAreThoseThatTheWindowsProgramDraws() {
        val mixed = listOf(volume, tile, Need(250, 150), Need(180, 100), tile)
        fun check(landscape: Boolean, tabs: Boolean, mix: Boolean, rows: String) {
            val width = (if (landscape) 960 else 600) - 36
            val height = (if (landscape) 600 else 960) - 70 - if (tabs) 52 else 0
            assertEquals("landscape $landscape, tabs $tabs, mixed $mix", rows, (1..24).joinToString(" ") { count ->
                val needs = List(count) { (if (mix) mixed[it % 5] else tile).let { need -> Need(need.width * 2, need.height * 2) } }
                val plan = arrange(needs, width * 2, height * 2, 2, 224)
                plan.rows.joinToString("") { it.count.toString() } + if (plan.scrolls) "s" else ""
            })
        }
        check(false, false, false, "1 11 111 112 122 1122 1222 2222 2223 22222 22223 22233 22333 222233 " +
            "222333 223333 233333 333333 333334 2333333 3333333 3333334 3333344 3333444")
        check(false, false, true, "1 11 111 112 122 1122 1222 2222 12222 22222 122222 222222 1222222 2222222 " +
            "22122222s 22222222s 221222222s 222222222s 2212222222s 2222222222s 22122222222s 22222222222s 221222222222s 222222222222s")
        check(false, true, false, "1 11 111 112 122 222 1222 2222 2223 22222 22223 22233 22333 23333 " +
            "33333 223333 233333 333333 333334 333344 3333333 3333334 3333344 3333444")
        check(false, true, true, "1 11 111 112 122 222 1222 2222 12222 22222 122222 222222 2212222 2222222s " +
            "22122222s 22222222s 221222222s 222222222s 2212222222s 2222222222s 22122222222s 22222222222s 221222222222s 222222222222s")
        check(true, false, false, "1 2 12 22 23 33 34 233 333 334 344 444 445 455 " +
            "555 4444 4445 4455 4555 5555 5556 5566 5666 6666")
        check(true, false, true, "1 2 12 22 23 33 223 233 333 2233 2333 3333 33133s 23333s " +
            "33333s 331333s 233333s 333333s 3313333s 2333333s 3333333s 33133333s 23333333s 33333333s")
        check(true, true, false, "1 2 12 22 23 33 34 44 333 334 344 444 445 455 " +
            "555 556 4445 4455 4555 5555 5556 5566 5666 6666")
        check(true, true, true, "1 2 12 22 23 33 223 233 333 3313 2333s 3333s 33133s 23333s " +
            "33333s 331333s 233333s 333333s 3313333s 2333333s 3333333s 33133333s 23333333s 33333333s")
    }
}
