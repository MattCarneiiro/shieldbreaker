package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.os.Looper
import android.text.Spanned
import android.text.style.ForegroundColorSpan
import android.view.View
import android.view.View.MeasureSpec
import android.widget.Button
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import org.junit.After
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
class AgentSessionDialogTest {
    private val id = UUID.fromString("9b4f2d61-7a3c-4e58-8c1d-2f6a9e0b5c34")

    @After fun forgetDrafts() = AgentPromptForm.drafts.clear()

    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()

    private fun decode(tail: String) = AgentEventsRequest("1:0", id).decode(
        """{"version":1,"type":"agent_events_ack","requestId":"$id",$tail}""".toByteArray())

    private fun event(text: String, kind: String = "message") = """{"kind":"$kind","text":"$text"}"""

    private fun part(vararg events: String, cursor: String = "1:2", session: String = "1",
                     skipped: Boolean = false, more: Boolean = false) =
        """"status":"ok","data":{"agent":"Codex","session":$session,"cursor":"$cursor",""" +
            """"events":[${events.joinToString(",")}],"skipped":$skipped,"more":$more}"""

    @Test fun matchesTheContractFixtures() {
        val request = AgentEventsRequest("1:0", id)
        assertEquals(fixture("agent_events").filterNot(Char::isWhitespace), request.encode().decodeToString())
        assertEquals(DevOutcome.Reply(AgentEventsReply.Part(AgentEventsPart("Codex", 1, "1:2", listOf(
            AgentEventLine(AgentEventKind.PROMPT, "Fix the failing test."),
            AgentEventLine(AgentEventKind.MESSAGE,
                "The parser drops the last line.\nI changed one condition.")), false, false))),
            request.decode(fixture("agent_events_ack").toByteArray()))
        assertEquals(DevOutcome.Reply(AgentEventsReply.Gone), decode(""""status":"gone""""))
        assertEquals(DevOutcome.Reply(AgentEventsReply.NoProject), decode(""""status":"no_project""""))
        assertEquals(DevOutcome.Blocked, decode(""""status":"blocked""""))
    }

    @Test fun rejectsRepliesOutsideTheContract() {
        assertNotNull(decode(part(event("a\\tb\\n"))))
        for (tail in listOf(
            """"status":"ok"""", """"status":"gone","data":{}""", """"status":"failed"""",
            part(event("")), part(event("\\u001b[31m")), part(event("\\r")), part(event("a", "thought")),
            part("1"), part(event("a").replace("}", ""","at":1}""")), part(session = "0"), part(session = "2"),
            part(cursor = "2:2"), part(cursor = "1"), part(cursor = "1:01"),
            part().replace(""""skipped":false""", """"skipped":0"""), part().replace(""","more":false""", ""),
            part(event("x".repeat(AgentEventsRequest.MAX_REPLY_BYTES)))
        )) assertNull(tail.take(200), decode(tail))
    }

    private class Screen(val controller: ActivityController<MainActivity>, val menu: DevMenu, val queue: DevQueue)

    private val dialog get() = ShadowAlertDialog.getLatestAlertDialog()

    private fun idle(millis: Long = 0) = shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(millis))

    private fun withScreen(test: Screen.() -> Unit) {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val menu = DevMenu(Button(controller.get()), emptyList())
            val queue = DevQueue()
            menu.attach(queue)
            Screen(controller, menu, queue).test()
        }
    }

    /** Answers the queued request and returns what was sent. */
    private fun Screen.answer(tail: String, type: String = "agent_events"): String {
        val call = requireNotNull(queue.take()) { "No request" }
        val sent = call.encode().decodeToString()
        assertTrue(sent, """"type":"$type"""" in sent)
        val requestId = Regex("\"requestId\":\"([^\"]+)\"").find(sent)!!.groupValues[1]
        val reply = """{"version":1,"type":"${type}_ack","requestId":"$requestId",$tail}"""
        requireNotNull(call.decode(reply.toByteArray())) { reply }()
        idle()
        return sent
    }

    private fun Screen.open(): AlertDialog {
        AgentSessionDialog(menu, "Scratch", "Codex", 1).show()
        idle()
        return dialog
    }

    private fun cursor(sent: String) = Regex("\"cursor\":\"([^\"]+)\"").find(sent)!!.groupValues[1]

    private fun content(dialog: AlertDialog) = shadowOf(dialog).view as LinearLayout
    private fun status(dialog: AlertDialog) = content(dialog).getChildAt(0) as TextView
    private fun scroll(dialog: AlertDialog) = content(dialog).getChildAt(1) as ScrollView
    private fun output(dialog: AlertDialog) = scroll(dialog).getChildAt(0) as TextView
    private fun text(dialog: AlertDialog) = output(dialog).text.toString()

    @Test fun showsEveryKindWithItsOwnPrefix() = withScreen {
        val dialog = open()
        assertEquals("Codex · Scratch", shadowOf(dialog).title.toString())
        assertEquals("Loading…", status(dialog).text.toString())
        assertEquals("1:0", cursor(answer(part(event("Do it", "prompt"), event("ls", "activity"),
            event("cat a", "activity"), event("Done"), event("Declined: push", "notice"),
            event("No network", "error"), cursor = "1:6"))))
        assertEquals("You: Do it\n\n› ls\n› cat a\n\nCodex: Done\n\nNote: Declined: push\n\nError: No network",
            text(dialog))
        assertEquals(View.GONE, status(dialog).visibility)
        val spans = (output(dialog).text as Spanned).getSpans(0, 3, ForegroundColorSpan::class.java)
        assertEquals(controller.get().getColor(R.color.lime), spans.single().foregroundColor)
    }

    @Test fun theButtonsStayInPlaceWhileTextArrives() = withScreen {
        val view = content(open())
        fun size(): Pair<Int, Int> {
            view.measure(MeasureSpec.makeMeasureSpec(900, MeasureSpec.AT_MOST),
                MeasureSpec.makeMeasureSpec(1_200, MeasureSpec.AT_MOST))
            return view.measuredWidth to view.measuredHeight
        }
        // The test screen is smaller than these limits.
        val metrics = view.resources.displayMetrics
        val before = size()
        assertTrue("$before", before.first >= minOf(900, metrics.widthPixels))
        answer(part(event("word ".repeat(20).trim())))
        assertEquals(before, size())
    }

    @Test fun followsTheSessionWhileItIsOnScreen() = withScreen {
        val dialog = open()
        answer(part(cursor = "1:0"))
        assertEquals("No events yet.", text(dialog))
        // Drawing also moves the clock on API 24, so the check leaves room.
        idle(500)
        assertNull(queue.take())
        idle(500)
        assertEquals("1:0", cursor(answer(part(event("one"), cursor = "1:1", more = true))))
        // The rest of a long history follows without waiting.
        assertEquals("1:1", cursor(answer(part(event("two"), cursor = "1:2"))))
        idle(1_000)
        assertEquals("1:2", cursor(answer(part(cursor = "1:2"))))
        assertEquals("Codex: one\n\nCodex: two", text(dialog))
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).performClick()
        idle(60_000)
        assertNull(queue.take())
    }

    @Test fun marksMissingEventsAndKeepsOnlyTheEnd() = withScreen {
        val dialog = open()
        answer(part(event("late"), skipped = true))
        assertEquals("[Earlier events are not shown.]\n\nCodex: late", text(dialog))
        val line = "0123456789".repeat(9) + "\\n"
        repeat(7) {
            idle(1_000)
            answer(part(event(line.repeat(20)), event(line.repeat(20)), cursor = "1:${it + 2}", more = it < 6))
        }
        idle()
        assertTrue("${text(dialog).length}", text(dialog).length in 22_900..24_000)
        assertFalse(text(dialog).contains("late"))
    }

    @Test fun aBusyMenuOnlyDelaysTheFirstRead() = withScreen {
        assertTrue(menu.submit(AgentListRequest()) { })
        val dialog = open()
        requireNotNull(queue.take())
        assertNull(queue.take())
        menu.attach(queue)
        idle(1_000)
        answer(part(event("here")))
        assertEquals("Codex: here", text(dialog))
    }

    @Test fun aGoneSessionKeepsTheTextAndStops() = withScreen {
        for ((status, message) in listOf("gone" to R.string.agent_prompt_gone,
            "no_project" to R.string.task_no_project)) {
            val dialog = open()
            answer(part(event("kept")))
            idle(1_000)
            answer(""""status":"$status"""")
            assertEquals(controller.get().getString(message), status(dialog).text.toString())
            assertEquals(View.VISIBLE, status(dialog).visibility)
            assertFalse(dialog.getButton(AlertDialog.BUTTON_NEUTRAL).isEnabled)
            assertEquals("Codex: kept", text(dialog))
            idle(60_000)
            assertNull(queue.take())
        }
    }

    @Test fun aRevokedGrantAndALostConnectionEndTheRequests() = withScreen {
        val blocked = open()
        answer(""""status":"blocked"""")
        assertFalse(blocked.isShowing)
        idle(60_000)
        assertNull(queue.take())

        val lost = open()
        answer(part(event("a")))
        menu.detach()
        val next = DevQueue()
        menu.attach(next)
        idle(60_000)
        assertFalse(lost.isShowing)
        assertNull(next.take())
    }

    @Test fun promptSendsToThisSessionAndReopensTheScreen() = withScreen {
        val first = open()
        answer(part(event("Ready")))
        first.getButton(AlertDialog.BUTTON_NEUTRAL).performClick()
        idle(5_000)
        assertNull(queue.take())
        val form = dialog
        assertEquals("Prompt · Codex · Scratch", shadowOf(form).title.toString())
        val input = ((shadowOf(form).view as ScrollView).getChildAt(0) as LinearLayout).getChildAt(0) as EditText
        input.setText("Again")
        form.getButton(AlertDialog.BUTTON_POSITIVE).performClick()
        idle()
        val sent = answer(""""status":"accepted","data":{"session":1}""", "agent_prompt")
        assertTrue(sent, """"session":"1","text":"Again"""" in sent)
        assertEquals("1:0", cursor(answer(part(event("Ready"), event("Again", "prompt")))))
        assertEquals("Codex: Ready\n\nYou: Again", text(dialog))

        dialog.getButton(AlertDialog.BUTTON_NEUTRAL).performClick()
        idle()
        dialog.getButton(AlertDialog.BUTTON_NEGATIVE).performClick()
        idle()
        assertEquals("Codex · Scratch", shadowOf(dialog).title.toString())
        assertEquals("1:0", cursor(answer(part(event("Ready")))))
    }

    @Test fun scrollsWithNewEventsOnlyWhileTheReaderIsAtTheEnd() = withScreen {
        val dialog = open()
        answer(part(event("line\\n".repeat(200))))
        val scroll = scroll(dialog)
        val output = output(dialog)
        fun layout() {
            // Robolectric doesn't lay the dialog out by itself.
            scroll.measure(MeasureSpec.makeMeasureSpec(600, MeasureSpec.EXACTLY),
                MeasureSpec.makeMeasureSpec(300, MeasureSpec.EXACTLY))
            scroll.layout(0, 0, 600, 300)
        }
        fun atEnd() = scroll.scrollY + scroll.height == output.height
        layout()
        assertTrue(output.height > 300)
        assertTrue(atEnd())
        idle(1_000)
        answer(part(event("more\\n".repeat(50))))
        layout()
        assertTrue(atEnd())
        scroll.scrollTo(0, 100)
        idle(1_000)
        answer(part(event("unread\\n".repeat(50))))
        layout()
        assertEquals(100, scroll.scrollY)
    }
}
