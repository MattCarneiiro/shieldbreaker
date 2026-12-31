package io.github.mattcarneiiro.shieldbreaker

import android.os.Bundle
import android.os.Looper
import android.view.View
import android.view.ViewGroup
import android.widget.TextView
import java.time.Duration
import java.util.UUID
import org.junit.Assert.*
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.android.controller.ActivityController
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowChoreographer

/** Answers the question that waits, as the PC would. False when the tablet asked nothing. */
internal fun SmallRequests.answer(status: String = "ok", data: String? = pcData()): Boolean {
    val call = take("pc_status") ?: return false
    val sent = call.encode().decodeToString()
    check("\"type\":\"pc_status\"" in sent) { sent }
    val id = Regex("\"requestId\":\"([^\"]+)\"").find(sent)!!.groupValues[1]
    val body = """{"version":1,"type":"pc_status_ack","requestId":"$id","status":"$status"""" +
        data?.let { ""","data":$it""" }.orEmpty() + "}"
    requireNotNull(call.decode(body.toByteArray())) { body }()
    shadowOf(Looper.getMainLooper()).idle()
    return true
}

internal fun cluster(view: View): PcCluster? = view as? PcCluster
    ?: (view as? ViewGroup)?.let { group -> (0 until group.childCount).firstNotNullOfOrNull { cluster(group.getChildAt(it)) } }

internal fun pcData(cpu: Int? = 34, memoryUsed: Long = 9728, diskFree: Long = 212, battery: Int? = null,
                    charging: Boolean = false) = "{" +
    cpu?.let { "\"cpu\":$it," }.orEmpty() +
    "\"memoryUsed\":$memoryUsed,\"memoryTotal\":16384,\"diskFree\":$diskFree,\"diskTotal\":931,\"uptime\":93784" +
    battery?.let { ",\"battery\":$it,\"charging\":$charging" }.orEmpty() + "}"

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35], qualifiers = "w600dp-h960dp-port-xhdpi")
class PcStatusTest {
    private val small = SmallRequests()
    private lateinit var activity: MainActivity

    // Otherwise every idle() runs the animations to their end and moves the clock, and the times here mean nothing.
    @Before fun framesFollowTheClock() {
        ShadowChoreographer.setPaused(true)
        ShadowChoreographer.setFrameDelay(Duration.ofMillis(16))
    }

    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()
    /** Time passes frame by frame, as on a tablet, so that animations run too. */
    private fun idle(millis: Long = 0) {
        val looper = shadowOf(Looper.getMainLooper())
        var left = millis
        do {
            val step = minOf(left, 10L)
            looper.idleFor(Duration.ofMillis(step))
            left -= step
        } while (left > 0)
    }

    private fun use(saved: Bundle? = null, test: (ActivityController<MainActivity>) -> Unit) =
        Robolectric.buildActivity(MainActivity::class.java).run { if (saved == null) setup() else setup(saved) }.use { controller ->
            activity = controller.get()
            test(controller)
        }

    private fun connect() {
        activity.remote.attach(RemoteActions())
        activity.parts.forEach { it.attach(small) }
        idle()
    }

    /** A page of the user with the widget, selected. */
    private fun widgetPage(vararg widgets: DeckWidget) = Bundle().apply {
        putBundle("pages", DeckPages(null, "Home").apply {
            create("Work")
            widgets.forEach(::addWidget)
        }.save())
    }

    private val panel get() = cluster(activity.findViewById(R.id.control_groups))!!
    private val widget get() = cluster(activity.cards)!!
    private fun PcCluster.gauge(meter: PcMeter) = findViewWithTag<PcGauge>(meter)
    private fun PcCluster.said() = createAccessibilityNodeInfo().contentDescription.toString()
    private fun PcCluster.texts(): List<String> {
        fun texts(view: View): List<String> = when {
            view.visibility != View.VISIBLE -> emptyList()
            view is TextView -> listOf(view.text.toString())
            view is ViewGroup -> (0 until view.childCount).flatMap { texts(view.getChildAt(it)) }
            else -> emptyList()
        }
        return texts(this).filter { it.isNotEmpty() }
    }

    @Test fun sendsAndReadsTheSharedExamples() {
        fun compact(json: String) = json.replace(Regex("\\s*\\n\\s*"), "").replace("\": ", "\":")
        val request = PcStatusRequest(UUID.fromString("5b8e2f4a-91c7-4d36-a0b5-6e3c7d19f842"))
        assertEquals(compact(fixture("pc_status")), request.encode().decodeToString())
        assertEquals(DevOutcome.Reply(PcStatusReply(PcLoad(25, 6144, 16384, 200, 931, 93784, 76, true))),
            request.decode(fixture("pc_status_ack").toByteArray()))
    }

    @Test fun readsOnlyWhatTheContractAllows() {
        val id = UUID.randomUUID()
        fun read(status: String, data: String?) = PcStatusRequest(id).decode(
            ("""{"version":1,"type":"pc_status_ack","requestId":"$id","status":"$status"""" +
                data?.let { ""","data":$it""" }.orEmpty() + "}").toByteArray())

        assertNotNull(read("ok", pcData(cpu = null)))
        assertEquals(DevOutcome.Reply(PcStatusReply(null)), read("failed", null))
        assertEquals(DevOutcome.Blocked, read("blocked", null))
        for ((status, data) in listOf("ok" to null, "failed" to pcData(), "done" to null)) assertNull(read(status, data))
        val good = pcData(battery = 50)
        for ((from, to) in listOf(
            "\"cpu\":34" to "\"cpu\":101",
            "\"cpu\":34" to "\"cpu\":-1",
            "\"cpu\":34" to "\"cpu\":\"34\"",
            "\"cpu\":34" to "\"cpu\":null",
            "\"memoryUsed\":9728" to "\"memoryUsed\":16385",
            "\"memoryTotal\":16384" to "\"memoryTotal\":0",
            "\"diskFree\":212" to "\"diskFree\":932",
            "\"diskTotal\":931" to "\"diskTotal\":99999999999999",
            "\"uptime\":93784" to "\"uptime\":-1",
            "\"uptime\":93784," to "",
            "\"battery\":50" to "\"battery\":101",
            "\"charging\":false" to "\"charging\":0",
            ",\"charging\":false" to "",
            "\"battery\":50," to "",
            "\"charging\":false" to "\"charging\":false,\"user\":\"x\""
        )) {
            assertTrue(from, from in good)
            assertNull(to, read("ok", good.replace(from, to)))
        }
    }

    @Test fun asksEveryThreeSecondsOnlyWhileTheValuesAreOnTheScreen() = use {
        connect()
        assertFalse("Home has nothing that shows the PC", small.answer())
        activity.tap(R.id.place_control)
        assertTrue("At once", small.answer())
        idle(2_900)
        assertFalse(small.answer())
        idle(200)
        assertTrue(small.answer())

        activity.tap(R.id.place_home)
        idle(10_000)
        assertFalse(small.answer())
        activity.tap(R.id.place_control)
        assertTrue(small.answer())
        activity.parts.forEach(PcPart::detach)
        idle(10_000)
        assertFalse(small.answer())
    }

    @Test fun panelAndWidgetShareOneReading() = use(widgetPage(DeckWidget.PCLOAD)) {
        connect()
        assertTrue("The page opens with the widget", small.answer(data = pcData(cpu = 12)))
        assertEquals(12, widget.gauge(PcMeter.CPU).value)
        activity.tap(R.id.place_control)
        assertFalse("The panel uses the same reading", small.answer())
        assertEquals(12, panel.gauge(PcMeter.CPU).value)
        idle(3_000)
        assertTrue(small.answer(data = pcData(cpu = 56)))
        assertEquals(56, panel.gauge(PcMeter.CPU).value)
        assertEquals(56, widget.gauge(PcMeter.CPU).value)
        assertFalse("One question at a time", small.answer())
        // Add and Projects show neither.
        activity.tap(R.id.place_add)
        idle(10_000)
        assertFalse(small.answer())
    }

    @Test fun stopsWithTheAppInTheBackground() {
        val reader = PcStatusReader()
        reader.start()
        reader.wanted = true
        reader.attach(small)
        assertTrue(small.answer())
        reader.stop()
        idle(20_000)
        assertFalse(small.answer())
        assertEquals("Old values don't look current", PcState.Reading, reader.state)
        reader.start()
        assertTrue(small.answer())
        assertTrue(reader.state is PcState.Known)
        reader.detach()
        assertEquals(PcState.Offline, reader.state)
    }

    @Test fun showsTheNumbersAndSaysThemInOneSentence() = use {
        activity.tap(R.id.place_control)
        assertEquals("Not connected", panel.said())
        assertEquals(View.GONE, (panel.gauge(PcMeter.BATTERY).parent as View).visibility)
        connect()
        assertEquals("Reading the PC…", panel.said())
        small.answer(data = pcData(battery = 76, charging = true))

        assertEquals(listOf(34, 59, 77, 76), PcMeter.entries.map { panel.gauge(it).value })
        assertEquals(listOf("Processor", "Memory", "9.5 of 16 GB", "Disk", "212 GB free", "Battery", "Charging",
            "PC on for 1 d 2 h"), panel.texts())
        assertEquals("Processor 34 percent. Memory 59 percent, 9.5 of 16 GB. Disk 77 percent, 212 GB free. " +
            "Battery 76 percent, Charging. PC on for 1 d 2 h", panel.said())
        assertEquals("No change is announced by itself", View.ACCESSIBILITY_LIVE_REGION_NONE, panel.accessibilityLiveRegion)
        assertNull(panel.contentDescription)
        assertFalse(panel.isClickable)

        // A PC without a battery, and a first reading without the processor.
        idle(3_000)
        small.answer(data = pcData(cpu = null))
        assertNull(panel.gauge(PcMeter.CPU).value)
        assertEquals(View.GONE, (panel.gauge(PcMeter.BATTERY).parent as View).visibility)
        idle(3_000)
        small.answer("failed", null)
        assertEquals("The PC can't say how it is.", panel.said())
        assertNull(panel.gauge(PcMeter.MEMORY).value)
    }

    @Test fun aLoadAboveNinetyPercentSaysSoWithWordsAndHeat() = use {
        activity.tap(R.id.place_control)
        connect()
        small.answer(data = pcData(cpu = 90, battery = 100))
        for (meter in PcMeter.entries) assertEquals(meter.name, Tone.LIVE, panel.gauge(meter).tone)
        assertFalse("Very busy" in panel.texts())

        idle(3_000)
        small.answer(data = pcData(cpu = 91, memoryUsed = 15_800, diskFree = 40, battery = 100))
        assertEquals(listOf(Tone.HEAT, Tone.HEAT, Tone.HEAT, Tone.LIVE), PcMeter.entries.map { panel.gauge(it).tone })
        for (words in listOf("Very busy", "Almost full")) assertTrue(words, words in panel.texts())
        assertTrue(panel.said().startsWith("Processor 91 percent, Very busy. Memory 96 percent, "))
    }

    @Test fun aBlockedReadingShowsALockAndWaitsLonger() = use {
        activity.tap(R.id.place_control)
        connect()
        small.answer("blocked", null)

        assertTrue(PcMeter.entries.all { panel.gauge(it).locked })
        assertEquals("Allow “See how busy the PC is” in ShieldBreaker on the PC.", panel.said())
        assertTrue(panel.performClick())
        idle()
        val bar = activity.findViewById<TextView>(R.id.action_result)
        assertEquals(View.VISIBLE, bar.visibility)
        assertTrue(bar.text.toString().startsWith("Blocked on the PC\nAllow “See how busy the PC is”"))

        idle(14_900)
        assertFalse("Not every three seconds", small.answer())
        idle(200)
        assertTrue(small.answer())
        assertFalse("The lock leaves when the PC accepts", panel.gauge(PcMeter.CPU).locked)
        assertFalse(panel.isClickable)
        idle(3_000)
        assertTrue(small.answer())
    }

    @Test fun theNumberWalksToTheNewValue() = use {
        activity.tap(R.id.place_control)
        connect()
        small.answer(data = pcData(cpu = 10))
        idle(1_000)
        val gauge = panel.gauge(PcMeter.CPU)
        assertEquals(10f, gauge.shown, .001f)
        idle(2_000)
        small.answer(data = pcData(cpu = 80))
        idle(60)
        assertTrue("${gauge.shown}", gauge.shown > 10f && gauge.shown < 80f)
        idle(1_000)
        assertEquals(80f, gauge.shown, .001f)
    }

    @Test fun theWidgetCanBeOnAnyPageAndShowsProcessorAndMemory() = use(widgetPage(DeckWidget.CLOCK)) {
        activity.pick(DeckWidget.PCLOAD)
        connect()
        assertEquals(2, activity.cards.childCount)
        assertNull(widget.gauge(PcMeter.DISK))
        small.answer(data = pcData(cpu = 95))
        assertEquals(listOf("PC load", "CPU", "High", "RAM"), widget.texts())
        assertEquals("PC load, Processor 95 percent, Very busy. Memory 59 percent", widget.said())

        activity.tap(R.id.edit_page)
        assertTrue(activity.cards.findViewWithTag<View>(WidgetPanel.removeTag(DeckWidget.PCLOAD)).isShown)
        assertEquals("The last values are there after a rebuild", 95, widget.gauge(PcMeter.CPU).value)
        idle(3_000)
        small.answer("blocked", null)
        assertTrue(widget.gauge(PcMeter.MEMORY).locked)
        assertEquals("PC load, Blocked on the PC", widget.said())
        assertTrue(widget.performClick())
        idle()
        assertEquals(View.VISIBLE, activity.findViewById<View>(R.id.action_result).visibility)
    }

    @Test fun theLayoutFileKeepsTheWidget() {
        val pages = DeckPages(null, "Home").apply {
            create("Work")
            DeckWidget.entries.forEach(::addWidget)
        }
        val bytes = requireNotNull(DeckLayoutFile.encode(pages, DeckTheme.ORIGINAL))
        assertTrue("\"pcload\"" in bytes.decodeToString())
        val read = requireNotNull(DeckLayoutFile.decode(bytes, "Home"))
        assertEquals(DeckWidget.entries.toList(), read.pages.widgetsOn(read.pages.pages[1]))
    }
}
