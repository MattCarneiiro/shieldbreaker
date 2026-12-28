package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.os.Looper
import android.widget.Button
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.android.controller.ActivityController
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowAlertDialog
import java.time.Duration
import java.util.UUID

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35])
class ServerToolTest {
    private val id = UUID.fromString("5c0d2f6e-8a1b-4f3a-9d27-3b6e1c4a7f90")

    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()

    private fun decode(tail: String) = ServersStatusRequest(id).decode(
        """{"version":1,"type":"servers_status_ack","requestId":"$id",$tail}""".toByteArray())

    private fun entry(name: String = "Web", state: String = "up", latency: String = "3") =
        """{"name":"$name","state":"$state","latencyMs":$latency}"""

    private fun ok(vararg entries: String) = """"status":"ok","data":{"servers":[${entries.joinToString(",")}]}"""

    @Test fun matchesTheContractFixtures() {
        val request = ServersStatusRequest(id)
        // The fixture is indented. The only spaces inside its strings would be in names, and it has none.
        assertEquals(fixture("servers_status").filterNot(Char::isWhitespace), request.encode().decodeToString())
        assertEquals(DevOutcome.Reply(ServersReply(listOf(
            ServerInfo("Web app", ServerState.UP, 3),
            ServerInfo("API", ServerState.UNHEALTHY, 41),
            ServerInfo("Database", ServerState.DOWN, null)
        ))), request.decode(fixture("servers_status_ack").toByteArray()))
        assertNull(ServersStatusRequest().decode(fixture("servers_status_ack").toByteArray()))
    }

    @Test fun readsAnEmptyListAFailureAndTheLongestList() {
        assertEquals(DevOutcome.Reply(ServersReply(emptyList())), decode(ok()))
        assertEquals(DevOutcome.Reply(ServersReply(null)), decode(""""status":"failed""""))
        val longest = (0..7).map { entry("$it" + "漢".repeat(31), "unhealthy", "${Int.MAX_VALUE}") }
        assertTrue(ok(*longest.toTypedArray()).toByteArray().size > ProbeRequest.MAX_BYTES)
        val reply = decode(ok(*longest.toTypedArray())) as DevOutcome.Reply
        assertEquals(8, reply.value.servers!!.size)
    }

    @Test fun rejectsRepliesOutsideTheContract() {
        for (tail in listOf(
            """"status":"ok"""", """"status":"failed","data":{"servers":[]}""", """"status":"no_servers"""",
            """"status":"ok","data":{}""", """"status":"ok","data":{"servers":{}}""",
            """"status":"ok","data":{"servers":[],"host":"pc"}""", """"status":"ok","data":{"servers":["Web"]}""",
            ok("""{"name":"Web","state":"up"}"""),
            ok("""{"name":"Web","state":"up","latencyMs":3,"port":80}"""),
            ok(entry(state = "down")), ok(entry(latency = "null")), ok(entry(latency = "-1")),
            ok(entry(latency = "1.5")), ok(entry(latency = "\"3\"")), ok(entry(latency = "2147483648")),
            ok(entry(state = "starting")), ok(entry(name = "")), ok(entry(name = "a/b")),
            ok(entry(name = "x".repeat(33))), ok(entry(), entry()),
            ok(*(0..8).map { entry("S$it") }.toTypedArray()),
            ok(entry()) + " ".repeat(ServersStatusRequest.MAX_REPLY_BYTES)
        )) assertNull(tail.take(120), decode(tail))
    }

    private class Screen(val controller: ActivityController<MainActivity>, val menu: DevMenu, val queue: DevQueue) {
        val button: Button = controller.get().findViewById(R.id.dev_menu)
    }

    private fun idle(seconds: Long = 0) = shadowOf(Looper.getMainLooper()).idleFor(Duration.ofSeconds(seconds))

    private fun answer(call: DevCall<*>?, tail: String) {
        val requestId = Regex("\"requestId\":\"([^\"]+)\"").find(requireNotNull(call).encode().decodeToString())!!
            .groupValues[1]
        val reply = """{"version":1,"type":"servers_status_ack","requestId":"$requestId",$tail}"""
        requireNotNull(call.decode(reply.toByteArray())) { reply }()
        idle()
    }

    /** Uses the Activity's own menu, so that stopping the Activity reaches it. */
    private fun withScreen(test: Screen.() -> Unit) {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val field = MainActivity::class.java.getDeclaredField("devMenu").apply { isAccessible = true }
            val screen = Screen(controller, field.get(controller.get()) as DevMenu, DevQueue())
            screen.menu.attach(screen.queue)
            screen.test()
        }
    }

    private fun Screen.open(tail: String): AlertDialog {
        button.performClick()
        val tools = ShadowAlertDialog.getLatestAlertDialog()
        val index = shadowOf(tools).items.indexOfFirst { it == "Local servers" }
        shadowOf(tools).clickOnItem(index)
        idle()
        answer(queue.take(), tail)
        return ShadowAlertDialog.getLatestAlertDialog()
    }

    private fun rows(dialog: AlertDialog): List<TextView> {
        val list = (shadowOf(dialog).view as ScrollView).getChildAt(0) as LinearLayout
        return (0 until list.childCount).map { list.getChildAt(it) as TextView }
    }

    private fun AlertDialog.tap(which: Int) {
        getButton(which).performClick()
        idle()
    }

    @Test fun showsEachStateAsTextAndRefreshesInPlace() = withScreen {
        val dialog = open(ok(entry(), entry("API", "unhealthy", "41"), entry("DB", "down", "null")))
        val first = rows(dialog)
        assertEquals(listOf("Web\nUp · 3 ms", "API\nUnhealthy · 41 ms", "DB\nDown"), first.map { it.text.toString() })

        idle(4)
        assertNull(queue.take())
        idle(1)
        answer(queue.take(), ok(entry(latency = "5"), entry("API"), entry("DB", "down", "null")))
        assertSame(dialog, ShadowAlertDialog.getLatestAlertDialog())
        assertTrue(dialog.isShowing)
        rows(dialog).forEachIndexed { index, row -> assertSame(first[index], row) }
        assertEquals(listOf("Web\nUp · 5 ms", "API\nUp · 3 ms", "DB\nDown"), first.map { it.text.toString() })

        idle(5)
        assertNotNull(queue.take())
    }

    @Test fun manualRefreshKeepsTheDialogAndSendsOneRequestAtATime() = withScreen {
        val dialog = open(ok(entry()))
        idle(3)
        dialog.tap(AlertDialog.BUTTON_NEUTRAL)
        assertTrue(dialog.isShowing)
        val call = queue.take()
        assertNotNull(call)
        dialog.tap(AlertDialog.BUTTON_NEUTRAL)
        assertNull(queue.take())
        assertTrue(dialog.getButton(AlertDialog.BUTTON_NEUTRAL).isEnabled)
        answer(call, ok(entry(state = "down", latency = "null")))
        assertEquals("Web\nDown", rows(dialog).single().text.toString())
        // The five seconds start again after a manual refresh.
        idle(4)
        assertNull(queue.take())
        idle(1)
        assertNotNull(queue.take())
    }

    @Test fun sendsNothingAfterClosingEvenWithARequestOnItsWay() = withScreen {
        val dialog = open(ok(entry()))
        idle(5)
        val inFlight = queue.take()
        dialog.tap(AlertDialog.BUTTON_POSITIVE)
        assertFalse(dialog.isShowing)
        answer(inFlight, ok(entry(latency = "9")))
        assertSame(dialog, ShadowAlertDialog.getLatestAlertDialog())
        assertFalse(dialog.isShowing)
        idle(60)
        assertNull(queue.take())
        assertTrue(button.isEnabled)
    }

    @Test fun backAlsoStopsTheRefresh() = withScreen {
        val dialog = open(ok(entry()))
        dialog.cancel()
        idle(60)
        assertNull(queue.take())
    }

    @Test fun aLostConnectionClosesTheDialogAndStopsTheRefresh() = withScreen {
        val dialog = open(ok(entry()))
        menu.detach()
        idle()
        assertFalse(dialog.isShowing)
        val next = DevQueue()
        menu.attach(next)
        idle(60)
        assertNull(queue.take())
        assertNull(next.take())
    }

    @Test fun stoppingTheActivityClosesTheDialogAndStopsTheRefresh() = withScreen {
        val dialog = open(ok(entry()))
        controller.pause().stop()
        idle(60)
        assertFalse(dialog.isShowing)
        assertNull(queue.take())
    }

    @Test fun explainsAnEmptyListAndAFailedCheck() = withScreen {
        val dialog = open(ok())
        assertEquals(controller.get().getString(R.string.servers_empty), rows(dialog).single().text.toString())
        idle(5)
        answer(queue.take(), """"status":"failed"""")
        assertEquals(controller.get().getString(R.string.servers_failed), rows(dialog).single().text.toString())
        idle(5)
        answer(queue.take(), ok(entry(), entry("API")))
        assertEquals(2, rows(dialog).size)
    }
}
