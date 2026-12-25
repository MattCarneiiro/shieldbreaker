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
    private val ack = fixture("execute_ack")

    @Test
    fun sharedExamplesMatchOnlyOneRequestAndAction() {
        assertEquals(fixture("execute").filterNot(Char::isWhitespace), request.encode().decodeToString())
        for (status in ActionStatus.entries) {
            assertEquals(status, request.decode(ack.replace("executed", status.wireName).toByteArray())?.status)
        }
        assertNull(ProbeRequest(action = RemoteAction.INCREMENT).decode(ack.toByteArray()))
        assertNull(ProbeRequest(id, action = RemoteAction.RESET).decode(ack.toByteArray()))
        assertNull(ProbeRequest(id, stateFor = Transport.USB).decode(ack.toByteArray()))
        assertThrows(IllegalArgumentException::class.java) {
            ProbeRequest(heartbeat = true, action = RemoteAction.RESET)
        }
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
