package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.os.Looper
import android.view.View.MeasureSpec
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
class LogToolTest {
    private val id = UUID.fromString("3b9d5e27-6c41-4f8a-a2d0-7e5f1c8b4a96")

    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()

    private fun decode(tail: String) = LogReadRequest(LogReadRequest.START, id).decode(
        """{"version":1,"type":"logs_read_ack","requestId":"$id",$tail}""".toByteArray())

    private fun part(text: String = "", cursor: String = "1:5", state: String = "running", exit: String = "null",
                     skipped: Boolean = false, more: Boolean = false, name: String = "Lint") =
        """"status":"ok","data":{"project":"Scratch","run":{"name":"$name","kind":"task","state":"$state",""" +
            """"exitCode":$exit,"seconds":2},"cursor":"$cursor","text":"$text","skipped":$skipped,"more":$more}"""

    @Test fun matchesTheContractFixtures() {
        val request = LogReadRequest(LogReadRequest.START, id)
        assertEquals(fixture("logs_read").filterNot(Char::isWhitespace), request.encode().decodeToString())
        assertEquals(DevOutcome.Reply(LogReply.Part(LogPart("ShieldBreaker",
            LastRun("Lint", TaskKind.TASK, RunState.RUNNING, null, 0), "1:18", "Checking\n3 done\n", false, false))),
            request.decode(fixture("logs_read_ack").toByteArray()))
        assertEquals(DevOutcome.Reply(LogReply.NoRun), decode(""""status":"no_run""""))
        assertEquals(DevOutcome.Reply(LogReply.NoProject), decode(""""status":"no_project""""))
        assertEquals(DevOutcome.Blocked, decode(""""status":"blocked""""))
    }

    @Test fun rejectsRepliesOutsideTheContract() {
        assertNotNull(decode(part("a\\tb\\n")))
        for (tail in listOf(
            """"status":"ok"""", """"status":"no_run","data":{}""", """"status":"failed"""",
            part("\\u001b[31m"), part("\\r\\n"), part("\\u0085"), part(cursor = "1"), part(cursor = "1:-1"),
            part(cursor = "01:1"), part(cursor = "1:1\\n"), part(cursor = "1:9999999999999999999"),
            part(state = "failed"), part(state = "running", exit = "0"), part(name = "a/b"),
            part().replace(""""skipped":false""", """"skipped":0"""),
            part().replace(""","more":false""", ""), part().replace(""""more":false""", """"more":false,"path":"x""""),
            part("x".repeat(LogReadRequest.MAX_REPLY_BYTES))
        )) assertNull(tail.take(200), decode(tail))
    }

    private class Screen(val controller: ActivityController<MainActivity>, val menu: DevMenu, val queue: DevQueue)

    private val dialog get() = ShadowAlertDialog.getLatestAlertDialog()

    private fun idle(millis: Long = 0) = shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(millis))

    /** Answers the queued request and returns the position that it asked for. */
    private fun Screen.answer(tail: String): String {
        val call = requireNotNull(queue.take())
        val sent = call.encode().decodeToString()
        val requestId = Regex("\"requestId\":\"([^\"]+)\"").find(sent)!!.groupValues[1]
        val reply = """{"version":1,"type":"logs_read_ack","requestId":"$requestId",$tail}"""
        requireNotNull(call.decode(reply.toByteArray())) { reply }()
        idle()
        return Regex("\"cursor\":\"([^\"]+)\"").find(sent)!!.groupValues[1]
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
        LogTool.open(menu)
        assertEquals("0:0", answer(tail))
        return dialog
    }

    private fun views(dialog: AlertDialog): Pair<String, String> {
        val content = shadowOf(dialog).view as LinearLayout
        val output = (content.getChildAt(1) as ScrollView).getChildAt(0) as TextView
        return (content.getChildAt(0) as TextView).text.toString() to output.text.toString()
    }

    @Test fun theMenuOffersTheTool() {
        assertTrue(LogTool in DevMenu.TOOLS)
    }

    @Test fun followsARunUntilItEnds() = withScreen {
        val dialog = open(part("one\\n", "4:4"))
        assertEquals("Lint · Scratch", shadowOf(dialog).title.toString())
        assertEquals("Running for 2 s." to "one", views(dialog))
        // Robolectric counts the frames of the button that opened the dialog as time, so there is some room here.
        idle(500)
        assertNull(queue.take())
        idle(500)
        assertEquals("4:4", answer(part("two", "4:7")))
        assertEquals("one\ntwo", views(dialog).second)
        idle(1_000)
        assertEquals("4:7", answer(part("", "4:7")))
        assertEquals("one\ntwo", views(dialog).second)
        idle(1_000)
        // The rest of a long output follows without waiting, also after the run ended.
        answer(part(" three", "4:13", "failed", "3", more = true))
        assertEquals("4:13", answer(part("\\nend\\n", "4:18", "failed", "3")))
        assertEquals("Failed after 2 s. Exit code 3." to "one\ntwo three\nend", views(dialog))
        assertSame(dialog, this@LogToolTest.dialog)
        idle(60_000)
        assertNull(queue.take())
    }

    @Test fun marksMissingOutputAndStartsOverForANewRun() = withScreen {
        val dialog = open(part("tail", "1:9", skipped = true))
        val marker = controller.get().getString(R.string.log_skipped)
        assertEquals("$marker\ntail", views(dialog).second)
        idle(1_000)
        answer(part("later", "1:90", skipped = true))
        assertEquals("$marker\ntail\n$marker\nlater", views(dialog).second)
        idle(1_000)
        answer(part("fresh", "2:5", name = "Pack"))
        assertEquals("fresh", views(dialog).second)
        assertEquals("Pack · Scratch", shadowOf(dialog).title.toString())
    }

    @Test fun keepsOnlyTheEndOfALongOutput() = withScreen {
        val line = "0123456789".repeat(9) + "\\n"
        val dialog = open(part(line.repeat(60), "1:1", more = true))
        for (i in 2..8) answer(part(line.repeat(60), "1:$i", more = i < 8))
        idle()
        val text = views(dialog).second
        assertTrue("${text.length}", text.length in 23_000..24_000)
        assertTrue(text.split("\n").all { it.length == 90 })
    }

    @Test fun scrollsWithNewOutputOnlyWhileTheReaderIsAtTheEnd() = withScreen {
        val dialog = open(part("line\\n".repeat(200), "1:1"))
        val scroll = (shadowOf(dialog).view as LinearLayout).getChildAt(1) as ScrollView
        val output = scroll.getChildAt(0) as TextView
        fun layout() {
            // Robolectric doesn't lay the dialog out by itself.
            scroll.measure(MeasureSpec.makeMeasureSpec(600, MeasureSpec.EXACTLY),
                MeasureSpec.makeMeasureSpec(300, MeasureSpec.EXACTLY))
            scroll.layout(0, 0, 600, 300)
        }
        fun atEnd() = scroll.scrollY + scroll.height - scroll.paddingTop - scroll.paddingBottom == output.height
        layout()
        assertTrue(output.height > 300)
        assertTrue(atEnd())
        idle(1_000)
        answer(part("more\\n".repeat(50), "1:2"))
        layout()
        assertTrue(atEnd())
        scroll.scrollTo(0, 100)
        idle(1_000)
        answer(part("unread\\n".repeat(50), "1:3"))
        layout()
        assertEquals(100, scroll.scrollY)
        scroll.scrollTo(0, output.height)
        idle(1_000)
        answer(part("read\\n".repeat(50), "1:4"))
        layout()
        assertTrue(atEnd())
    }

    @Test fun explainsMissingRunsProjectsAndGrants() = withScreen {
        for ((status, message) in listOf("no_run" to R.string.log_none, "no_project" to R.string.task_no_project,
            "blocked" to R.string.dev_blocked)) {
            open(""""status":"$status"""")
            assertEquals(controller.get().getString(message), shadowOf(dialog).message.toString())
        }
        assertEquals(controller.get().getString(R.string.log_empty), views(open(part())).second)
    }

    @Test fun aRevokedGrantReplacesTheOutput() = withScreen {
        val output = open(part("secret"))
        idle(1_000)
        answer(""""status":"blocked"""")
        assertFalse(output.isShowing)
        assertEquals(controller.get().getString(R.string.dev_blocked), shadowOf(dialog).message.toString())
        idle(60_000)
        assertNull(queue.take())
    }

    @Test fun aLostSelectionKeepsTheTextAndStops() = withScreen {
        val dialog = open(part("text"))
        idle(1_000)
        answer(""""status":"no_run"""")
        assertTrue(dialog.isShowing)
        idle(60_000)
        assertNull(queue.take())
    }

    @Test fun closingLosingTheConnectionAndStoppingEndTheRequests() = withScreen {
        open(part("a")).getButton(AlertDialog.BUTTON_POSITIVE).performClick()
        idle(60_000)
        assertNull(queue.take())

        val inFlight = open(part("a"))
        idle(1_000)
        inFlight.cancel()
        answer(part("late"))
        assertFalse(inFlight.isShowing)
        idle(60_000)
        assertNull(queue.take())

        open(part("a"))
        controller.pause().stop()
        idle(60_000)
        assertFalse(dialog.isShowing)
        assertNull(queue.take())
    }

    @Test fun aLostConnectionClosesTheDialog() = withScreen {
        val dialog = open(part("a"))
        menu.detach()
        val next = DevQueue()
        menu.attach(next)
        idle(60_000)
        assertFalse(dialog.isShowing)
        assertNull(next.take())
    }
}
