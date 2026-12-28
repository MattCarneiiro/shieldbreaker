package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.os.Looper
import android.widget.Button
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowAlertDialog
import java.text.DateFormat
import java.time.Duration
import java.util.Date
import java.util.UUID

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35])
class AgentSavedToolTest {
    private val savedId = UUID.fromString("3e8c1f5a-7b24-4d09-a6e3-9f1c5b7d2a48")
    private val resumeId = UUID.fromString("b4d7a1c9-5e32-4f86-8b0a-2c9e6d4f1a73")

    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()

    private fun saved(tail: String) = AgentSavedRequest("Codex", savedId).decode(
        """{"version":1,"type":"agent_saved_ack","requestId":"$savedId",$tail}""".toByteArray())

    private fun resumed(tail: String) = AgentResumeRequest("Codex", "a", resumeId).decode(
        """{"version":1,"type":"agent_resume_ack","requestId":"$resumeId",$tail}""".toByteArray())

    private fun entry(id: String = "a", title: String = "Fix the build", updated: String = "1798400000") =
        """{"id":"$id","title":"$title","updated":$updated}"""

    private fun listed(vararg sessions: String, project: String = "Scratch", agent: String = "Codex") =
        """"status":"ok","data":{"project":"$project","agent":"$agent","sessions":[${sessions.joinToString(",")}]}"""

    @Test fun matchesTheContractFixtures() {
        val list = AgentSavedRequest("Codex", savedId)
        assertEquals(fixture("agent_saved").filterNot(Char::isWhitespace), list.encode().decodeToString())
        assertEquals(DevOutcome.Reply(SavedReply.Listed("ShieldBreaker", "Codex", listOf(
            SavedSession("0199a2b4-7c1e-7d3a-9f10-2b6c8e4a1d55", "Fix the build", 1798400000),
            SavedSession("01999f08-2a5b-7c61-8e44-6d0b3f9a7c12", "Add a test for the reply limit", 1798313600)))),
            list.decode(fixture("agent_saved_ack").toByteArray()))
        val resume = AgentResumeRequest("Codex", "0199a2b4-7c1e-7d3a-9f10-2b6c8e4a1d55", resumeId)
        assertEquals(fixture("agent_resume").filterNot(Char::isWhitespace), resume.encode().decodeToString())
        assertEquals(DevOutcome.Reply(ResumeReply(ResumeStatus.RESUMED, 1)),
            resume.decode(fixture("agent_resume_ack").toByteArray()))
        assertEquals(DevOutcome.Reply(SavedReply.Loading), saved(""""status":"loading""""))
        assertEquals(DevOutcome.Blocked, saved(""""status":"blocked""""))
        assertEquals(DevOutcome.Blocked, resumed(""""status":"blocked""""))
    }

    @Test fun rejectsRepliesOutsideTheContract() {
        assertNotNull(saved(listed(entry())))
        for (tail in listOf(
            """"status":"ok"""", """"status":"loading","data":{}""", """"status":"busy"""",
            listed(entry("a b")), listed(entry("a".repeat(65))), listed(entry(title = " ")),
            listed(entry(title = "x".repeat(81))), listed(entry(title = "a\\nb")), listed(entry(updated = "-1")),
            listed(entry(updated = "\"1\"")), listed(entry(), entry()), listed(entry(), project = "a/b"),
            listed(*Array(11) { entry("s$it") }), listed(entry().replace("}", ""","path":"x"}""")), listed("1")
        )) assertNull(tail, saved(tail))
        for (tail in listOf(
            """"status":"resumed"""", """"status":"resumed","data":{"session":0}""",
            """"status":"resumed","data":{"session":"1"}""", """"status":"busy","data":{"session":1}""",
            """"status":"loading""""
        )) assertNull(tail, resumed(tail))
    }

    private val dialog: AlertDialog get() = ShadowAlertDialog.getLatestAlertDialog()
    private fun title() = shadowOf(dialog).title.toString()
    private fun message() = shadowOf(dialog).message.toString()

    private fun idle(millis: Long = 0) = shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(millis))

    private class Screen(val menu: DevMenu, val queue: DevQueue)

    private fun withScreen(test: Screen.() -> Unit) {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val screen = Screen(DevMenu(Button(controller.get()), emptyList()), DevQueue())
            screen.menu.attach(screen.queue)
            screen.test()
        }
    }

    /** Answers the queued request and returns it. */
    private fun Screen.answer(type: String, tail: String): String {
        val call = requireNotNull(queue.take())
        val sent = call.encode().decodeToString()
        assertTrue(sent, "\"type\":\"$type\"" in sent)
        val requestId = Regex("\"requestId\":\"([^\"]+)\"").find(sent)!!.groupValues[1]
        val reply = """{"version":1,"type":"${type}_ack","requestId":"$requestId",$tail}"""
        requireNotNull(call.decode(reply.toByteArray())) { reply }()
        idle()
        return sent
    }

    private fun Screen.open() = ResumeOption.open(menu, "Scratch", AgentInfo("Codex", AgentKind.CODEX, true))

    private fun Screen.list(tail: String) = answer("agent_saved", tail)

    private fun click(button: Int) {
        dialog.getButton(button).performClick()
        idle()
    }

    private fun pick(index: Int) {
        dialog.listView.performItemClick(null, index, index.toLong())
        idle()
    }

    private fun string(id: Int, vararg values: Any) = dialog.context.getString(id, *values)

    @Test fun theAgentToolOffersTheOption() {
        assertTrue(ResumeOption in AgentTool.OPTIONS)
    }

    @Test fun waitsForTheListAndContinuesTheChosenSession() = withScreen {
        open()
        list(""""status":"loading"""")
        assertEquals("Codex · Scratch", title())
        assertEquals(string(R.string.agent_saved_loading), message())
        val waiting = dialog
        // Showing a dialog can move the test clock a little on API 24.
        idle(700)
        assertNull(queue.take())
        idle(300)
        list(""""status":"loading"""")
        assertSame(waiting, dialog)
        idle(1_000)
        list(listed(entry(), entry("b", "Add a test", "5")))
        assertFalse(waiting.isShowing)
        val time = DateFormat.getDateTimeInstance(DateFormat.MEDIUM, DateFormat.SHORT)
        assertEquals(listOf("Fix the build\n${time.format(Date(1798400000_000))}", "Add a test\n${time.format(Date(5_000))}"),
            shadowOf(dialog).items.map(CharSequence::toString))
        idle(60_000)
        assertNull(queue.take())

        pick(1)
        assertEquals(string(R.string.agent_resume_title), title())
        assertEquals(string(R.string.agent_resume_confirm, "Add a test", "Codex", "Scratch"), message())
        assertNull(queue.take())
        click(AlertDialog.BUTTON_POSITIVE)
        val sent = answer("agent_resume", """"status":"resumed","data":{"session":7}""")
        assertTrue(sent, """"agent":"Codex","saved":"b"""" in sent)
        assertEquals("Codex · Scratch", title())
        val events = requireNotNull(queue.take()).encode().decodeToString()
        assertTrue(events, """"type":"agent_events"""" in events && """"cursor":"7:0"""" in events)
    }

    @Test fun aClosedWaitDialogEndsTheQuestions() = withScreen {
        open()
        list(""""status":"loading"""")
        click(AlertDialog.BUTTON_NEGATIVE)
        idle(60_000)
        assertNull(queue.take())

        // A reply that arrives after closing shows nothing.
        open()
        list(""""status":"loading"""")
        val waiting = dialog
        idle(1_000)
        waiting.dismiss()
        list(listed(entry()))
        assertSame(waiting, dialog)
        assertFalse(dialog.isShowing)

        open()
        list(""""status":"loading"""")
        menu.detach()
        idle(60_000)
        assertNull(queue.take())
    }

    @Test fun givesUpAfterTwelveRepeats() = withScreen {
        open()
        repeat(12) {
            list(""""status":"loading"""")
            idle(1_000)
        }
        list(""""status":"loading"""")
        assertEquals(string(R.string.agent_saved_slow), message())
        idle(60_000)
        assertNull(queue.take())
    }

    @Test fun explainsWhyNothingIsListed() = withScreen {
        for ((tail, expected) in listOf(
            """"status":"no_project"""" to R.string.task_no_project,
            """"status":"not_found"""" to R.string.agent_saved_not_found,
            """"status":"failed"""" to R.string.agent_saved_failed,
            """"status":"blocked"""" to R.string.dev_blocked,
            listed() to R.string.agent_saved_empty,
            listed(entry(), project = "Other") to R.string.agent_saved_failed
        )) {
            open()
            list(tail)
            assertEquals(string(expected), message())
        }
    }

    @Test fun explainsWhyNothingResumed() = withScreen {
        for (status in ResumeStatus.entries - ResumeStatus.RESUMED) {
            open()
            list(listed(entry()))
            pick(0)
            click(AlertDialog.BUTTON_POSITIVE)
            answer("agent_resume", """"status":"${status.wire}"""")
            assertEquals(string(status.message), message())
            assertNull(queue.take())
        }
    }
}
