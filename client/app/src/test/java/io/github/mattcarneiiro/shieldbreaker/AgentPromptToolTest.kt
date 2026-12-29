package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.os.Looper
import android.view.View
import android.view.ViewGroup
import android.widget.Button
import android.widget.EditText
import android.widget.TextView
import org.junit.After
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowAlertDialog
import java.util.UUID

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35])
class AgentPromptToolTest {
    private val id = UUID.fromString("5e1c2b7a-9d34-4a86-b1f0-3c8e6a2d4f17")

    @After fun forgetDrafts() = AgentPromptForm.drafts.clear()

    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()

    private fun request() = AgentPromptRequest("Codex", 0, "Fix the failing test.", id)

    private fun decode(tail: String) = request().decode(
        """{"version":1,"type":"agent_prompt_ack","requestId":"$id",$tail}""".toByteArray())

    @Test fun matchesTheContractFixtures() {
        assertEquals(fixture("agent_prompt").filterNot(Char::isWhitespace),
            request().encode().decodeToString().filterNot(Char::isWhitespace))
        assertEquals(DevOutcome.Reply(AgentPromptReply(PromptStatus.ACCEPTED, 1)),
            request().decode(fixture("agent_prompt_ack").toByteArray()))
        for (status in PromptStatus.entries - PromptStatus.ACCEPTED) {
            assertEquals(DevOutcome.Reply(AgentPromptReply(status)), decode(""""status":"${status.wire}""""))
        }
        assertEquals(DevOutcome.Blocked, decode(""""status":"blocked""""))
    }

    @Test fun rejectsRepliesOutsideTheContract() {
        for (tail in listOf(
            """"status":"accepted"""", """"status":"accepted","data":{}""",
            """"status":"accepted","data":{"session":0}""", """"status":"accepted","data":{"session":"1"}""",
            """"status":"accepted","data":{"session":1,"id":1}""", """"status":"busy","data":{"session":1}""",
            """"status":"ok""""
        )) assertNull(tail, decode(tail))
    }

    @Test fun checksTheTextLikeTheHost() {
        for (text in listOf("a", "Line one\nLine two", "a".repeat(500), "é 漢 😀")) assertTrue(text, validPrompt(text))
        for (text in listOf("", " ", "\n\n", "\u00a0\u2007", "a\tb", "a\rb", "a\u001bb", "a\u0085b",
            "a\ud800b", "a\udc00", "a".repeat(501))) assertFalse(text, validPrompt(text))
    }

    private val dialog get() = ShadowAlertDialog.getLatestAlertDialog()
    private fun idle() = shadowOf(Looper.getMainLooper()).idle()
    private fun title(dialog: AlertDialog) = shadowOf(dialog).title.toString()

    private fun <T : View> find(view: View, kind: Class<T>): List<T> =
        (if (kind.isInstance(view)) listOf(kind.cast(view)!!) else emptyList()) +
            if (view is ViewGroup) (0 until view.childCount).flatMap { find(view.getChildAt(it), kind) }
            else emptyList()

    private fun input(dialog: AlertDialog) = find(shadowOf(dialog).view, EditText::class.java).single()

    /** The visible texts of the form, without the field. */
    private fun texts(dialog: AlertDialog) = find(shadowOf(dialog).view, TextView::class.java)
        .filter { it !is EditText && it.visibility == View.VISIBLE }.map { it.text.toString() }

    private fun send(dialog: AlertDialog) {
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).performClick()
        idle()
    }

    private class Screen(val menu: DevMenu, val queue: DevQueue)

    private fun withScreen(test: Screen.() -> Unit) {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val menu = DevMenu(Button(controller.get()), emptyList())
            val queue = DevQueue()
            menu.attach(queue)
            Screen(menu, queue).test()
        }
    }

    private fun Screen.open(): AlertDialog {
        NewSessionOption.open(menu, "Scratch", AgentInfo("Codex", AgentKind.CODEX, true))
        idle()
        return dialog
    }

    /** Answers the queued request and returns what was sent. */
    private fun Screen.answer(tail: String): String {
        val call = requireNotNull(queue.take())
        val sent = call.encode().decodeToString()
        val requestId = Regex("\"requestId\":\"([^\"]+)\"").find(sent)!!.groupValues[1]
        val reply = """{"version":1,"type":"agent_prompt_ack","requestId":"$requestId",$tail}"""
        requireNotNull(call.decode(reply.toByteArray())) { reply }()
        idle()
        return sent
    }

    @Test fun theAgentOffersANewSession() {
        assertTrue(NewSessionOption in AgentTool.OPTIONS)
    }

    @Test fun sendsOnePromptAndForgetsTheAcceptedText() = withScreen {
        val form = open()
        assertEquals("New session · Codex · Scratch", title(form))
        // A new session leaves the earlier ones alone, so there is nothing to warn about.
        assertTrue(texts(form).none { "closed" in it })
        input(form).setText("Fix\tit\r\nplease")
        assertTrue("14 / 500" in texts(form))
        send(form)
        assertFalse(input(form).isEnabled)
        assertFalse(form.getButton(AlertDialog.BUTTON_POSITIVE).isEnabled)
        val sent = answer(""""status":"accepted","data":{"session":3}""")
        assertTrue(sent, """"agent":"Codex","session":"0","text":"Fix it\nplease"""" in sent)
        assertFalse(form.isShowing)
        assertEquals("Codex · Scratch", title(dialog))
        assertTrue(requireNotNull(queue.take()).encode().decodeToString().contains(""""cursor":"3:0""""))
        assertEquals("", input(open()).text.toString())
    }

    @Test fun aRefusedPromptStaysInTheField() = withScreen {
        val form = open()
        input(form).setText("Fix it")
        for (status in PromptStatus.entries - PromptStatus.ACCEPTED) {
            send(form)
            answer(""""status":"${status.wire}"""")
            assertTrue(form.isShowing)
            assertEquals("Fix it", input(form).text.toString())
            assertTrue(input(form).isEnabled)
            assertTrue(controllerText(status.message) in texts(form))
        }
        input(form).setText("Fix it now")
        assertFalse(texts(form).any { "Too many" in it || "could not start" in it })
        assertNull(queue.take())
    }

    private fun Screen.controllerText(id: Int) = menu.context.getString(id)

    @Test fun aBadTextIsNotSent() = withScreen {
        val form = open()
        for ((text, message) in listOf("  " to R.string.agent_prompt_invalid,
            "a".repeat(501) to R.string.agent_prompt_invalid, "漢".repeat(400) to R.string.agent_prompt_too_large)) {
            input(form).setText(text)
            send(form)
            assertNull(queue.take())
            assertTrue(controllerText(message) in texts(form))
        }
        assertEquals("漢".repeat(400), input(form).text.toString())
    }

    @Test fun aBusyConnectionKeepsTheTextAndNothingIsSentLater() = withScreen {
        val form = open()
        input(form).setText("Fix it")
        assertTrue(menu.submit(AgentListRequest()) { })
        queue.take()
        send(form)
        assertTrue(controllerText(R.string.agent_prompt_not_sent) in texts(form))
        assertNull(queue.take())
        assertEquals("Fix it", input(form).text.toString())
    }

    @Test fun aLostConnectionKeepsTheDraftWithoutResendingIt() = withScreen {
        val form = open()
        input(form).setText("Fix it")
        send(form)
        requireNotNull(queue.take())
        menu.detach()
        assertFalse(form.isShowing)
        val next = DevQueue()
        menu.attach(next)
        idle()
        assertNull(next.take())
        assertEquals("Fix it", input(open()).text.toString())
        assertNull(next.take())
    }

    @Test fun aBlockedPromptKeepsTheDraft() = withScreen {
        val form = open()
        input(form).setText("Fix it")
        send(form)
        answer(""""status":"blocked"""")
        assertFalse(form.isShowing)
        assertTrue(shadowOf(dialog).message.toString().contains("permission of this tool"))
        assertEquals("Fix it", input(open()).text.toString())
    }

    @Test fun aClosedFormStaysClosed() = withScreen {
        var closed = 0
        var sent = 0L
        fun form(): AlertDialog {
            AgentPromptForm(menu, "Scratch", "Codex", 2, { closed++ }) { sent = it }.show()
            idle()
            return dialog
        }
        val first = form()
        assertEquals("Prompt · Codex · Scratch", title(first))
        assertFalse(texts(first).any { "not working is closed" in it })
        first.getButton(AlertDialog.BUTTON_NEGATIVE).performClick()
        idle()
        assertEquals(1, closed)
        form().cancel()
        idle()
        assertEquals(2, closed)

        val pending = form()
        input(pending).setText("Fix it")
        send(pending)
        pending.cancel()
        idle()
        answer(""""status":"accepted","data":{"session":2}""")
        assertEquals(0, sent)
        assertFalse(pending.isShowing)
        assertEquals("", input(form()).text.toString())
    }
}
