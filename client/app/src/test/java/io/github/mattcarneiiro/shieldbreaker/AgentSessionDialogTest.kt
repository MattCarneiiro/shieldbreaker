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
                     skipped: Boolean = false, more: Boolean = false, state: String = "working",
                     turn: String = "null", seconds: Int = 0) =
        """"status":"ok","data":{"agent":"Codex","session":{"id":$session,"state":"$state","lastTurn":$turn,""" +
            """"seconds":$seconds},"cursor":"$cursor","events":[${events.joinToString(",")}],""" +
            """"skipped":$skipped,"more":$more}"""

    @Test fun matchesTheContractFixtures() {
        val request = AgentEventsRequest("1:0", id)
        assertEquals(fixture("agent_events").filterNot(Char::isWhitespace), request.encode().decodeToString())
        assertEquals(DevOutcome.Reply(AgentEventsReply.Part(AgentEventsPart("Codex",
            AgentSessionState(1, AgentRunState.WORKING, null, 0), "1:2", listOf(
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
            part(state = "busy"), part(turn = "\"done\""), part(seconds = -1),
            part().replace(""","seconds":0""", ""), part().replace(""""lastTurn":null,""", ""),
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
    private fun actions(dialog: AlertDialog) = content(dialog).getChildAt(1) as LinearLayout
    private fun scroll(dialog: AlertDialog) = content(dialog).getChildAt(2) as ScrollView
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
        assertEquals("Working for 0 s", status(dialog).text.toString())
        val spans = (output(dialog).text as Spanned).getSpans(0, 3, ForegroundColorSpan::class.java)
        assertEquals(controller.get().getColor(R.color.light), spans.single().foregroundColor)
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
        assertFalse(first.getButton(AlertDialog.BUTTON_NEUTRAL).isEnabled)
        answer(part(event("Ready"), state = "idle"))
        assertTrue(first.getButton(AlertDialog.BUTTON_NEUTRAL).isEnabled)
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
        assertEquals("1:0", cursor(answer(part(event("Ready"), event("Again", "prompt"), state = "idle"))))
        assertEquals("Codex: Ready\n\nYou: Again", text(dialog))

        dialog.getButton(AlertDialog.BUTTON_NEUTRAL).performClick()
        idle()
        dialog.getButton(AlertDialog.BUTTON_NEGATIVE).performClick()
        idle()
        assertEquals("Codex · Scratch", shadowOf(dialog).title.toString())
        assertEquals("1:0", cursor(answer(part(event("Ready")))))
    }

    @Test fun theStateLineSaysWhatTheAgentDoes() = withScreen {
        val dialog = open()
        val button = dialog.getButton(AlertDialog.BUTTON_NEUTRAL)
        for ((tail, line) in listOf(
            part(state = "starting") to "Starting…",
            part(seconds = 12) to "Working for 12 s",
            part(seconds = 75) to "Working for 1 min 15 s",
            part(state = "waiting") to "Waiting for your approval"
        )) {
            answer(tail)
            assertEquals(line, status(dialog).text.toString())
            assertFalse(line, button.isEnabled)
            idle(1_000)
        }
        answer(part(state = "idle", turn = "\"interrupted\""))
        assertEquals("Ready. The latest turn was interrupted.", status(dialog).text.toString())
        assertTrue(button.isEnabled)
        // An idle agent is asked less often.
        idle(2_000)
        assertNull(queue.take())
        idle(1_000)
        answer(part(state = "idle"))
        assertEquals("Ready.", status(dialog).text.toString())
    }

    @Test fun aWaitingSessionOffersItsRequest() = withScreen {
        val dialog = open()
        val button = actions(dialog).getChildAt(1) as Button
        assertEquals("Review request", button.text.toString())
        assertEquals(View.GONE, button.visibility)
        answer(part(state = "waiting"))
        assertEquals(View.VISIBLE, button.visibility)
        idle(1_000)
        answer(part())
        assertEquals(View.GONE, button.visibility)
        idle(1_000)
        answer(part(state = "waiting"))
        button.performClick()
        idle()
        assertFalse(dialog.isShowing)
        assertEquals("Request · Codex · Scratch", shadowOf(this@AgentSessionDialogTest.dialog).title.toString())
        answer(""""status":"gone"""", "agent_approval")
        this@AgentSessionDialogTest.dialog.getButton(AlertDialog.BUTTON_POSITIVE).performClick()
        idle()
        assertEquals("Codex · Scratch", shadowOf(this@AgentSessionDialogTest.dialog).title.toString())
    }

    @Test fun anEndedSessionIsReadOnceAndNotAskedAgain() = withScreen {
        val dialog = open()
        answer(part(event("a"), cursor = "1:1", more = true, state = "ended", turn = "\"failed\""))
        answer(part(event("b"), state = "ended", turn = "\"failed\""))
        assertEquals("The session ended. The latest turn failed.", status(dialog).text.toString())
        assertFalse(dialog.getButton(AlertDialog.BUTTON_NEUTRAL).isEnabled)
        idle(60_000)
        assertNull(queue.take())
    }

    private fun stateReply(session: String) = """"status":"ok","data":{"project":"Scratch","agent":"Codex",""" +
        """"session":$session}"""

    private fun Screen.current() = CurrentSessionOption.open(menu, "Scratch", AgentInfo("Codex", AgentKind.CODEX, true))

    @Test fun matchesTheStateContractFixtures() {
        val request = AgentStateRequest("Codex", UUID.fromString("2d7a5c19-4e63-4b0f-9a2d-8c5f1e7b3a46"))
        assertEquals(fixture("agent_state").filterNot(Char::isWhitespace), request.encode().decodeToString())
        assertEquals(DevOutcome.Reply(AgentStateReply.State("ShieldBreaker",
            AgentSessionState(1, AgentRunState.IDLE, AgentTurnResult.COMPLETED, 12))),
            request.decode(fixture("agent_state_ack").toByteArray()))
        fun decode(tail: String) = AgentStateRequest("Codex", id).decode(
            """{"version":1,"type":"agent_state_ack","requestId":"$id",$tail}""".toByteArray())
        assertEquals(DevOutcome.Reply(AgentStateReply.State("Scratch", null)), decode(stateReply("null")))
        assertEquals(DevOutcome.Reply(AgentStateReply.NotFound), decode(""""status":"not_found""""))
        assertEquals(DevOutcome.Reply(AgentStateReply.NoProject), decode(""""status":"no_project""""))
        for (tail in listOf(""""status":"ok"""", """"status":"not_found","data":{}""", stateReply("1"),
            stateReply("{}"), stateReply("null").replace("Codex", "Claude"),
            stateReply("null").replace(""","session":null""", ""))) assertNull(tail, decode(tail))
    }

    @Test fun theCurrentSessionOpensItsScreenOrOffersANewOne() = withScreen {
        assertTrue(CurrentSessionOption in AgentTool.OPTIONS)
        current()
        answer(stateReply("""{"id":4,"state":"idle","lastTurn":null,"seconds":0}"""), "agent_state")
        assertEquals("Codex · Scratch", shadowOf(dialog).title.toString())
        assertEquals("4:0", cursor(answer(""""status":"gone"""")))

        current()
        answer(stateReply("null"), "agent_state")
        assertEquals("No session of this agent runs in this project.", shadowOf(dialog).message.toString())
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).performClick()
        idle()
        assertEquals("New session · Codex · Scratch", shadowOf(dialog).title.toString())

        for ((status, message) in listOf("not_found" to R.string.agent_prompt_not_found,
            "no_project" to R.string.task_no_project, "blocked" to R.string.dev_blocked)) {
            current()
            answer(""""status":"$status"""", "agent_state")
            assertEquals(controller.get().getString(message), shadowOf(dialog).message.toString())
        }
    }

    private fun stopButton(dialog: AlertDialog) = dialog.getButton(AlertDialog.BUTTON_NEGATIVE)

    private fun tapStop(dialog: AlertDialog) {
        stopButton(dialog).performClick()
        idle()
    }

    private fun assertStop(dialog: AlertDialog, text: String, enabled: Boolean) {
        assertEquals(text, stopButton(dialog).text.toString())
        assertEquals(enabled, stopButton(dialog).isEnabled)
    }

    @Test fun matchesTheCancelContractFixtures() {
        val request = AgentCancelRequest(1, UUID.fromString("c3f8a1d6-5b29-4c74-a0e3-9d6b2f4c8e17"))
        assertEquals(fixture("agent_cancel").filterNot(Char::isWhitespace), request.encode().decodeToString())
        assertEquals(DevOutcome.Reply(CancelReply.REQUESTED),
            request.decode(fixture("agent_cancel_ack").toByteArray()))
        fun decode(tail: String) = AgentCancelRequest(1, id).decode(
            """{"version":1,"type":"agent_cancel_ack","requestId":"$id",$tail}""".toByteArray())
        for (reply in CancelReply.entries) assertEquals(DevOutcome.Reply(reply), decode(""""status":"${reply.wire}""""))
        assertEquals(DevOutcome.Blocked, decode(""""status":"blocked""""))
        assertNull(decode(""""status":"requested","data":{}"""))
        assertNull(decode(""""status":"ok""""))
    }

    @Test fun stopWorksWhileTheAgentWorksAndShowsThatItIsStopping() = withScreen {
        val dialog = open()
        assertStop(dialog, "Stop", false)
        answer(part(state = "starting"))
        assertStop(dialog, "Stop", false)
        idle(1_000)
        answer(part(state = "waiting"))
        assertStop(dialog, "Stop", true)
        idle(1_000)
        answer(part())
        tapStop(dialog)
        assertStop(dialog, "Stopping…", false)
        assertTrue(dialog.isShowing)
        val sent = answer(""""status":"requested"""", "agent_cancel")
        assertTrue(sent, """"session":"1"""" in sent)
        // The state is asked for at once and keeps the button until the turn ended.
        answer(part())
        assertStop(dialog, "Stopping…", false)
        idle(1_000)
        answer(part(state = "idle", turn = "\"interrupted\""))
        assertStop(dialog, "Stop", false)
        idle(3_000)
        answer(part())
        assertStop(dialog, "Stop", true)
    }

    @Test fun aStopWaitsForTheRunningRequest() = withScreen {
        val dialog = open()
        answer(part())
        idle(1_000)
        tapStop(dialog)
        answer(part(more = true))
        assertStop(dialog, "Stopping…", false)
        idle()
        answer(""""status":"requested"""", "agent_cancel")
        answer(part())
    }

    @Test fun aStopNeverReachesALaterTurn() = withScreen {
        val dialog = open()
        answer(part())
        idle(1_000)
        tapStop(dialog)
        answer(part(state = "idle", turn = "\"completed\""))
        assertStop(dialog, "Stop", false)
        idle(3_000)
        answer(part())
        assertStop(dialog, "Stop", true)
        idle(1_000)
        answer(part())
    }

    @Test fun aStopWithoutARunningTurnIsOverAtOnce() = withScreen {
        val dialog = open()
        answer(part())
        for (status in listOf("idle", "gone", "no_project")) {
            tapStop(dialog)
            answer(""""status":"$status"""", "agent_cancel")
            assertStop(dialog, "Stop", true)
            answer(part())
        }
        tapStop(dialog)
        answer(""""status":"requested"""", "agent_cancel")
        answer(""""status":"gone"""")
        assertStop(dialog, "Stop", false)
        idle(60_000)
        assertNull(queue.take())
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
        fun atEnd() = scroll.scrollY + scroll.height - scroll.paddingTop - scroll.paddingBottom == output.height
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
