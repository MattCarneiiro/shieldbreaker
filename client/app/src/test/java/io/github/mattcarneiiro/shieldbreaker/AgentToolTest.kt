package io.github.mattcarneiiro.shieldbreaker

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
class AgentToolTest {
    private val id = UUID.fromString("a7c4e9d2-1b58-4f36-9e0a-5d72c8b3f614")

    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()

    private fun decode(tail: String) = AgentListRequest(id).decode(
        """{"version":1,"type":"agents_list_ack","requestId":"$id",$tail}""".toByteArray())

    private fun entry(name: String = "Codex", kind: String = "codex", available: String = "true") =
        """{"name":"$name","kind":"$kind","available":$available}"""

    private fun ok(vararg agents: String) =
        """"status":"ok","data":{"project":"Scratch","agents":[${agents.joinToString(",")}]}"""

    @Test fun matchesTheContractFixtures() {
        val request = AgentListRequest(id)
        assertEquals(fixture("agents_list").filterNot(Char::isWhitespace), request.encode().decodeToString())
        assertEquals(DevOutcome.Reply(AgentListReply("ShieldBreaker", listOf(
            AgentInfo("Codex", AgentKind.CODEX, true), AgentInfo("Claude", AgentKind.CLAUDE_CODE, false)))),
            request.decode(fixture("agents_list_ack").toByteArray()))
        assertEquals(DevOutcome.Reply(AgentListReply(null)), decode(""""status":"no_project""""))
        assertEquals(DevOutcome.Blocked, decode(""""status":"blocked""""))
    }

    @Test fun rejectsRepliesOutsideTheContract() {
        assertNotNull(decode(ok(entry())))
        for (tail in listOf(
            """"status":"ok"""", """"status":"no_project","data":{}""", """"status":"failed"""",
            ok(entry("a/b")), ok(entry(kind = "gemini")), ok(entry(available = "1")), ok(entry(), entry()),
            ok(entry().replace("}", ""","program":"x"}""")), ok(*Array(5) { entry("Agent $it") }), ok("1")
        )) assertNull(tail, decode(tail))
    }

    private val dialog get() = ShadowAlertDialog.getLatestAlertDialog()
    private fun title() = shadowOf(dialog).title.toString()
    private fun message() = shadowOf(dialog).message.toString()
    private fun items() = shadowOf(dialog).items?.map(CharSequence::toString)

    private fun pick(index: Int) {
        dialog.listView.performItemClick(null, index, index.toLong())
        shadowOf(Looper.getMainLooper()).idle()
    }

    private fun withMenu(options: List<AgentOption>, tail: String, test: (DevMenu) -> Unit) {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val menu = DevMenu(Button(controller.get()), emptyList())
            val queue = DevQueue()
            menu.attach(queue)
            AgentTool(options).open(menu)
            val call = requireNotNull(queue.take())
            val requestId = Regex("\"requestId\":\"([^\"]+)\"").find(call.encode().decodeToString())!!.groupValues[1]
            requireNotNull(call.decode(
                """{"version":1,"type":"agents_list_ack","requestId":"$requestId",$tail}""".toByteArray()))()
            shadowOf(Looper.getMainLooper()).idle()
            test(menu)
        }
    }

    @Test fun theMenuOffersTheTool() {
        assertTrue(DevMenu.TOOLS.any { it is AgentTool })
    }

    @Test fun anAvailableAgentOffersItsOptions() {
        val opened = mutableListOf<String>()
        val option = object : AgentOption {
            override val label = R.string.log_title
            override fun open(menu: DevMenu, project: String, agent: AgentInfo) {
                opened += "$project ${agent.name}"
            }
        }
        withMenu(listOf(option), ok(entry(), entry("Claude", "claude_code", "false"))) {
            assertEquals("Agents for Scratch", title())
            assertEquals(listOf("Codex · Codex", "Claude · Claude Code (not available)"), items())
            pick(0)
            assertEquals("Codex · Scratch", title())
            assertEquals(listOf("Run output"), items())
            pick(0)
            assertEquals(listOf("Scratch Codex"), opened)
        }
    }

    @Test fun explainsWhatIsMissing() {
        withMenu(emptyList(), ok(entry(available = "false"), entry("Two"))) {
            pick(0)
            assertEquals("The Host can't start this agent. Check its settings and the log on the PC.", message())
        }
        withMenu(emptyList(), ok(entry())) {
            pick(0)
            assertEquals("This version only lists the agent.", message())
        }
        withMenu(emptyList(), ok()) { assertTrue(message().contains("Servers and agents")) }
        withMenu(emptyList(), """"status":"no_project"""") { assertEquals("AI agents", title()) }
        withMenu(emptyList(), """"status":"blocked"""") { assertTrue(message().contains("permission of this tool")) }
    }
}
