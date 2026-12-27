package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.os.Looper
import android.view.View
import android.widget.Button
import android.widget.TextView
import java.util.UUID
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
class DockerControlRequestTest {
    private val id = UUID.fromString("9e4b7a21-3c5d-4f8a-b1e6-7d0c2a9f4b53")
    private val request = DockerControlRequest("3f2a9c1b7d4e", ContainerOperation.STOP, id)
    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()

    @Test fun sendsTheContractAndReadsEveryStatus() {
        val ack = fixture("docker_control_ack")
        assertEquals(fixture("docker_control").filterNot(Char::isWhitespace), request.encode().decodeToString())
        assertEquals(DevOutcome.Reply(DockerControlStatus.REQUESTED), request.decode(ack.toByteArray()))
        for (status in DockerControlStatus.entries) {
            assertEquals(DevOutcome.Reply(status), request.decode(ack.replace("requested", status.wire).toByteArray()))
        }
        assertEquals(DevOutcome.Blocked, request.decode(ack.replace("requested", "blocked").toByteArray()))
    }

    @Test fun rejectsRepliesAndIdsOutsideTheContract() {
        val ack = fixture("docker_control_ack")
        for ((from, to) in listOf(
            "\"requested\"" to "\"ok\"", "\"requested\"" to "\"done\"", "\"requested\"" to "1",
            "\"requested\"" to "\"requested\", \"data\": {}", "\"requested\"" to "\"requested\", \"container\": \"web\"",
            "docker_control_ack" to "docker_list_ack"
        )) assertNull(to, request.decode(ack.replace(from, to).toByteArray()))
        assertNull(DockerControlRequest("3f2a9c1b7d4e", ContainerOperation.STOP).decode(ack.toByteArray()))
        for (container in listOf("web", "3F2A9C1B7D4E", "3f2a9c1b7d4", "../../images")) {
            assertThrows(IllegalArgumentException::class.java) { DockerControlRequest(container, ContainerOperation.STOP) }
        }
    }

    @Test fun offersOnlyTheActionsForEachState() {
        val expected = mapOf(
            ContainerState.CREATED to listOf(ContainerOperation.START),
            ContainerState.EXITED to listOf(ContainerOperation.START),
            ContainerState.RUNNING to listOf(ContainerOperation.STOP, ContainerOperation.RESTART))
        for (state in ContainerState.entries) assertEquals(state.wire, expected[state].orEmpty(), state.operations)
    }

    @Test fun everyActionIsConfirmedByNameAndSentOnce() = withMenu { menu, queue ->
        openList(menu, queue)
        clickRow(0)
        assertEquals("web", title())
        assertEquals("Image: nginx:alpine\nState: Running\nID: 3f2a9c1b7d4e", message())
        assertEquals(listOf("Stop", "Restart", "Back"), buttons())

        press(AlertDialog.BUTTON_POSITIVE)
        assertEquals("Stop the container web on the PC?", message())
        assertNull("Nothing is sent before the confirmation", queue.take())
        press(AlertDialog.BUTTON_NEGATIVE)
        assertEquals(listOf("Stop", "Restart", "Back"), buttons())
        assertNull(queue.take())

        press(AlertDialog.BUTTON_NEUTRAL)
        assertEquals("Restart the container web on the PC?", message())
        press(AlertDialog.BUTTON_POSITIVE)
        val sent = answer(queue, "docker_control", """"status":"requested"""")
        assertTrue(sent, sent.endsWith(""","container":"3f2a9c1b7d4e","operation":"restart"}"""))
        assertEquals("Restart requested for web. The PC runs it in the background. Tap Refresh to see the state.",
            message())
        assertNull("The tablet never retries", queue.take())

        press(AlertDialog.BUTTON_NEUTRAL)
        answer(queue, "docker_list", LIST)
        assertEquals("Docker containers", title())
    }

    @Test fun stoppedAndPausedContainersAndBackNeedNoNewRequest() = withMenu { menu, queue ->
        openList(menu, queue)
        clickRow(1)
        assertEquals(listOf("Start", "Back"), buttons())
        press(AlertDialog.BUTTON_POSITIVE)
        assertEquals("Start the container database on the PC?", message())
        press(AlertDialog.BUTTON_NEGATIVE)
        press(AlertDialog.BUTTON_NEGATIVE)
        assertEquals("Docker containers", title())
        assertNull(queue.take())

        clickRow(2)
        assertEquals("Image: redis:7\nState: Paused\nID: 0123456789ab\n\nNo actions are available in this state.",
            message())
        assertEquals(listOf("Back"), buttons())
    }

    @Test fun refusalsAreExplainedAndADisconnectDropsTheReply() = withMenu { menu, queue ->
        openList(menu, queue)
        for ((status, text) in listOf(
            "not_found" to "This container is no longer in the list. Tap Refresh.",
            "not_applicable" to "The container changed state, so this action no longer applies. Tap Refresh.",
            "busy" to "Another operation on this container is still running.",
            "docker_unavailable" to "Docker is not running on the Windows Host.",
            "failed" to "The Windows Host could not request this action.",
            "blocked" to "Blocked on the PC. Run dev.list in the Host console to see the grant that this tool needs."
        )) {
            stopWeb()
            answer(queue, "docker_control", """"status":"$status"""")
            assertEquals(text, message())
            assertNull(queue.take())
            if (status == "blocked") break
            press(AlertDialog.BUTTON_NEUTRAL)
            answer(queue, "docker_list", LIST)
        }

        openList(menu, queue)
        stopWeb()
        val call = requireNotNull(queue.take())
        val late = requireNotNull(call.decode(reply(call, "docker_control", """"status":"requested"""")))
        val confirmation = latest()
        menu.detach()
        late()
        idle()
        assertSame(confirmation, latest())
        assertFalse(latest().isShowing)
    }

    private fun withMenu(test: (DevMenu, DevQueue) -> Unit) {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val menu = DevMenu(controller.get().findViewById<Button>(R.id.dev_menu), DevMenu.TOOLS)
            val queue = DevQueue()
            menu.attach(queue)
            test(menu, queue)
        }
    }

    private fun openList(menu: DevMenu, queue: DevQueue) {
        DockerTool.open(menu)
        answer(queue, "docker_list", LIST)
    }

    private fun stopWeb() {
        clickRow(0)
        press(AlertDialog.BUTTON_POSITIVE)
        press(AlertDialog.BUTTON_POSITIVE)
    }

    private fun idle() = shadowOf(Looper.getMainLooper()).idle()
    private fun latest() = ShadowAlertDialog.getLatestAlertDialog()
    private fun title() = shadowOf(latest()).title.toString()
    private fun message() = latest().findViewById<TextView>(android.R.id.message).text.toString()

    private fun buttons() = listOf(AlertDialog.BUTTON_POSITIVE, AlertDialog.BUTTON_NEUTRAL, AlertDialog.BUTTON_NEGATIVE)
        .map { latest().getButton(it) }.filter { it.visibility == View.VISIBLE }.map { it.text.toString() }

    private fun clickRow(index: Int) {
        shadowOf(latest()).clickOnItem(index)
        idle()
    }

    private fun press(which: Int) {
        latest().getButton(which).performClick()
        idle()
    }

    private fun reply(call: DevCall<*>, type: String, tail: String): ByteArray {
        val sent = call.encode().decodeToString()
        assertTrue(sent, sent.contains("\"type\":\"$type\""))
        val requestId = Regex("\"requestId\":\"([^\"]+)\"").find(sent)!!.groupValues[1]
        return """{"version":1,"type":"${type}_ack","requestId":"$requestId",$tail}""".toByteArray()
    }

    /** Takes the queued request, delivers a matching reply and returns what was sent. */
    private fun answer(queue: DevQueue, type: String, tail: String): String {
        val call = requireNotNull(queue.take())
        requireNotNull(call.decode(reply(call, type, tail)))()
        idle()
        return call.encode().decodeToString()
    }

    private companion object {
        const val LIST = """"status":"ok","data":{"containers":[
            {"id":"3f2a9c1b7d4e","name":"web","image":"nginx:alpine","state":"running"},
            {"id":"a1b2c3d4e5f6","name":"database","image":"postgres:17","state":"exited"},
            {"id":"0123456789ab","name":"cache","image":"redis:7","state":"paused"}],"truncated":false}"""
    }
}
