package io.github.mattcarneiiro.shieldbreaker

import java.util.UUID
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35])
class ScreenRequestsTest {
    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()

    /** The request as it goes out: the example without the spaces between its parts. */
    private fun compact(name: String) = fixture(name).replace(Regex("\\s*\\n\\s*"), "").replace("\": ", "\":")

    private fun value(json: String, name: String) = Regex("\"$name\"\\s*:\\s*\"([^\"]*)\"").find(json)!!.groupValues[1]

    private val id = UUID.fromString("5f0c2d7e-8b41-4c96-a3d5-1e7b9f2c6a84")

    private fun get(status: String, data: String? = null) = ScreenRequest("", id).decode(
        ("""{"version":1,"type":"screen_get_ack","requestId":"$id","status":"$status"""" +
            data?.let { ""","data":$it""" }.orEmpty() + "}").toByteArray())

    private fun data(pieces: String, version: String = "9c1e4b7a2f60d583") =
        """{"screen":"$version","pages":[{"name":"Code","pieces":[$pieces]}]}"""

    @Test fun sendsAndReadsTheSharedExamples() {
        val request = fixture("screen_get")
        assertEquals(compact("screen_get"),
            ScreenRequest(value(request, "known"), UUID.fromString(value(request, "requestId"))).encode().decodeToString())
        val ack = fixture("screen_get_ack")
        val reply = ScreenRequest("", UUID.fromString(value(ack, "requestId"))).decode(ack.toByteArray())
        assertEquals(DevOutcome.Reply(ScreenReply.Changed(ScreenLayout("9c1e4b7a2f60d583", listOf(ScreenPage("Code", listOf(
            ScreenPiece("program:3ab91c5de7f20468", "Visual Studio Code"), ScreenPiece("tool:changes"),
            ScreenPiece("action:pc.sleep", blocked = true))))))), reply)

        val open = fixture("screen_open")
        assertEquals(compact("screen_open"), ScreenOpenRequest(
            value(open.substringAfter("requestId"), "id"),
            UUID.fromString(value(open, "requestId"))).encode().decodeToString())
        val opened = fixture("screen_open_ack")
        assertEquals(DevOutcome.Reply(ScreenOpenStatus.OPENED),
            ScreenOpenRequest("3ab91c5de7f20468", UUID.fromString(value(opened, "requestId"))).decode(opened.toByteArray()))
    }

    @Test fun readsTheOtherAnswers() {
        assertEquals(DevOutcome.Reply(ScreenReply.Same), get("same"))
        assertEquals(DevOutcome.Reply(ScreenReply.Changed(ScreenLayout("9c1e4b7a2f60d583"))),
            get("ok", """{"screen":"9c1e4b7a2f60d583","pages":[]}"""))
        for (status in ScreenOpenStatus.entries) assertEquals(DevOutcome.Reply(status), ScreenOpenRequest("3ab91c5de7f20468", id)
            .decode("""{"version":1,"type":"screen_open_ack","requestId":"$id","status":"${status.wire}"}""".toByteArray()))
        assertEquals(DevOutcome.Blocked, ScreenOpenRequest("3ab91c5de7f20468", id)
            .decode("""{"version":1,"type":"screen_open_ack","requestId":"$id","status":"blocked"}""".toByteArray()))
    }

    @Test fun readsOnlyWhatTheContractAllows() {
        val piece = """{"id":"tool:changes"}"""
        assertNotNull(get("ok", data(piece)))
        for (bad in listOf("""{"id":"tool:"}""", """{"id":"program:123"}""", """{"id":"else:x"}""", """{"id":7}""",
            """{}""", """{"id":"tool:changes","name":""}""", """{"id":"tool:changes","name":"a\nb"}""",
            """{"id":"tool:changes","name":"${"a".repeat(65)}"}""", """{"id":"tool:changes","blocked":false}""",
            """{"id":"tool:changes","path":"x"}""")) assertNull(bad, get("ok", data(bad)))
        assertNull(get("ok", data(List(25) { piece }.joinToString(","))))
        assertNull(get("ok", data(piece, version = "XYZ")))
        assertNull(get("ok", """{"screen":"9c1e4b7a2f60d583","pages":[${List(9) { """{"name":"P$it","pieces":[]}""" }.joinToString(",")}]}"""))
        assertNull(get("ok", """{"screen":"9c1e4b7a2f60d583","pages":[{"name":"${"a".repeat(33)}","pieces":[]}]}"""))
        assertNull(get("ok"))
        assertNull(get("same", data(piece)))
        assertNull(get("done"))
        for (what in listOf("", "3AB91C5DE7F20468", "../x")) assertThrows(IllegalArgumentException::class.java) {
            ScreenOpenRequest(what)
        }
    }

    @Test fun theLargestScreenFitsTheReply() {
        val pages = List(8) { page -> ScreenPage("Page $page", List(24) { ScreenPiece("action:media.playpause") }) }
        val layout = ScreenLayout("9c1e4b7a2f60d583", pages)
        assertEquals(DevOutcome.Reply(ScreenReply.Changed(layout)), get("ok", layout.json().toString()))
    }

    @Test fun theTabletKeepsTheLastScreenAndReadsABadFileAsNone() {
        val directory = RuntimeEnvironment.getApplication().noBackupFilesDir
        val store = ScreenStore(directory)
        assertEquals(ScreenLayout(), store.load())
        val layout = ScreenLayout("9c1e4b7a2f60d583", listOf(ScreenPage("Início", listOf(
            ScreenPiece("program:3ab91c5de7f20468", "Editor \"de\" texto"), ScreenPiece("live:pc", blocked = true)))))
        store.save(layout)
        assertEquals(layout, ScreenStore(directory).load())
        for (content in listOf("", "{", "null", """{"screen":"x","pages":[]}""", "a".repeat(20_000))) {
            directory.resolve(ScreenStore.NAME).writeText(content)
            assertEquals(ScreenLayout(), store.load())
        }
        store.save(layout)
        store.clear()
        assertEquals(ScreenLayout(), store.load())
    }

    @Test fun knowsTheIdsOfTheHostAndNoOthers() {
        assertEquals(PieceKind.Action(RemoteAction.PC_SLEEP), ScreenPieces.of("action:pc.sleep"))
        assertEquals(PieceKind.Program("3ab91c5de7f20468"), ScreenPieces.of("program:3ab91c5de7f20468"))
        for (tool in ScreenTool.entries) assertEquals(PieceKind.Tool(tool), ScreenPieces.of(tool.id))
        for (piece in LivePiece.entries) assertEquals(PieceKind.Live(piece), ScreenPieces.of(piece.id))
        for (unknown in listOf("action:counter.increment", "action:counter.reset", "action:x.y", "tool:new", "live:new",
            "program:short", "pc.sleep", "")) assertNull(unknown, ScreenPieces.of(unknown))
    }
}
