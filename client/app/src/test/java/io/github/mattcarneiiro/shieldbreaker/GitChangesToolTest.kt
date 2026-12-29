package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.os.Looper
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
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowAlertDialog
import java.time.Duration
import java.util.UUID

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35])
class GitChangesToolTest {
    private val id = UUID.fromString("3b7e0c52-6d14-4f8a-9c23-e1a5b8d07f46")
    private val diffId = UUID.fromString("c94f1a68-2e7b-4d05-b3a9-70d6e2f8415c")

    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()

    private fun list(tail: String) = GitChangesRequest(id).decode(
        """{"version":1,"type":"git_changes_ack","requestId":"$id",$tail}""".toByteArray())

    private fun read(tail: String, position: Long = 0) = GitChangeRequest(1, position, diffId).decode(
        """{"version":1,"type":"git_change_ack","requestId":"$diffId",$tail}""".toByteArray())

    private fun change(id: Int = 1, path: String = "a.cs", staged: Boolean = false, kind: String = "modified",
                       added: Int = 3, removed: Int = 1, binary: Boolean = false) =
        """{"id":$id,"path":"$path","staged":$staged,"kind":"$kind","added":$added,"removed":$removed,"binary":$binary}"""

    private fun listed(vararg changes: String, skipped: Boolean = false) =
        """"status":"ok","data":{"project":"Scratch","changes":[${changes.joinToString(",")}],"skipped":$skipped}"""

    private fun part(text: String, next: Long? = null, truncated: Boolean = false, path: String = "src/a.cs") =
        """"status":"ok","data":{"path":"$path","text":"$text","next":$next,"truncated":$truncated}"""

    @Test fun matchesTheContractFixtures() {
        val request = GitChangesRequest(id)
        assertEquals(fixture("git_changes").filterNot(Char::isWhitespace), request.encode().decodeToString())
        assertEquals(DevOutcome.Reply(GitChangesReply.Changes("ShieldBreaker", listOf(
            GitChangeInfo(1, "src/Parser.cs", true, AgentChangeKind.MODIFIED, 1, 1, false),
            GitChangeInfo(2, "docs/logo.png", false, AgentChangeKind.MODIFIED, 0, 0, true)), false)),
            request.decode(fixture("git_changes_ack").toByteArray()))

        val diff = GitChangeRequest(1, 0, diffId)
        assertEquals(fixture("git_change").filterNot(Char::isWhitespace), diff.encode().decodeToString())
        assertEquals(DevOutcome.Reply(GitChangeReply.Part("src/Parser.cs",
            "@@ -7,2 +7,2 @@\n var line = reader.ReadLine();\n-if (line == \"\") break;\n+if (line is null) break;",
            null, false)), diff.decode(fixture("git_change_ack").toByteArray()))

        for (problem in GitProblem.entries) {
            val status = """"status":"${problem.wire}""""
            assertEquals(DevOutcome.Reply(GitChangeReply.Problem(problem)), read(status))
            // A list can't be out of date.
            assertEquals(if (problem == GitProblem.GONE) null
                else DevOutcome.Reply(GitChangesReply.Problem(problem)), list(status))
        }
        assertEquals(DevOutcome.Blocked, list(""""status":"blocked""""))
    }

    @Test fun rejectsRepliesOutsideTheContract() {
        assertNotNull(list(listed(change())))
        for (tail in listOf(
            """"status":"ok"""", """"status":"failed","data":{}""", """"status":"other"""",
            listed(change(id = 0)), listed(change(), change()), listed(change(path = "")),
            listed(change(path = "a\\nb")), listed(change(kind = "renamed")), listed(change(added = -1)),
            listed(change(removed = -1)), listed(change().replace("false", "0")), listed("1"),
            listed(change().replace(""","binary":false""", "")), listed(*Array(201) { change(it + 1) }),
            listed().replace(""""skipped":false""", """"skipped":0"""), listed().replace("Scratch", "a/b")
        )) assertNull(tail.take(200), list(tail))

        assertNotNull(read(part("a\\tb\\n", next = 8)))
        for (tail in listOf(
            """"status":"ok"""", """"status":"gone","data":{}""", part("\\r"), part("\\u001b"),
            part("a", path = ""), part("a", next = 0), part("a").replace(""""next":null,""", ""),
            part("a").replace(""""truncated":false""", """"truncated":1"""),
            part("x".repeat(GitChangeRequest.MAX_REPLY_BYTES))
        )) assertNull(tail.take(200), read(tail))
        // The next part must come after the one that was asked for.
        assertNull(read(part("a", next = 5), position = 5))
    }

    private class Screen(val activity: MainActivity, val menu: DevMenu, val queue: DevQueue) {
        var returns = 0
    }

    private val dialog get() = ShadowAlertDialog.getLatestAlertDialog()
    private fun title() = shadowOf(dialog).title.toString()
    private fun message() = shadowOf(dialog).message.toString()
    private fun items() = shadowOf(dialog).items?.map(CharSequence::toString)
    private fun idle(millis: Long = 0) = shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(millis))

    private fun press(button: Int) {
        dialog.getButton(button).performClick()
        idle()
    }

    private fun withScreen(test: Screen.() -> Unit) {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val menu = DevMenu(Button(controller.get()), emptyList())
            val queue = DevQueue()
            menu.attach(queue)
            Screen(controller.get(), menu, queue).test()
        }
    }

    private fun Screen.open() {
        GitChangesScreen(menu, "Scratch") { returns++ }.show()
        idle()
    }

    /** Answers the queued request and returns what was sent. */
    private fun Screen.answer(tail: String, type: String = "git_changes"): String {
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
    private fun texts(): List<String> {
        val list = (content().getChildAt(1) as AgentDiffView).getChildAt(0) as ListView
        return (0 until list.adapter.count).map { (list.adapter.getView(it, null, list) as TextView).text.toString() }
    }

    private fun pick(index: Int) {
        dialog.listView.performItemClick(null, index, index.toLong())
        idle()
    }

    @Test fun listsTheFilesAndShowsADiffInParts() = withScreen {
        open()
        assertEquals("Changes · Scratch", title())
        assertEquals("Looking for changes…", message())
        answer(listed(change(4, staged = true), change(5), change(6, "logo.png", kind = "added", binary = true)))
        assertEquals(listOf("a.cs\nStaged · Modified · +3 −1", "a.cs\nNot staged · Modified · +3 −1",
            "logo.png\nNot staged · Added · binary file"), items())

        pick(1)
        assertEquals("a.cs\nNot staged · Modified · +3 −1\nLoading…", status())
        assertTrue(answer(part("@@ -1 +1 @@\\n-ol", next = 14), "git_change").contains(""""change":"5:0""""))
        assertTrue(answer(part("d\\n+new"), "git_change").contains(""""change":"5:14""""))
        assertEquals(listOf("@@ -1 +1 @@", "-old", "+new"), texts())
        assertEquals("src/a.cs\nNot staged · Modified · +3 −1", status())
        idle(60_000)
        assertNull(queue.take())

        // Back loads the list again, and Back once more leaves it.
        press(AlertDialog.BUTTON_NEGATIVE)
        answer(listed(change(7)))
        press(AlertDialog.BUTTON_NEUTRAL)
        answer(listed(change(8), skipped = true))
        assertEquals("Changes · Scratch · not all shown", title())
        assertEquals(0, returns)
        press(AlertDialog.BUTTON_NEGATIVE)
        assertEquals(1, returns)
    }

    @Test fun explainsWhatCannotBeShown() = withScreen {
        open()
        answer(listed())
        assertTrue(message(), "Untracked files" in message())
        for (problem in GitProblem.entries.minus(GitProblem.GONE)) {
            open()
            answer(""""status":"${problem.wire}"""")
            assertEquals(activity.getString(problem.message), message())
        }
        for ((reply, note) in listOf(
            part("+a", truncated = true) to "The PC cut this diff, so only its start is shown.",
            part("") to "No lines to show.",
            """"status":"gone"""" to "This list is out of date. Go back to load it again."
        )) {
            open()
            answer(listed(change()))
            pick(0)
            answer(reply, "git_change")
            assertEquals(note, status().substringAfterLast('\n'))
        }
        open()
        answer(""""status":"blocked"""")
        assertTrue(message().contains("permission of this tool"))
    }

    @Test fun aLostConnectionClosesTheScreenWithoutOpeningAnother() = withScreen {
        open()
        val lost = dialog
        menu.detach()
        idle(5_000)
        assertFalse(lost.isShowing)
        assertEquals(0, returns)
    }

    @Test fun theGitStatusOffersTheChangesOnlyWhenThereAreSome() = withScreen {
        val picker = ProjectPicker(Button(activity))
        val requests = ProjectRequests()
        picker.attach(requests)
        val opened = mutableListOf<String>()
        picker.onViewChanges = { opened.add(it) }
        fun status(staged: Int, modified: Int, untracked: Int) {
            picker.showGitStatus()
            assertEquals(ProjectCommand.GitStatus, requests.take())
            picker.receiveGit(GitStatusReply(GitStatusCode.OK,
                GitSummary("Scratch", "main", false, staged, modified, untracked, 0)))
        }
        status(0, 0, 2)
        assertTrue(dialog.getButton(AlertDialog.BUTTON_NEGATIVE).text.isNullOrEmpty())
        status(0, 1, 0)
        assertEquals("View changes", dialog.getButton(AlertDialog.BUTTON_NEGATIVE).text.toString())
        press(AlertDialog.BUTTON_NEGATIVE)
        assertEquals(listOf("Scratch"), opened)
        status(1, 0, 0)
        assertEquals("View changes", dialog.getButton(AlertDialog.BUTTON_NEGATIVE).text.toString())
    }
}
