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

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35])
class TaskToolTest {
    private val queue = DevQueue()
    private val dialog get() = ShadowAlertDialog.getLatestAlertDialog()
    private val title get() = shadowOf(dialog).title.toString()
    private val message get() = shadowOf(dialog).message.toString()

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

    private fun list(last: String = "null", tasks: String = """[{"name":"Lint","kind":"task"},{"name":"Pack","kind":"task"}]""") =
        """{"project":"Scratch","tasks":$tasks,"last":$last}"""

    private fun last(state: String, exit: String, seconds: Int, name: String = "Pack", kind: String = "task") =
        """{"name":"$name","kind":"$kind","state":"$state","exitCode":$exit,"seconds":$seconds}"""

    private fun withMenu(block: (DevMenu, TaskTool) -> Unit) {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val tool = TaskTool(TaskKind.TASK)
            val menu = DevMenu(controller.get().findViewById<Button>(R.id.dev_menu), listOf(tool))
            menu.attach(queue)
            block(menu, tool)
        }
    }

    @Test fun theMenuOffersTheTool() {
        assertTrue(DevMenu.TOOLS.any { it.label == R.string.task_menu })
    }

    @Test fun listsConfirmsRunsAndRefreshesTheStatus() = withMenu { menu, tool ->
        tool.open(menu)
        assertTrue(answer("ok", list()).contains("\"type\":\"tasks_list\""))
        assertEquals("Tasks · Scratch", title)
        pick(1)
        assertEquals("Run “Pack” in Scratch on the PC?", message)
        assertNull(queue.take())
        click(AlertDialog.BUTTON_POSITIVE)
        assertTrue(answer("started").contains("\"task\":\"Pack\""))
        answer("ok", list(last("running", "null", 2)))
        assertEquals("Pack · Scratch", title)
        assertTrue(message.startsWith("Running for 2 s."))
        assertTrue("run task.output" in message)
        click(AlertDialog.BUTTON_NEUTRAL)
        answer("ok", list(last("failed", "3", 75)))
        assertTrue(message.startsWith("Failed after 1 min 15 s. Exit code 3."))
        click(AlertDialog.BUTTON_POSITIVE)
        assertNull(queue.take())
        assertTrue(menu.ready)
    }

    @Test fun theStatusOpensTheOutput() = withMenu { menu, tool ->
        tool.open(menu)
        answer("ok", list(last("failed", "3", 4)))
        click(AlertDialog.BUTTON_NEUTRAL)
        click(AlertDialog.BUTTON_NEGATIVE)
        assertTrue(answer("no_run").contains("\"type\":\"logs_read\""))
        assertEquals("Run output", title)
    }

    @Test fun showsTheLastResultOfThisKind() = withMenu { menu, tool ->
        for ((state, exit, expected) in listOf(
            Triple("succeeded", "0", "Succeeded after 4 s. Exit code 0."),
            Triple("timed_out", "null", "Timed out after 4 s."),
            Triple("stopped", "null", "Stopped on the PC after 4 s."))) {
            tool.open(menu)
            answer("ok", list(last(state, exit, 4)))
            click(AlertDialog.BUTTON_NEUTRAL)
            assertTrue(message, message.startsWith(expected))
            dialog.dismiss()
        }
    }

    private fun checkPassedAndFailed(menu: DevMenu, kind: TaskKind, name: String, menuLabel: Int, listTitle: String) {
        assertTrue(DevMenu.TOOLS.any { it.label == menuLabel })
        val tool = TaskTool(kind)
        val tasks = """[{"name":"Lint","kind":"task"},{"name":"$name","kind":"${kind.wire}"}]"""
        tool.open(menu)
        answer("ok", list(last("succeeded", "0", 4, name, kind.wire), tasks))
        assertEquals(listTitle, title)
        click(AlertDialog.BUTTON_NEUTRAL)
        assertTrue(message, message.startsWith("Passed after 4 s. Exit code 0."))
        dialog.dismiss()

        tool.open(menu)
        answer("ok", list(tasks = tasks))
        pick(0)
        assertEquals("Run “$name” in Scratch on the PC?", message)
        click(AlertDialog.BUTTON_POSITIVE)
        assertTrue(answer("started").contains("\"type\":\"${kind.runType}\""))
        answer("ok", list(last("failed", "1", 61, name, kind.wire), tasks))
        assertTrue(message, message.startsWith("Failed after 1 min 1 s. Exit code 1."))
        dialog.dismiss()

        // The latest run of another kind is not offered here.
        tool.open(menu)
        answer("ok", list(last("succeeded", "0", 1, "Lint"), tasks))
        assertFalse(dialog.getButton(AlertDialog.BUTTON_NEUTRAL).isShown)
    }

    @Test fun testsAreListedAloneAndReportedAsPassedOrFailed() = withMenu { menu, _ ->
        checkPassedAndFailed(menu, TaskKind.TEST, "Unit", R.string.test_menu, "Tests · Scratch")
    }

    @Test fun buildsAreListedAloneAndReportedAsPassedOrFailed() = withMenu { menu, _ ->
        checkPassedAndFailed(menu, TaskKind.BUILD, "Release", R.string.build_menu, "Builds · Scratch")
    }

    @Test fun cancellingTheConfirmationRunsNothing() = withMenu { menu, tool ->
        tool.open(menu)
        answer("ok", list())
        pick(0)
        click(AlertDialog.BUTTON_NEGATIVE)
        assertNull(queue.take())
        assertTrue(menu.ready)
    }

    @Test fun explainsRefusalsWithoutRetrying() = withMenu { menu, tool ->
        for ((status, text) in listOf("busy" to R.string.task_busy, "failed" to R.string.task_not_started,
            "not_found" to R.string.task_not_found, "no_project" to R.string.task_no_project,
            "blocked" to R.string.dev_blocked)) {
            tool.open(menu)
            answer("ok", list())
            pick(0)
            click(AlertDialog.BUTTON_POSITIVE)
            answer(status)
            assertEquals(menu.context.getString(text), message)
            assertNull(queue.take())
            dialog.dismiss()
        }
    }

    @Test fun explainsAMissingProjectAnEmptyListAndAResultThatIsGone() = withMenu { menu, tool ->
        tool.open(menu)
        answer("no_project")
        assertEquals(menu.context.getString(R.string.task_no_project), message)

        tool.open(menu)
        answer("ok", list(tasks = "[]"))
        assertEquals(menu.context.getString(R.string.task_empty), message)

        tool.open(menu)
        answer("ok", list())
        pick(0)
        click(AlertDialog.BUTTON_POSITIVE)
        answer("started")
        answer("ok", list(last("succeeded", "0", 1, name = "Other")))
        assertEquals(menu.context.getString(R.string.task_gone), message)
    }

    @Test fun disconnectingClosesTheDialogs() = withMenu { menu, tool ->
        tool.open(menu)
        answer("ok", list())
        val open = dialog
        menu.detach()
        assertFalse(open.isShowing)
    }
}
