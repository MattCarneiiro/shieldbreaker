package io.github.mattcarneiiro.shieldbreaker

import android.content.Context
import android.os.Looper
import android.view.View
import android.view.ViewGroup
import android.view.inputmethod.InputMethodManager
import android.widget.EditText
import android.widget.ListView
import android.widget.TextView
import java.time.Duration
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35], qualifiers = "w600dp-h960dp-port-xhdpi")
class ProgramsScreenTest {
    private val queue = SmallRequests()
    private lateinit var activity: MainActivity
    private val apps = listOf("Álbum de fotos", "Calculator", "Mail", "My album")

    private fun use(connected: Boolean = true, test: () -> Unit) =
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            activity = controller.get()
            if (connected) {
                activity.remote.attach(RemoteActions())
                activity.programs.attach(queue)
            }
            activity.tap(R.id.open_programs)
            test()
        }

    private fun idle(millis: Long = 0) = shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(millis))

    /** What the PC gets next, as words. It answers with the status and the data. */
    private fun answer(status: String = "ok", data: String? = null): String? {
        val call = queue.take() ?: return null
        val sent = call.encode().decodeToString()
        fun value(name: String) = Regex("\"$name\":\"([^\"]*)\"").find(sent)?.groupValues?.get(1)
        requireNotNull(call.decode(("""{"version":1,"type":"${value("type")}_ack","requestId":"${value("requestId")}",""" +
            """"status":"$status"""" + (if (data == null) "}" else ""","data":$data}""")).toByteArray()))()
        idle()
        return "${value("type")!!.removePrefix("programs_")} ${value("from") ?: value("id")}"
    }

    private fun id(name: String) = "%016x".format(name.hashCode().toLong() and 0xffffffffL)

    private fun page(names: List<String>, from: Int = 0, count: Int = names.size - from, version: Char = 'a') =
        """{"version":"${"$version".repeat(16)}","total":${names.size},"from":$from,"programs":[""" +
            names.subList(from, from + count).joinToString(",") { """{"id":"${id(it)}","name":"$it"}""" } + "]}"

    private fun read(names: List<String> = apps, version: Char = 'a') {
        assertEquals("list 0", answer(data = page(names, version = version)))
    }

    private fun <T : View> view(id: Int) = activity.findViewById<T>(id)
    private val field get() = view<EditText>(R.id.programs_search)
    private val list get() = view<ListView>(R.id.programs_list)
    private val bar get() = view<TextView>(R.id.action_result).text.toString()
    private fun text(id: Int, vararg parts: Any) = activity.getString(id, *parts)

    /** What the screen says above the list. */
    private fun said(): String? = view<TextView>(R.id.programs_message).let {
        if ((it.parent as View).visibility == View.VISIBLE) it.text.toString() else null
    }

    private fun ViewGroup.children() = (0 until childCount).map { getChildAt(it) }

    private fun rowsOf(grid: View) = (grid as ViewGroup).children().filterIsInstance<ProgramRow>()
        .filter { it.visibility == View.VISIBLE }

    /** Headings and names, in the order of the list, off the screen too. */
    private fun lines(): List<String> = (0 until list.adapter.count).flatMap { position ->
        val line = list.adapter.getView(position, null, list)
        if (line is TextView) listOf("# ${line.text}") else rowsOf(line).map { it.entry!!.program.name }
    }

    private fun row(name: String): ProgramRow {
        idle()
        return list.children().filterIsInstance<ShardGrid>().flatMap(::rowsOf).first { it.entry!!.program.name == name }
    }

    private fun tap(name: String) {
        row(name).performClick()
        idle()
    }

    private val hint get() = "# " + text(R.string.programs_pin_hint)
    private val all get() = "# " + text(R.string.programs_all)
    private val pinned get() = "# " + text(R.string.programs_pinned)
    private val found get() = "# " + text(R.string.programs_found)
    private fun saved() = RuntimeEnvironment.getApplication().getSharedPreferences("programs", Context.MODE_PRIVATE)

    @Test fun opensFromHomeAndControlAndGoesBackThere() = use {
        assertEquals("Programs", view<TextView>(R.id.deck_title).text)
        activity.tap(R.id.back_to_deck)
        assertEquals(View.VISIBLE, view<View>(R.id.deck).visibility)
        activity.tap(R.id.place_control)
        activity.tap(R.id.control_programs)
        assertEquals(View.VISIBLE, view<View>(R.id.programs_screen).visibility)
        activity.tap(R.id.back_to_deck)
        assertEquals(View.VISIBLE, view<View>(R.id.control_screen).visibility)
    }

    @Test fun waitsForThePcAndReadsTheListInPages() = use {
        assertEquals(text(R.string.programs_loading), said())
        assertEquals("list 0", answer("loading"))
        assertNull("It waits before it asks again", queue.take())
        idle(700)
        assertEquals("list 0", answer(data = page(apps, count = 3)))
        assertEquals(text(R.string.programs_loading), said())
        assertEquals("list 3", answer(data = page(apps, from = 3)))
        assertNull(said())
        assertEquals(listOf(hint, all, "Álbum de fotos", "Calculator", "Mail", "My album"), lines())
    }

    @Test fun keepsTheListUntilThePcHasANewOne() = use {
        read()
        activity.tap(R.id.back_to_deck)
        activity.tap(R.id.open_programs)
        assertNull("The old list shows at once", said())
        assertEquals("list 0", answer(data = page(apps, count = 2)))
        assertNull("The same list needs no more pages", queue.take())

        activity.tap(R.id.back_to_deck)
        activity.tap(R.id.open_programs)
        answer(data = page(listOf("Notes", "Paint"), count = 1, version = 'b'))
        // The list of the PC changed between the two pages.
        answer(data = page(listOf("Notes", "Paint"), from = 1, version = 'c'))
        read(listOf("Paint"), version = 'c')
        assertEquals(listOf(hint, all, "Paint"), lines())
    }

    @Test fun eachStateHasItsOwnWords() = use {
        answer("failed")
        assertEquals(text(R.string.programs_failed), said())
        view<View>(R.id.programs_action).performClick()
        read(emptyList())
        assertEquals(text(R.string.programs_empty), said())
        assertEquals(emptyList<String>(), lines())
    }

    @Test fun searchesWithoutAccentsAndCapitals() = use {
        read()
        val clear = view<View>(R.id.programs_clear)
        assertEquals(View.GONE, clear.visibility)
        field.setText("ALB")
        assertEquals(listOf(found, "Álbum de fotos", "My album"), lines())
        field.setText("zzz")
        assertEquals(emptyList<String>(), lines())
        assertEquals(text(R.string.programs_no_match, "zzz"), said())
        clear.performClick()
        assertEquals("", field.text.toString())
        assertNull(said())
        field.setText("mail")
        activity.tap(R.id.back_to_deck)
        assertEquals("Leaving forgets the search", "", field.text.toString())
    }

    @Test fun pinsStayOnTheTabletAndAGoneOneIsDimmed() = use {
        read()
        assertTrue(row("Mail").performLongClick())
        assertEquals(listOf(pinned, "Mail", all, "Álbum de fotos", "Calculator", "Mail", "My album"), lines())
        assertEquals(mapOf(id("Mail") to "Mail"), saved().all)
        // The same for someone who can't hold a finger on it.
        assertTrue(row("Calculator").performAccessibilityAction(R.id.programs_pin_action, null))
        assertEquals(listOf(pinned, "Calculator", "Mail"), lines().take(3))
        field.setText("mail")
        assertEquals("A search shows each one once", listOf(pinned, "Mail"), lines())
        field.setText("")

        activity.tap(R.id.back_to_deck)
        activity.tap(R.id.open_programs)
        read(listOf("Calculator", "Notes"), version = 'b')
        assertEquals(listOf(pinned, "Calculator", "Mail", all, "Calculator", "Notes"), lines())
        val gone = row("Mail")
        assertTrue(gone.blocked)
        assertEquals(text(R.string.programs_gone_state, "Mail"), gone.contentDescription)
        tap("Mail")
        assertTrue(bar, bar.contains(text(R.string.programs_gone, "Mail")))
        assertNull("The PC is not asked for it", queue.take())
        assertTrue(row("Mail").performLongClick())
        assertEquals(mapOf(id("Calculator") to "Calculator"), saved().all)
    }

    @Test fun opensOneProgramAtATimeAndPutsTheKeyboardAway() = use {
        read()
        val keyboard = shadowOf(activity.getSystemService(InputMethodManager::class.java))
        field.requestFocus()
        activity.getSystemService(InputMethodManager::class.java).showSoftInput(field, 0)
        assertTrue(keyboard.isSoftInputVisible)
        tap("Mail")
        tap("Calculator")
        assertFalse(keyboard.isSoftInputVisible)
        assertEquals("open ${id("Mail")}", answer("opened"))
        assertNull(queue.take())
        assertTrue(bar, bar.contains(text(R.string.programs_opened, "Mail")))
        tap("Calculator")
        assertEquals("open ${id("Calculator")}", answer("failed"))
        assertTrue(bar, bar.contains(text(R.string.programs_failed_open, "Calculator")))
        tap("Mail")
        answer("locked")
        assertTrue(bar, bar.contains(text(R.string.programs_locked, "Mail")))
    }

    @Test fun aProgramThatThePcNoLongerHasMakesItReadTheListAgain() = use {
        read()
        tap("Mail")
        answer("unknown")
        assertTrue(bar, bar.contains(text(R.string.programs_read_again)))
        read(listOf("Calculator"), version = 'b')
        assertEquals(listOf(hint, all, "Calculator"), lines())
    }

    @Test fun aMissingPermissionShowsALockUntilThePcAccepts() = use {
        saved().edit().putString(id("Mail"), "Mail").apply()
        answer("blocked")
        val doors = listOf(R.id.open_programs, R.id.control_programs).map { view<ShardButton>(it) }
        assertTrue(doors.all { it.blocked })
        assertEquals(text(R.string.programs_blocked), said())
        assertEquals(ProgramState.BLOCKED, row("Mail").entry!!.state)
        tap("Mail")
        assertTrue(bar, bar.contains("app.open"))
        assertNull(queue.take())

        activity.programs.granted("app.open")
        read()
        idle(500)
        assertTrue(doors.none { it.blocked })
        assertNull(said())
        assertEquals("The old refusal is gone", View.GONE, view<View>(R.id.action_result).visibility)

        tap("Mail")
        answer("blocked")
        assertTrue(doors.all { it.blocked })
        assertEquals(ProgramState.BLOCKED, row("Mail").entry!!.state)
    }

    @Test fun backStillLeadsToControlAfterTheTabletTurned() {
        for (door in listOf(R.id.control_programs, R.id.control_input)) {
            Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
                controller.get().tap(R.id.place_control)
                controller.get().tap(door)
                controller.recreate()
                activity = controller.get()
                activity.tap(R.id.back_to_deck)
                assertTrue(view<View>(R.id.control_screen).isShown)
            }
        }
    }

    @Test fun withoutAConnectionOnlyThePinnedShow() {
        saved().edit().putString(id("Mail"), "Mail").apply()
        use(connected = false) {
            assertEquals(text(R.string.not_connected), said())
            assertEquals(text(R.string.connect), view<TextView>(R.id.programs_action).text.toString())
            assertEquals(listOf(pinned, "Mail"), lines())
            assertEquals(ProgramState.AWAY, row("Mail").entry!!.state)
            tap("Mail")
            assertTrue(bar, bar.contains(text(R.string.not_connected)))
            assertTrue(queue.isEmpty)
        }
    }

    @Test fun aConnectionThatEndsSaysToLookAtThePc() = use {
        read()
        tap("Mail")
        activity.programs.detach()
        assertTrue(bar, bar.contains(text(R.string.programs_unsure, "Mail")))
        assertEquals(text(R.string.not_connected), said())
    }

    @Test fun hundredsOfProgramsMakeOnlyTheRowsOnTheScreen() = use {
        val names = List(300) { "Program %03d".format(it) }
        answer(data = page(names, count = 200))
        answer(data = page(names, from = 200))
        idle()
        val made = list.children().filterIsInstance<ShardGrid>().flatMap(::rowsOf)
        assertTrue("${made.size} rows", made.size in 1..60)
        assertEquals(302, lines().size)
    }
}
