package io.github.mattcarneiiro.shieldbreaker

import java.util.UUID
import java.util.concurrent.Semaphore
import org.junit.Assert.*
import org.junit.Test

class InputRequestTest {
    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()
    private fun sent(request: InputRequest) = request.encode().decodeToString()
    private val pointer = InputRequest.pointer(PointerAction.MOVE, 14, -6, UUID.fromString("3d6a1f58-2b9c-4e07-a4d1-7c5e90b3f862"))
    private val text = InputRequest.text("Olá, ação!", UUID.fromString("c81f4b20-6e5d-4a93-b7f8-15d0a9e2c364"))
    private val key = InputRequest.key(PcKey.COPY, UUID.fromString("70e9d3b1-a842-4f6c-9b05-e3f7146c8d2a"))

    @Test fun sendsAndReadsTheSharedExamples() {
        // The text has a space of its own.
        fun compact(json: String) = json.replace(Regex("\\s*\\n\\s*"), "").replace("\": ", "\":")
        for ((request, name, reply) in listOf(
            Triple(pointer, fixture("input_pointer"), fixture("input_pointer_ack")),
            Triple(text, fixture("input_text"), fixture("input_text_ack")),
            Triple(key, fixture("input_key"), fixture("input_key_ack")))) {
            assertEquals(compact(name), sent(request))
            assertEquals(DevOutcome.Reply(InputStatus.DONE), request.decode(reply.toByteArray()))
            for (status in InputStatus.entries)
                assertEquals(DevOutcome.Reply(status), request.decode(reply.replace("done", status.wire).toByteArray()))
            assertEquals(DevOutcome.Blocked, request.decode(reply.replace("done", "blocked").toByteArray()))
            assertNull(request.decode(reply.replace("done", "ok").toByteArray()))
            assertNull(request.decode(reply.replace("\"status\"", "\"data\": {}, \"status\"").toByteArray()))
        }
        assertNull(key.decode(fixture("input_text_ack").toByteArray()))
    }

    @Test fun aLongTextIsCutBetweenCharacters() {
        assertEquals("short", InputRequest.chunk("short"))
        assertEquals(200, InputRequest.chunk("a".repeat(500)).length)
        assertEquals("a".repeat(199), InputRequest.chunk("a".repeat(199) + "😀b"))
        assertEquals("a".repeat(198) + "😀", InputRequest.chunk("a".repeat(198) + "😀b"))
    }

    @Test fun theLongestTextFitsTheFrame() {
        for (unit in listOf("☕", "\"", "\n", "<")) {
            val size = InputRequest.text(unit.repeat(InputRequest.LONGEST_TEXT)).encode().size
            assertTrue("$unit takes $size", size <= ProbeRequest.MAX_BYTES + if (unit == "<") 600 else 0)
        }
    }

    @Test fun textFromAnywhereLosesOnlyWhatThePcCannotType() {
        assertEquals("a\nb\nc\td😀", InputRequest.clean("a\r\nb\rc\td\u0007\u001b\u0085😀"))
        assertEquals("ab", InputRequest.clean("a\uD83Db"))
        assertEquals("ab", InputRequest.clean("a\uDE00b"))
    }

    private fun InputQueue.all() = generateSequence { take() }.map { call ->
        val json = call.encode().decodeToString()
        listOf("action", "x", "y", "key", "text").mapNotNull { Regex("\"$it\":\"([^\"]*)\"").find(json)?.groupValues?.get(1) }.joinToString(" ")
    }.toList()

    @Test fun movementsThatWaitAreAddedUpAndTheOrderStays() {
        val wake = Semaphore(0)
        val queue = InputQueue(wake)
        queue.move(3, 4)
        queue.move(-1, 6)
        assertTrue(queue.press(PointerAction.DOWN))
        queue.move(5, 0)
        assertTrue(queue.press(PointerAction.UP))
        queue.scroll(10)
        queue.scroll(-30)
        queue.key(PcKey.ENTER)
        queue.text("a")
        assertEquals(9, wake.availablePermits())
        assertEquals(listOf("move 2 10", "down 0 0", "move 5 0", "up 0 0", "scroll 0 -20", "enter", "a"), queue.all())
        assertTrue(queue.isEmpty)
        repeat(3) { queue.move(4000, -4000) }
        assertEquals(listOf("move 4096 -4096"), queue.all())
    }

    @Test fun aFullQueueRefusesKeysButNeverLettingGo() {
        val queue = InputQueue()
        while (queue.key(PcKey.TAB)) Unit
        assertFalse(queue.press(PointerAction.CLICK))
        assertTrue(queue.press(PointerAction.UP))
        assertEquals("up 0 0", queue.all().last())
        queue.key(PcKey.TAB)
        queue.clear()
        assertTrue(queue.isEmpty)
    }
}
