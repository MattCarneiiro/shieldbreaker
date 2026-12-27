package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.os.Looper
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
class DockerListRequestTest {
    private val id = UUID.fromString("4c1f0c2a-6b1e-4f0e-9a7d-2f1b6a9c3d10")
    private val request = DockerListRequest(id)
    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()
    private val ack get() = fixture("docker_list_ack")
    private val web = DockerContainer("3f2a9c1b7d4e", "web", "nginx:alpine", ContainerState.RUNNING)
    private val database = DockerContainer("a1b2c3d4e5f6", "database", "postgres:17", ContainerState.EXITED)

    private fun decode(json: String) = request.decode(json.toByteArray())

    @Test fun readsTheContractList() {
        assertEquals(fixture("docker_list").filterNot(Char::isWhitespace), request.encode().decodeToString())
        assertEquals(DevOutcome.Reply(DockerList(DockerListStatus.OK, listOf(web, database))), decode(ack))
        assertEquals(4096, request.maxReplyBytes)
        assertNull(DockerListRequest().decode(ack.toByteArray()))
        for (state in ContainerState.entries) assertNotNull(decode(ack.replace("\"exited\"", "\"${state.wire}\"")))
    }

    @Test fun readsFailuresWithoutData() {
        for (status in listOf(DockerListStatus.UNAVAILABLE, DockerListStatus.FAILED)) {
            val json = """{"version":1,"type":"docker_list_ack","requestId":"$id","status":"${status.wire}"}"""
            assertEquals(DevOutcome.Reply(DockerList(status)), decode(json))
            assertNull(decode(json.replace("}", ""","data":{"containers":[],"truncated":false}}""")))
        }
        assertNull(decode("""{"version":1,"type":"docker_list_ack","requestId":"$id","status":"ok"}"""))
        assertNull(decode("""{"version":1,"type":"docker_list_ack","requestId":"$id","status":"requested"}"""))
    }

    @Test fun rejectsRepliesOutsideTheContract() {
        for ((from, to) in listOf(
            "3f2a9c1b7d4e" to "3F2A9C1B7D4E", "3f2a9c1b7d4e" to "3f2a9c1b7d4", "3f2a9c1b7d4e" to "a1b2c3d4e5f6",
            "\"web\"" to "\"\"", "\"web\"" to "\"/web\"", "\"web\"" to "\"a\\nb\"", "\"web\"" to "\"${"w".repeat(65)}\"",
            "\"web\"" to "7", "nginx:alpine" to "i".repeat(97), "nginx:alpine" to "a\\u009f",
            "\"running\"" to "\"Running\"", "\"running\"" to "null",
            "\"state\": \"running\"" to "\"state\": \"running\", \"ports\": []",
            "\"image\": \"nginx:alpine\", " to "", "\"truncated\": false" to "\"truncated\": 0",
            "\"truncated\": false" to "\"truncated\": false, \"more\": 1", "\"containers\": [" to "\"containers\": [null,"
        )) {
            assertTrue(from, from in ack)
            assertNull(to, decode(ack.replaceFirst(from, to)))
        }
        fun list(count: Int) = """{"version":1,"type":"docker_list_ack","requestId":"$id","status":"ok","data":{"containers":[""" +
            (1..count).joinToString(",") {
                """{"id":"${it.toString().padStart(12, '0')}","name":"c","image":"i","state":"dead"}"""
            } + """],"truncated":true}}"""
        assertNotNull(decode(list(24)))
        assertNull(decode(list(25)))
    }

    @Test fun menuShowsTheListRefreshesAndReportsProblems() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val button = controller.get().findViewById<Button>(R.id.dev_menu)
            val menu = DevMenu(button, DevMenu.TOOLS)
            val queue = DevQueue()
            menu.attach(queue)
            button.performClick()
            val tools = shadowOf(latest())
            tools.clickOnItem(tools.items.indexOfFirst { it.toString() == "Docker containers" })
            idle()

            answer(queue, """"status":"ok","data":{"containers":[
                {"id":"3f2a9c1b7d4e","name":"web","image":"nginx:alpine","state":"running"},
                {"id":"a1b2c3d4e5f6","name":"database","image":"postgres:17","state":"exited"}],"truncated":false}""")
            assertEquals(listOf("web\nnginx:alpine · Running", "database\npostgres:17 · Stopped"), rows())
            assertEquals("Docker containers", title())

            refresh()
            answer(queue, """"status":"ok","data":{"containers":[],"truncated":false}""")
            assertEquals("Docker has no containers on the PC.", message())

            refresh()
            answer(queue, """"status":"ok","data":{"containers":[
                {"id":"3f2a9c1b7d4e","name":"web","image":"nginx:alpine","state":"paused"}],"truncated":true}""")
            assertEquals("Docker containers (partial list)", title())
            assertEquals(listOf("web\nnginx:alpine · Paused"), rows())

            refresh()
            answer(queue, """"status":"docker_unavailable"""")
            assertEquals("Docker is not running on the Windows Host.", message())

            refresh()
            answer(queue, """"status":"failed"""")
            assertEquals("Could not list containers on the Windows Host.", message())

            val last = latest()
            menu.detach()
            assertFalse(last.isShowing)
        }
    }

    private fun idle() = shadowOf(Looper.getMainLooper()).idle()
    private fun latest() = ShadowAlertDialog.getLatestAlertDialog()
    private fun message() = latest().findViewById<TextView>(android.R.id.message).text.toString()
    private fun title() = shadowOf(latest()).title.toString()
    private fun rows() = shadowOf(latest()).items.map { it.toString() }

    private fun refresh() {
        latest().getButton(AlertDialog.BUTTON_NEUTRAL).performClick()
        idle()
    }

    /** Takes the queued request and delivers a reply that matches its request ID. */
    private fun answer(queue: DevQueue, tail: String) {
        val call = requireNotNull(queue.take())
        val sent = call.encode().decodeToString()
        assertTrue(sent.contains("\"type\":\"docker_list\""))
        val requestId = Regex("\"requestId\":\"([^\"]+)\"").find(sent)!!.groupValues[1]
        val json = """{"version":1,"type":"docker_list_ack","requestId":"$requestId",$tail}"""
        requireNotNull(call.decode(json.toByteArray()))()
        idle()
    }
}
