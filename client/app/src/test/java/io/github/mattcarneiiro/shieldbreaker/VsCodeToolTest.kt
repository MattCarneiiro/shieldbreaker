package io.github.mattcarneiiro.shieldbreaker

import android.os.Looper
import android.widget.Button
import android.widget.TextView
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowAlertDialog
import org.robolectric.shadows.ShadowToast
import java.util.UUID

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35])
class VsCodeToolTest {
    private val id = UUID.fromString("6f1c2d8a-4b7e-4c39-9a05-2e8d7b4f1c63")
    private val request = VsCodeRequest(id)
    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()
    private fun decode(json: String) = request.decode(json.toByteArray())
    private fun ack(tail: String) = """{"version":1,"type":"vscode_open_ack","requestId":"$id",$tail}"""

    @Test fun sendsNoArgumentAndReadsTheSharedFixtures() {
        assertEquals(fixture("vscode_open").filterNot(Char::isWhitespace), request.encode().decodeToString())
        assertEquals(DevOutcome.Reply(VsCodeReply(VsCodeStatus.OPENED, "ShieldBreaker")), decode(fixture("vscode_open_ack")))
        assertNull(VsCodeRequest().decode(fixture("vscode_open_ack").toByteArray()))
        for (status in VsCodeStatus.entries.filter { it != VsCodeStatus.OPENED })
            assertEquals(DevOutcome.Reply(VsCodeReply(status)), decode(ack(""""status":"${status.wire}"""")))
        assertEquals(DevOutcome.Blocked, decode(ack(""""status":"blocked"""")))
    }

    @Test fun rejectsRepliesOutsideTheContract() {
        for (tail in listOf(
            """"status":"opened"""", """"status":"opened","data":{}""", """"status":"opened","data":null""",
            """"status":"opened","data":{"project":1}""", """"status":"opened","data":{"project":""}""",
            """"status":"opened","data":{"project":"C:\\private"}""",
            """"status":"opened","data":{"project":"${"x".repeat(33)}"}""",
            """"status":"opened","data":{"project":"Notes","path":"private"}""",
            """"status":"opened","data":{"project":"Notes","project":"Notes"}""",
            """"status":"opened","project":"Notes"""", """"status":"ok","data":{"project":"Notes"}""",
            """"status":"failed","data":{"project":"Notes"}""", """"status":"no_project","data":{}""",
            """"status":"blocked","data":{"project":"Notes"}""", """"status":1"""
        )) assertNull(tail, decode(ack(tail)))
        assertNull(decode("not json"))
        assertNull(decode(fixture("vscode_open")))
        assertNull(decode(fixture("vscode_open_ack").replace("vscode_open_ack", "git_status_ack")))
    }

    @Test fun theMenuOffersTheToolAndShowsEveryResult() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            assertTrue(VsCodeTool in DevMenu.TOOLS)
            val button = activity.findViewById<Button>(R.id.dev_menu)
            val menu = DevMenu(button, listOf(VsCodeTool))
            val queue = DevQueue()
            menu.attach(queue)

            button.performClick()
            val entries = ShadowAlertDialog.getLatestAlertDialog()
            assertEquals("Open in VS Code", entries.listView.adapter.getItem(0).toString())
            shadowOf(entries).clickOnItem(0)
            shadowOf(Looper.getMainLooper()).idle()
            val sent = queue.take()!!
            assertTrue(sent.encode().decodeToString().contains("\"type\":\"vscode_open\""))

            VsCodeTool.show(menu, VsCodeReply(VsCodeStatus.OPENED, "Notes"))
            assertEquals("VS Code is opening Notes on the PC.", ShadowToast.getTextOfLatestToast())

            for ((status, message) in listOf(
                VsCodeStatus.NO_PROJECT to "Choose a project under Projects first.",
                VsCodeStatus.UNAVAILABLE to "VS Code was not found on the PC.",
                VsCodeStatus.FAILED to "Windows could not start VS Code."
            )) {
                VsCodeTool.show(menu, VsCodeReply(status))
                val shown = ShadowAlertDialog.getLatestAlertDialog()
                assertTrue(shown.isShowing)
                assertEquals(message, shown.findViewById<TextView>(android.R.id.message).text.toString())
            }
            val last = ShadowAlertDialog.getLatestAlertDialog()
            menu.detach()
            assertFalse(last.isShowing)
        }
    }
}
