package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.graphics.Rect
import android.os.Looper
import android.view.View
import android.view.View.MeasureSpec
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
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowAlertDialog
import java.time.Duration
import java.util.UUID

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35], qualifiers = "w960dp-h600dp-land-xhdpi")
class AgentApprovalDialogTest {
    private val id = UUID.fromString("6a1f3c82-9d4b-4e07-b5a1-3c8e2f9d7b64")

    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()

    private fun decode(tail: String) = AgentApprovalRequest("Codex", 1, id).decode(
        """{"version":1,"type":"agent_approval_ack","requestId":"$id",$tail}""".toByteArray())

    private fun approval(number: Long = 7, title: String = "Run ls", detail: String = "Command:\\n    ls",
                         seconds: Int = 300) =
        """{"id":$number,"title":"$title","detail":"$detail","seconds":$seconds}"""

    private fun ok(approval: String = approval(), waiting: Int = 1) =
        """"status":"ok","data":{"agent":"Codex","approval":$approval,"waiting":$waiting}"""

    @Test fun matchesTheContractFixtures() {
        val request = AgentApprovalRequest("Codex", 1, id)
        assertEquals(fixture("agent_approval").filterNot(Char::isWhitespace), request.encode().decodeToString())
        assertEquals(DevOutcome.Reply(AgentApprovalReply.State(AgentApproval(1, "Run git push",
            "Command:\n    git push\nAgent's reason (text of the agent, not a part of the command):\n" +
                "    Publish the branch", 300), 1)),
            request.decode(fixture("agent_approval_ack").toByteArray()))
        assertEquals(DevOutcome.Reply(AgentApprovalReply.State(null, 0)), decode(ok("null", 0)))
        assertEquals(DevOutcome.Reply(AgentApprovalReply.Gone), decode(""""status":"gone""""))
        assertEquals(DevOutcome.Reply(AgentApprovalReply.NoProject), decode(""""status":"no_project""""))
        assertEquals(DevOutcome.Blocked, decode(""""status":"blocked""""))

        val answer = AgentAnswerRequest(1, 1, true, UUID.fromString("f2b8d4a7-1c6e-4a95-8d30-7e5b9c1a4f28"))
        assertEquals(fixture("agent_answer").filterNot(Char::isWhitespace), answer.encode().decodeToString())
        assertEquals(DevOutcome.Reply(AgentAnswerReply.ANSWERED),
            answer.decode(fixture("agent_answer_ack").toByteArray()))
        assertTrue(""""decision":"decline"""" in AgentAnswerRequest(1, 2, false, id).encode().decodeToString())
        fun answered(tail: String) = AgentAnswerRequest(1, 1, false, id).decode(
            """{"version":1,"type":"agent_answer_ack","requestId":"$id",$tail}""".toByteArray())
        for (reply in AgentAnswerReply.entries)
            assertEquals(DevOutcome.Reply(reply), answered(""""status":"${reply.wire}""""))
        assertNull(answered(""""status":"answered","data":{}"""))
        assertNull(answered(""""status":"ok""""))
    }

    @Test fun rejectsRepliesOutsideTheContractAndTextThatAScreenWouldHide() {
        assertNotNull(decode(ok(approval(detail = "a\\tb\\n é 漢 😀 \\\\u202E"))))
        for (tail in listOf(
            """"status":"ok"""", """"status":"gone","data":{}""", """"status":"answered"""",
            ok("null"), ok(waiting = 0), ok(waiting = 9), ok("1"), ok().replace("Codex", "Claude"),
            ok().replace(""","waiting":1""", ""), ok(approval(number = 0)), ok(approval(seconds = 301)),
            ok(approval(seconds = -1)), ok(approval(title = "")), ok(approval(title = "a\\nb")),
            ok(approval(detail = "")), ok(approval(detail = "   ")), ok(approval(detail = "a\\r")),
            ok(approval(detail = "\\u001b[2J")), ok(approval(detail = "a\\u202Eb")),
            ok(approval(detail = "a\\u200Bb")), ok(approval(detail = "a\\u2028b")),
            ok(approval(detail = "a\\uDB40\\uDC41")), ok(approval(title = "a\\u2066b")),
            ok(approval().replace("}", ""","all":true}""")),
            ok(approval(detail = "x".repeat(AgentApprovalRequest.MAX_REPLY_BYTES)))
        )) assertNull(tail.take(200), decode(tail))
    }

    private class Screen(val menu: DevMenu, val queue: DevQueue) {
        var returned = 0
    }

    private val dialog get() = ShadowAlertDialog.getLatestAlertDialog()

    private fun idle(millis: Long = 0) = shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(millis))

    private fun withScreen(test: Screen.() -> Unit) {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val menu = DevMenu(Button(controller.get()), emptyList())
            val queue = DevQueue()
            menu.attach(queue)
            Screen(menu, queue).test()
        }
    }

    private fun Screen.open(): AlertDialog {
        AgentApprovalDialog(menu, "Scratch", "Codex", 1) { returned++ }.show()
        idle()
        return dialog
    }

    /** Answers the queued request and returns what was sent. */
    private fun Screen.answer(tail: String, type: String = "agent_approval"): String {
        val call = requireNotNull(queue.take()) { "No request" }
        val sent = call.encode().decodeToString()
        assertTrue(sent, """"type":"$type"""" in sent)
        val requestId = Regex("\"requestId\":\"([^\"]+)\"").find(sent)!!.groupValues[1]
        val reply = """{"version":1,"type":"${type}_ack","requestId":"$requestId",$tail}"""
        requireNotNull(call.decode(reply.toByteArray())) { reply }()
        idle()
        return sent
    }

    private fun content(dialog: AlertDialog) = shadowOf(dialog).view as LinearLayout
    private fun status(dialog: AlertDialog) = (content(dialog).getChildAt(0) as TextView).text.toString()
    private fun heading(dialog: AlertDialog) = (content(dialog).getChildAt(1) as TextView).text.toString()
    private fun scroll(dialog: AlertDialog) = content(dialog).getChildAt(2) as ScrollView
    private fun detail(dialog: AlertDialog) = scroll(dialog).getChildAt(0) as TextView
    private fun allow(dialog: AlertDialog) = dialog.getButton(AlertDialog.BUTTON_POSITIVE)
    private fun decline(dialog: AlertDialog) = dialog.getButton(AlertDialog.BUTTON_NEGATIVE)
    private fun later(dialog: AlertDialog) = dialog.getButton(AlertDialog.BUTTON_NEUTRAL)

    /** Lays out the whole window, as the screen of a tablet would. */
    private fun layout(dialog: AlertDialog) {
        val decor = dialog.window!!.decorView
        val screen = decor.resources.displayMetrics
        decor.measure(MeasureSpec.makeMeasureSpec(screen.widthPixels, MeasureSpec.EXACTLY),
            MeasureSpec.makeMeasureSpec(screen.heightPixels, MeasureSpec.EXACTLY))
        decor.layout(0, 0, screen.widthPixels, screen.heightPixels)
        idle()
    }

    private val long = "line\\n".repeat(300) + "the end"

    private fun tap(button: Button) {
        button.performClick()
        idle()
    }

    @Test fun showsTheWholeRequestAndTheTimeThatIsLeft() = withScreen {
        val dialog = open()
        assertEquals("Request · Codex · Scratch", shadowOf(dialog).title.toString())
        assertEquals("Loading…", status(dialog))
        assertFalse(allow(dialog).isEnabled)
        assertFalse(decline(dialog).isEnabled)
        assertTrue(""""session":"1"""" in answer(ok(approval(seconds = 252), waiting = 3)))
        assertEquals("3 requests wait. This is the oldest one. The PC declines this request if no answer " +
            "arrives within 4 min 12 s. Allow works after you have seen the end.", status(dialog))
        // Each line is held in stored order, so right-to-left letters move nothing.
        assertEquals("\u202DRun ls\u202C", heading(dialog))
        assertEquals("\u202DCommand:\u202C\n\u202D    ls\u202C", detail(dialog).text.toString())
        assertEquals(View.TEXT_DIRECTION_LTR, detail(dialog).textDirection)
        assertEquals(android.graphics.Typeface.MONOSPACE, detail(dialog).typeface)
        assertTrue(decline(dialog).isEnabled)
    }

    @Test fun allowWaitsUntilTheEndWasOnTheScreen() = withScreen {
        val dialog = open()
        answer(ok(approval(detail = long)))
        assertFalse(allow(dialog).isEnabled)
        layout(dialog)
        val scroll = scroll(dialog)
        val text = detail(dialog)
        assertTrue("${text.height} ${scroll.height}", scroll.height > 0 && text.height > scroll.height)
        // Nothing cuts the scrolling area, so its end really reaches the screen.
        val area = Rect()
        assertTrue(scroll.getLocalVisibleRect(area))
        assertEquals(scroll.height, area.height())
        assertFalse(allow(dialog).isEnabled)
        tap(allow(dialog))
        assertNull(queue.take())

        val end = text.height - (scroll.height - scroll.paddingTop - scroll.paddingBottom)
        scroll.scrollTo(0, end - 1)
        idle()
        assertFalse(allow(dialog).isEnabled)
        scroll.scrollTo(0, end)
        idle()
        assertTrue(allow(dialog).isEnabled)
        // It was seen, so it stays possible.
        scroll.scrollTo(0, 0)
        idle()
        assertTrue(allow(dialog).isEnabled)
    }

    @Test fun aShortRequestIsSeenWithoutScrolling() = withScreen {
        val dialog = open()
        answer(ok())
        layout(dialog)
        assertTrue(allow(dialog).isEnabled)
    }

    @Test fun anAnswerCarriesTheNumberOfTheRequestOnTheScreenAndIsSentOnce() = withScreen {
        for ((allowed, decision) in listOf(true to "allow", false to "decline")) {
            val before = returned
            val dialog = open()
            answer(ok(approval(number = 42)))
            layout(dialog)
            val button = if (allowed) allow(dialog) else decline(dialog)
            tap(button)
            assertTrue(dialog.isShowing)
            assertFalse(allow(dialog).isEnabled)
            assertFalse(decline(dialog).isEnabled)
            tap(button)
            val sent = answer(""""status":"answered"""", "agent_answer")
            assertTrue(sent, """"session":"1","approval":"42","decision":"$decision"""" in sent)
            assertNull(queue.take())
            assertEquals(before + 1, returned)
        }
    }

    @Test fun laterBackAndATapOutsideSendNothing() = withScreen {
        for (close in listOf<(AlertDialog) -> Unit>({ tap(later(it)) }, { it.cancel(); idle() })) {
            val before = returned
            val dialog = open()
            answer(ok())
            layout(dialog)
            close(dialog)
            assertFalse(dialog.isShowing)
            assertNull(queue.take())
            assertEquals(before + 1, returned)
        }
        // A reply that arrives afterwards changes nothing.
        val dialog = open()
        tap(later(dialog))
        answer(ok())
        assertSame(dialog, this@AgentApprovalDialogTest.dialog)
    }

    @Test fun buttonsIgnoreCoveredTapsAndAllowNeverHasTheFirstFocus() = withScreen {
        val dialog = open()
        answer(ok())
        layout(dialog)
        for (view in listOf(dialog.window!!.decorView, allow(dialog), decline(dialog), later(dialog)))
            assertTrue(view.filterTouchesWhenObscured)
        assertFalse(allow(dialog).hasFocus())
    }

    @Test fun aRequestThatNoLongerWaitsIsExplained() = withScreen {
        val context = menu.context
        fun message() = shadowOf(dialog).message.toString()
        for ((tail, text) in listOf(ok("null", 0) to R.string.agent_approval_none,
            """"status":"gone"""" to R.string.agent_prompt_gone,
            """"status":"no_project"""" to R.string.task_no_project)) {
            val before = returned
            open()
            answer(tail)
            assertEquals(context.getString(text), message())
            tap(dialog.getButton(AlertDialog.BUTTON_POSITIVE))
            assertEquals(before + 1, returned)
        }
        for ((status, text) in listOf("gone" to R.string.agent_approval_gone,
            "no_project" to R.string.task_no_project)) {
            val opened = open()
            answer(ok())
            tap(decline(opened))
            answer(""""status":"$status"""", "agent_answer")
            assertEquals(context.getString(text), message())
        }
    }

    @Test fun withoutTheGrantTheUsualMessageReplacesTheScreen() = withScreen {
        val dialog = open()
        answer(ok())
        tap(decline(dialog))
        answer(""""status":"blocked"""", "agent_answer")
        assertFalse(dialog.isShowing)
        assertEquals(menu.context.getString(R.string.dev_blocked),
            shadowOf(this@AgentApprovalDialogTest.dialog).message.toString())
    }

    @Test fun aBusyMenuDelaysTheReadButNeverRepeatsAnAnswer() = withScreen {
        assertTrue(menu.submit(AgentListRequest()) { })
        val dialog = open()
        requireNotNull(queue.take())
        menu.attach(queue)
        idle(500)
        answer(ok())
        layout(dialog)

        assertTrue(menu.submit(AgentListRequest()) { })
        tap(allow(dialog))
        assertEquals(menu.context.getString(R.string.agent_approval_not_sent), status(dialog))
        assertTrue(allow(dialog).isEnabled)
        assertTrue(decline(dialog).isEnabled)
        requireNotNull(queue.take())
        menu.attach(queue)
        idle(60_000)
        assertNull(queue.take())
        assertEquals(0, returned)
    }

    @Test fun aLostConnectionClosesTheScreenAndSendsNothing() = withScreen {
        val dialog = open()
        answer(ok())
        menu.detach()
        val next = DevQueue()
        menu.attach(next)
        idle(60_000)
        assertFalse(dialog.isShowing)
        assertNull(next.take())
        assertEquals(0, returned)
    }
}
