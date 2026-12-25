package io.github.mattcarneiiro.shieldbreaker

import java.io.EOFException
import java.net.ProtocolException
import java.util.UUID
import org.junit.Assert.*
import org.junit.Test

class RemoteActionsTest {
    private val id = UUID.fromString("abbbf18d-c313-4c48-95d2-0964ba9a8392")
    private val request = ProbeRequest(id, action = RemoteAction.INCREMENT)
    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()
    private val ack = fixture("execute_feedback_ack")

    @Test
    fun sharedExamplesMatchOnlyOneRequestAndAction() {
        assertEquals(fixture("execute_feedback").filterNot(Char::isWhitespace), request.encode().decodeToString())
        assertEquals(ActionFeedback(ActionStatus.EXECUTED, 2), request.decode(ack.toByteArray())?.feedback)
        for (status in ActionStatus.entries.filter { it != ActionStatus.EXECUTED }) {
            val denied = fixture("execute_ack").replace("executed", status.wireName)
            assertEquals(ActionFeedback(status), request.decode(denied.toByteArray())?.feedback)
            assertNull(request.decode(ack.replace("executed", status.wireName).toByteArray()))
        }
        assertNull(ProbeRequest(action = RemoteAction.INCREMENT).decode(ack.toByteArray()))
        assertNull(ProbeRequest(id, action = RemoteAction.RESET).decode(ack.toByteArray()))
        assertNull(ProbeRequest(id, stateFor = Transport.USB).decode(ack.toByteArray()))
        assertThrows(IllegalArgumentException::class.java) {
            ProbeRequest(heartbeat = true, action = RemoteAction.RESET)
        }
    }

    @Test
    fun valueMustMatchTheActionAndUseUnsignedIntegerSpelling() {
        val reset = ProbeRequest(id, action = RemoteAction.RESET)
        val clear = ack.replace("counter.increment", "counter.reset")
        assertNull(reset.decode(clear.toByteArray()))
        assertEquals(0L, reset.decode(clear.replace(": 2", ": 0").toByteArray())?.feedback?.counterValue)
        assertNull(request.decode(fixture("execute_ack").toByteArray()))
        assertEquals(Long.MAX_VALUE, request.decode(ack.replace(": 2", ": ${Long.MAX_VALUE}").toByteArray())?.feedback?.counterValue)
        for (value in listOf("0", "-1", "1.0", "1e2", "9223372036854775808", "\"1\"", "null", "false")) {
            assertNull(request.decode(ack.replace(": 2", ": $value").toByteArray()))
        }
        assertNull(request.decode(ack.replace("{", "{\"counterValue\":2,").toByteArray()))
    }

    @Test
    fun invalidResultsNeverSignalSuccess() {
        for (invalid in listOf(
            ack.replace("executed", "ok"), ack.replace("execute_ack", "execute"),
            ack.replace("{", "{\"status\":\"executed\","),
            ack.replace("{", "{\"output\":\"extra\","),
            ack.replace("\"status\"", "\"other\""),
            ack.replace("counter.increment", "host.exit"),
            fixture("execute")
        )) assertNull(request.decode(invalid.toByteArray()))
    }

    @Test
    fun oneOutstandingRequestAndNoReplayAfterLoss() {
        val actions = RemoteActions()
        assertTrue(actions.submit(RemoteAction.INCREMENT))
        assertFalse(actions.submit(RemoteAction.RESET))
        assertThrows(EOFException::class.java) {
            actions.processNext(0) {
                assertFalse(actions.submit(RemoteAction.INCREMENT))
                throw EOFException()
            }
        }
        actions.close()
        assertFalse(actions.submit(RemoteAction.RESET))
        val next = RemoteActions()
        assertNull(next.processNext(0) { error("Unexpected replay") })
        assertTrue(next.submit(RemoteAction.RESET))
        assertThrows(ProtocolException::class.java) { next.processNext(0) { ProbeReply() } }
        next.close()
    }

    @Test
    fun queuedWorkIsDiscardedOnClose() {
        val actions = RemoteActions()
        assertTrue(actions.submit(RemoteAction.INCREMENT))
        actions.close()
        assertNull(actions.processNext(0) { error("Unexpected send") })
    }
}
