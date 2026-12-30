package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.os.Looper
import android.view.View.MeasureSpec
import android.widget.Button
import android.widget.LinearLayout
import android.widget.ListView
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
class AgentChangesToolTest {
    private val id = UUID.fromString("5e2a9c74-1f38-4b6d-8a05-c4d7e9b1f362")
    private val diffId = UUID.fromString("8d1b4f06-93a2-4c7e-b5d8-2a6c0e9f7143")

    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()

    private fun list(tail: String) = AgentChangesRequest(1, id).decode(
        """{"version":1,"type":"agent_changes_ack","requestId":"$id",$tail}""".toByteArray())

    private fun read(tail: String, position: Long = 0) = AgentChangeRequest(1, 1, position, diffId).decode(
        """{"version":1,"type":"agent_change_ack","requestId":"$diffId",$tail}""".toByteArray())

    private fun change(id: Int = 1, path: String = "a.cs", kind: String = "modified", added: Int = 3,
                       removed: Int = 1, truncated: Boolean = false) =
        """{"id":$id,"path":"$path","kind":"$kind","added":$added,"removed":$removed,"truncated":$truncated}"""

    private fun listed(vararg changes: String, skipped: Boolean = false) =
        """"status":"ok","data":{"agent":"Codex","changes":[${changes.joinToString(",")}],"skipped":$skipped}"""

    private fun part(text: String, next: Long? = null, truncated: Boolean = false, path: String = "src/a.cs") =
        """"status":"ok","data":{"path":"$path","kind":"modified","text":"$text","next":$next,""" +
            """"truncated":$truncated}"""

    @Test fun matchesTheContractFixtures() {
        val request = AgentChangesRequest(1, id)
        assertEquals(fixture("agent_changes").filterNot(Char::isWhitespace), request.encode().decodeToString())
        assertEquals(DevOutcome.Reply(AgentChangesReply.Changes("Codex", listOf(
            AgentChangeInfo(2, "src\\ParserTests.cs", AgentChangeKind.ADDED, 3, 0, false),
            AgentChangeInfo(1, "src\\Parser.cs", AgentChangeKind.MODIFIED, 1, 1, false)), false)),
            request.decode(fixture("agent_changes_ack").toByteArray()))

        val diff = AgentChangeRequest(1, 1, 0, diffId)
        assertEquals(fixture("agent_change").filterNot(Char::isWhitespace), diff.encode().decodeToString())
        assertEquals(DevOutcome.Reply(AgentChangeReply.Part(AgentChangePart("src\\Parser.cs",
            AgentChangeKind.MODIFIED,
            "@@ -7,2 +7,2 @@\n var line = reader.ReadLine();\n-if (line == \"\") break;\n+if (line is null) break;",
            null, false))), diff.decode(fixture("agent_change_ack").toByteArray()))

        assertEquals(DevOutcome.Reply(AgentChangesReply.Gone), list(""""status":"gone""""))
        assertEquals(DevOutcome.Reply(AgentChangesReply.NoProject), list(""""status":"no_project""""))
        assertEquals(DevOutcome.Reply(AgentChangeReply.Gone), read(""""status":"gone""""))
        assertEquals(DevOutcome.Reply(AgentChangeReply.NoProject), read(""""status":"no_project""""))
        assertEquals(DevOutcome.Blocked, list(""""status":"blocked""""))
        assertEquals(DevOutcome.Blocked, read(""""status":"blocked""""))
    }

    @Test fun rejectsRepliesOutsideTheContract() {
        assertNotNull(list(listed(change())))
        for (tail in listOf(
            """"status":"ok"""", """"status":"gone","data":{}""", """"status":"failed"""",
            listed(change(id = 0)), listed(change(), change()), listed(change(path = "")),
            listed(change(path = "a\\nb")), listed(change(kind = "renamed")), listed(change(added = -1)),
            listed(change(removed = -1)), listed(change().replace("}", ""","diff":""}""")),
            listed(change().replace(""","truncated":false""", "")), listed("1"),
            listed(*Array(51) { change(it + 1) }),
            listed().replace(""""skipped":false""", """"skipped":0"""), listed().replace("Codex", "a/b")
        )) assertNull(tail.take(200), list(tail))

        assertNotNull(read(part("a\\tb\\n", next = 8)))
        for (tail in listOf(
            """"status":"ok"""", """"status":"gone","data":{}""",
            part("\\r"), part("\\u001b"), part("a", path = ""), part("a", next = 0),
            part("a").replace(""""next":null""", """"next":"1""""), part("a").replace(""""next":null,""", ""),
            part("a").replace("modified", "moved"), part("a").replace(""""truncated":false""", """"truncated":1"""),
            part("x".repeat(AgentChangeRequest.MAX_REPLY_BYTES))
        )) assertNull(tail.take(200), read(tail))
        // The next part must come after the one that was asked for.
        assertNull(read(part("a", next = 5), position = 5))
    }

    private class Screen(val controller: ActivityController<MainActivity>, val menu: DevMenu, val queue: DevQueue) {
        var returns = 0
    }

    private val dialog get() = ShadowAlertDialog.getLatestAlertDialog()
    private fun title() = shadowOf(dialog).title.toString()
    private fun message() = shadowOf(dialog).message.toString()
    private fun items() = shadowOf(dialog).items?.map(CharSequence::toString)
    private fun idle(millis: Long = 0) = shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(millis))

    private fun back() {
        dialog.getButton(AlertDialog.BUTTON_NEGATIVE).performClick()
        idle()
    }

    private fun pick(index: Int) {
        dialog.listView.performItemClick(null, index, index.toLong())
        idle()
    }

    private fun withScreen(test: Screen.() -> Unit) {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val menu = DevMenu(Button(controller.get()), emptyList())
            val queue = DevQueue()
            menu.attach(queue)
            Screen(controller, menu, queue).test()
        }
    }

    private fun Screen.open() {
        AgentChangesScreen(menu, "Scratch", "Codex", 1) { returns++ }.show()
        idle()
    }

    /** Answers the queued request and returns what was sent. */
    private fun Screen.answer(tail: String, type: String = "agent_changes"): String {
        val call = requireNotNull(queue.take()) { "No request" }
        val sent = call.encode().decodeToString()
        assertTrue(sent, """"type":"$type"""" in sent)
        val requestId = Regex("\"requestId\":\"([^\"]+)\"").find(sent)!!.groupValues[1]
        val reply = """{"version":1,"type":"${type}_ack","requestId":"$requestId",$tail}"""
        requireNotNull(call.decode(reply.toByteArray())) { reply }()
        idle()
        return sent
    }

    private fun content() = shadowOf(dialog).view as LinearLayout
    private fun status() = (content().getChildAt(0) as TextView).text.toString()
    private fun diffView() = content().getChildAt(1) as AgentDiffView
    private fun rows(view: AgentDiffView = diffView()): List<TextView> {
        val list = view.getChildAt(0) as ListView
        return (0 until list.adapter.count).map { list.adapter.getView(it, null, list) as TextView }
    }
    private fun texts() = rows().map { it.text.toString() }

    @Test fun listsTheFilesWithTheirKindAndLines() = withScreen {
        open()
        assertEquals("Changes · Codex · Scratch", title())
        assertEquals("Looking for changes…", message())
        assertTrue(answer(listed(change(2, "new.txt", "added", 5, 0), change(truncated = true)))
            .contains(""""session":"1""""))
        assertEquals("Changes · Codex · Scratch", title())
        assertEquals(listOf("new.txt\nAdded · +5 −0", "a.cs\nModified · +3 −1 · cut"), items())
        assertEquals(0, returns)
        back()
        assertEquals(1, returns)
    }

    @Test fun explainsAnEmptyOrMissingList() = withScreen {
        open()
        answer(listed())
        assertTrue(message(), message().contains("terminal commands"))
        dialog.cancel()
        idle()
        assertEquals(1, returns)

        open()
        answer(""""status":"gone"""")
        assertEquals("This session is no longer available.", message())
        open()
        answer(""""status":"no_project"""")
        assertEquals(controller.get().getString(R.string.task_no_project), message())
        open()
        answer(listed(change(), skipped = true))
        assertEquals("Changes · Codex · Scratch · not all shown", title())
        open()
        answer(""""status":"blocked"""")
        assertTrue(message().contains("permission of this tool"))
    }

    @Test fun showsADiffThatArrivesInPartsAndGoesBackOneScreen() = withScreen {
        open()
        answer(listed(change(7, "…/a.cs")))
        pick(0)
        assertEquals("…/a.cs\nModified · +3 −1\nLoading…", status())
        val first = answer(part("@@ -1 +1 @@\\n same\\n-ol", next = 20), "agent_change")
        assertTrue(first, """"change":"1:7:0"""" in first)
        assertEquals(listOf("@@ -1 +1 @@", " same"), texts())
        val second = answer(part("d\\n+\\tnew\\n+last"), "agent_change")
        assertTrue(second, """"change":"1:7:20"""" in second)
        assertEquals(listOf("@@ -1 +1 @@", " same", "-old", "+    new", "+last"), texts())
        // The whole path replaces the shortened one, and nothing else is asked.
        assertEquals("src/a.cs\nModified · +3 −1", status())
        idle(60_000)
        assertNull(queue.take())

        val context = controller.get()
        assertEquals(listOf(R.color.ink_soft, R.color.ink, R.color.heat, R.color.light, R.color.light)
            .map(context::getColor), rows().map { it.currentTextColor })

        back()
        answer(listed(change(7)))
        assertEquals(listOf("a.cs\nModified · +3 −1"), items())
        assertEquals(0, returns)
        back()
        assertEquals(1, returns)
    }

    @Test fun saysWhenADiffIsCutEmptyOrGone() = withScreen {
        for ((reply, note) in listOf(
            part("+a", truncated = true) to "The PC cut this diff, so only its start is shown.",
            part("") to "No lines to show.",
            """"status":"gone"""" to "This change is no longer available.",
            """"status":"no_project"""" to controller.get().getString(R.string.task_no_project)
        )) {
            open()
            answer(listed(change()))
            pick(0)
            answer(reply, "agent_change")
            assertEquals(note, status().substringAfterLast('\n'))
        }
        dialog.cancel()
        idle()
        answer(listed(change()))
        assertEquals(1, items()!!.size)
    }

    @Test fun aBusyMenuOnlyDelaysARequest() = withScreen {
        assertTrue(menu.submit(AgentListRequest()) { })
        open()
        requireNotNull(queue.take())
        idle(1_000)
        assertNull(queue.take())
        menu.attach(queue)
        idle(250)
        answer(listed(change()))
        assertEquals(1, items()!!.size)
    }

    @Test fun aClosedScreenOrALostConnectionAsksAndOpensNothing() = withScreen {
        assertTrue(menu.submit(AgentListRequest()) { })
        open()
        back()
        requireNotNull(queue.take())
        menu.attach(queue)
        idle(5_000)
        assertNull(queue.take())

        open()
        val lost = dialog
        menu.detach()
        idle()
        assertFalse(lost.isShowing)
        // Only the first screen went back.
        assertEquals(1, returns)
    }

    @Test fun theSessionScreenOpensTheChangesAndGetsThemBack() = withScreen {
        AgentSessionDialog(menu, "Scratch", "Codex", 1).show()
        idle()
        val session = dialog
        val actions = content().getChildAt(1) as LinearLayout
        val button = actions.getChildAt(0) as Button
        assertEquals("Changes", button.text.toString())
        button.performClick()
        idle()
        assertFalse(session.isShowing)
        // The first request of the session screen is still waiting.
        answer(""""status":"gone"""", "agent_events")
        idle(250)
        answer(listed(change()))
        back()
        assertEquals("Codex · Scratch", title())
        answer(""""status":"gone"""", "agent_events")
        assertFalse((((content().getChildAt(1) as LinearLayout).getChildAt(0)) as Button).isEnabled)
    }

    @Test fun aLongDiffKeepsFewViewsAndScrollsSideways() = withScreen {
        val view = AgentDiffView(controller.get())
        val long = "+" + "x".repeat(399) + "😀".repeat(300)
        view.add("$long\n", last = false)
        view.add((1..2_000).joinToString("\n") { "-line $it" }, last = true)
        val rows = rows(view).map { it.text.toString() }
        // Three rows for the long line, each with its sign, and no half characters.
        assertEquals(2_003, rows.size)
        assertEquals("+" + "x".repeat(399), rows[0])
        assertTrue(rows[1].startsWith("+…😀"))
        assertEquals(long, rows[0] + rows[1].removePrefix("+…") + rows[2].removePrefix("+…"))
        rows.take(3).forEach { assertFalse(it.last().isHighSurrogate()) }

        view.measure(MeasureSpec.makeMeasureSpec(100, MeasureSpec.EXACTLY),
            MeasureSpec.makeMeasureSpec(200, MeasureSpec.EXACTLY))
        view.layout(0, 0, 100, 200)
        val list = view.getChildAt(0) as ListView
        assertTrue("${list.width}", list.width > 100)
        assertEquals(200 - view.paddingTop - view.paddingBottom, list.height)
        assertTrue("${list.childCount}", list.childCount in 1..100)
    }
}
