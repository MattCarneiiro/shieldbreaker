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
import java.util.UUID

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35])
class AgentSessionsToolTest {
    private class FakeProjects(override var current: String?) : ProjectSelector {
        val asked = mutableListOf<String>()
        var done: ((Boolean) -> Unit)? = null
        var accepts = true

        override fun select(name: String, done: (Boolean) -> Unit): Boolean {
            if (!accepts) return false
            asked.add(name)
            this.done = done
            return true
        }
    }

    private val queue = DevQueue()
    private val projects = FakeProjects("Demo")
    private val dialog get() = ShadowAlertDialog.getLatestAlertDialog()
    private val title get() = shadowOf(dialog).title.toString()
    private val message get() = shadowOf(dialog).message.toString()
    private val items get() = shadowOf(dialog).items.map { it.toString() }

    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()

    private fun idle() = shadowOf(Looper.getMainLooper()).idle()

    private fun click(which: Int) {
        dialog.getButton(which).performClick()
        idle()
    }

    private fun pick(index: Int) {
        shadowOf(dialog).clickOnItem(index)
        idle()
    }

    /** Answers the queued request and returns it. */
    private fun answer(status: String, data: String? = null): String {
        val call = requireNotNull(queue.take())
        val sent = call.encode().decodeToString()
        val type = Regex("\"type\":\"([a-z_]+)\"").find(sent)!!.groupValues[1]
        val id = Regex("\"requestId\":\"([0-9a-f-]+)\"").find(sent)!!.groupValues[1]
        val tail = data?.let { ",\"data\":$it" } ?: ""
        val reply = """{"version":1,"type":"${type}_ack","requestId":"$id","status":"$status"$tail}"""
        requireNotNull(call.decode(reply.toByteArray()))()
        idle()
        return sent
    }

    private fun entry(project: String = "Demo", id: Int = 1, title: String = "\"Fix the build\"",
                      state: String = "idle", agent: String = "Codex") =
        """{"project":"$project","agent":"$agent","title":$title,""" +
            """"session":{"id":$id,"state":"$state","lastTurn":null,"seconds":0}}"""

    private fun list(vararg entries: String, running: Int = 1, truncated: Boolean = false) =
        """{"sessions":[${entries.joinToString(",")}],"running":$running,"limit":4,"truncated":$truncated}"""

    private fun withMenu(selector: ProjectSelector? = projects, block: (DevMenu) -> Unit) {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val button = controller.get().findViewById<Button>(R.id.dev_menu)
            val menu = DevMenu(button, listOf(AgentSessionsTool), selector)
            menu.attach(queue)
            block(menu)
        }
    }

    @Test fun theMenuOffersTheToolAfterTheAgents() {
        val labels = DevMenu.TOOLS.map { it.label }
        assertEquals(labels.indexOf(R.string.agent_menu) + 1, labels.indexOf(R.string.agent_sessions_menu))
    }

    @Test fun theRequestsMatchTheContracts() {
        val listId = UUID.fromString("7b1d4e92-3a6c-4f58-9b07-2c8e5a1f6d34")
        val listing = AgentSessionsRequest(listId)
        assertEquals(fixture("agent_sessions").filterNot(Char::isWhitespace), listing.encode().decodeToString())
        val reply = (listing.decode(fixture("agent_sessions_ack").toByteArray()) as DevOutcome.Reply).value
        assertEquals(listOf(
            AgentSessionEntry("ShieldBreaker", "Claude", null,
                AgentSessionState(2, AgentRunState.STARTING, null, 0)),
            AgentSessionEntry("ShieldBreaker", "Codex", "Fix the failing test.",
                AgentSessionState(1, AgentRunState.IDLE, AgentTurnResult.COMPLETED, 12))
        ), reply.sessions)
        assertEquals(Triple(2L, 4L, false), Triple(reply.running, reply.limit, reply.truncated))

        val closeId = UUID.fromString("e4a92c5b-6d18-4b3f-8e70-1f5c9a2d7b86")
        val close = AgentCloseRequest(1, closeId)
        assertEquals(fixture("agent_close").filterNot(Char::isWhitespace), close.encode().decodeToString())
        assertEquals(DevOutcome.Reply(AgentCloseReply.CLOSED), close.decode(fixture("agent_close_ack").toByteArray()))
    }

    @Test fun rejectsRepliesOutsideTheContract() {
        val id = UUID.fromString("7b1d4e92-3a6c-4f58-9b07-2c8e5a1f6d34")
        fun decode(tail: String) = AgentSessionsRequest(id).decode(
            """{"version":1,"type":"agent_sessions_ack","requestId":"$id",$tail}""".toByteArray())
        assertNotNull(decode(""""status":"ok","data":${list(entry())}"""))
        for (data in listOf(
            list(entry(), entry()), list(entry(title = "\"\"")), list(entry(title = "1")),
            list(entry(title = "\"${"a".repeat(61)}\"")), list(entry(project = "a/b")), list(entry(id = 0)),
            list(entry(), running = 5), list(*Array(9) { entry(id = it + 1) }),
            """{"sessions":[],"running":0,"limit":4}"""
        )) assertNull(data, decode(""""status":"ok","data":$data"""))
        assertNull(decode(""""status":"ok""""))
        assertNull(decode(""""status":"no_project""""))
    }

    @Test fun listsEveryProjectAndOpensASessionOfTheSelectedOne() = withMenu { menu ->
        AgentSessionsTool.open(menu)
        assertTrue(answer("ok", list(entry(), entry("Other", 2, "null", "working", "Claude"), running = 2))
            .contains("\"type\":\"agent_sessions\""))
        assertEquals("Agent sessions · 2 of 4 running", title)
        assertEquals("Codex · Demo\nFix the build\nReady.", items[0])
        assertEquals("Claude · Other\nNo prompt yet\nWorking for 0 s", items[1])
        pick(0)
        assertEquals(listOf("Open", "End session"), items)
        pick(0)
        assertEquals("Codex · Demo", title)
        assertTrue(projects.asked.isEmpty())
        assertTrue(queue.take()!!.encode().decodeToString().contains("\"cursor\":\"1:0\""))
    }

    @Test fun anEmptyOrShortenedListSaysSo() = withMenu { menu ->
        AgentSessionsTool.open(menu)
        answer("ok", list(running = 0))
        assertEquals("No agent sessions on the PC.", message)
        AgentSessionsTool.open(menu)
        answer("ok", list(entry(), truncated = true))
        assertEquals("Agent sessions · 1 of 4 running (not all shown)", title)
    }

    @Test fun anotherProjectIsOnlySelectedAfterTheUserAgrees() = withMenu { menu ->
        openAgentSession(menu, "Other", "Codex", 2)
        assertEquals("This session is in Other. Switch to that project?", message)
        click(AlertDialog.BUTTON_NEGATIVE)
        assertTrue(projects.asked.isEmpty())
        assertNull(queue.take())

        openAgentSession(menu, "Other", "Codex", 2)
        click(AlertDialog.BUTTON_POSITIVE)
        assertEquals(listOf("Other"), projects.asked)
        assertEquals("Switching to Other…", message)
        assertNull(queue.take())
        projects.done!!(true)
        idle()
        assertEquals("Codex · Other", title)
        assertTrue(queue.take()!!.encode().decodeToString().contains("\"cursor\":\"2:0\""))
    }

    @Test fun aFailedOrAbandonedSwitchOpensNothing() = withMenu { menu ->
        openAgentSession(menu, "Other", "Codex", 2)
        click(AlertDialog.BUTTON_POSITIVE)
        projects.done!!(false)
        idle()
        assertEquals("The project couldn't be switched to Other, so nothing was opened.", message)
        assertNull(queue.take())

        projects.accepts = false
        openAgentSession(menu, "Other", "Codex", 2)
        click(AlertDialog.BUTTON_POSITIVE)
        assertEquals("The project couldn't be switched to Other, so nothing was opened.", message)

        projects.accepts = true
        openAgentSession(menu, "Other", "Codex", 2)
        click(AlertDialog.BUTTON_POSITIVE)
        click(AlertDialog.BUTTON_NEGATIVE)
        val latest = dialog
        projects.done!!(true)
        idle()
        assertSame(latest, dialog)
        assertFalse(dialog.isShowing)
        assertNull(queue.take())
    }

    @Test fun endingAsksFirstAndListsAgain() = withMenu { menu ->
        AgentSessionsTool.open(menu)
        answer("ok", list(entry()))
        pick(0)
        pick(1)
        assertEquals("End this session?", title)
        assertTrue(message.contains("is not deleted"))
        assertNull(queue.take())
        click(AlertDialog.BUTTON_POSITIVE)
        assertTrue(answer("closed").contains("\"session\":\"1\""))
        assertTrue(answer("ok", list(running = 0)).contains("\"type\":\"agent_sessions\""))
        assertEquals("No agent sessions on the PC.", message)
    }

    @Test fun endingInAnotherProjectSwitchesFirstAndExplainsARefusal() = withMenu { menu ->
        AgentSessionsTool.open(menu)
        answer("ok", list(entry("Other", 2)))
        pick(0)
        pick(1)
        click(AlertDialog.BUTTON_POSITIVE)
        projects.done!!(true)
        idle()
        assertEquals("End this session?", title)
        click(AlertDialog.BUTTON_POSITIVE)
        answer("busy")
        assertEquals("The agent is still starting, working or waiting. Stop it first.", message)
    }

    @Test fun theProjectPickerSelectsForAToolAndRemembersTheSelection() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val picker = ProjectPicker(controller.get().findViewById<Button>(R.id.projects))
            val requests = ProjectRequests()
            val results = mutableListOf<Boolean>()
            assertFalse(picker.select("Demo", results::add))
            picker.attach(requests)
            assertNull(picker.current)
            assertTrue(picker.select("Demo", results::add))
            assertFalse(picker.select("Other", results::add))
            assertEquals(ProjectCommand.Select("Demo"), requests.take())
            picker.receive(ProjectReply(listOf("Demo"), "Demo", ProjectStatus.SELECTED))
            assertEquals("Demo", picker.current)
            assertTrue(picker.select("Gone", results::add))
            assertEquals(ProjectCommand.Select("Gone"), requests.take())
            picker.receive(ProjectReply(listOf("Demo"), "Demo", ProjectStatus.UNAVAILABLE))
            assertEquals(listOf(true, false), results)
            assertTrue(picker.select("Demo", results::add))
            picker.detach()
            assertNull(picker.current)
            picker.receive(ProjectReply(listOf("Demo"), "Demo", ProjectStatus.SELECTED))
            assertEquals(2, results.size)
        }
    }
}
