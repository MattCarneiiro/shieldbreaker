package io.github.mattcarneiiro.shieldbreaker

import java.net.ProtocolException
import java.util.UUID
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Test

class HostStateSyncTest {
    private val id = UUID.fromString("38c89ce2-377d-42b7-9366-a343c359c061")
    private val request = ProbeRequest(id, stateFor = Transport.USB)
    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()
    private val ack = fixture("state_ack")

    @Test
    fun sharedExamplesMatchOnlyTheirOwnRequestAndTransport() {
        assertEquals(fixture("state").filterNot(Char::isWhitespace), request.encode().decodeToString())
        assertEquals(HostSnapshot(Transport.USB, 42), request.decode(ack.toByteArray())?.snapshot)
        val wifi = ProbeRequest(id, stateFor = Transport.WIFI)
        assertNull(wifi.decode(ack.toByteArray()))
        assertEquals(HostSnapshot(Transport.WIFI, 42),
            wifi.decode(ack.replace("usb", "wifi").toByteArray())?.snapshot)
        assertNull(ProbeRequest(id, heartbeat = true).decode(ack.toByteArray()))
        assertNull(ProbeRequest(stateFor = Transport.USB).decode(ack.toByteArray()))
        assertNull(request.decode(fixture("heartbeat_ack").toByteArray()))
    }

    @Test
    fun malformedOrUnexpectedStateCannotReachTheDisplay() {
        for (value in listOf("-1", "-0", "1.0", "1e1", "\"1\"", "922337203686", "null", "false")) {
            assertNull(request.decode(ack.replace("42", value).toByteArray()))
        }
        for (invalid in listOf(
            ack.replace("{", "{\"transport\":\"usb\","),
            ack.replace("{", "{\"action\":\"host.exit\","),
            ack.replace("\"transport\": \"usb\",", ""),
            ack.replace("state_ack", "state"),
            ack.replace("uptimeSeconds", "deviceNumber"),
            ack.replace("version\": 1", "version\": 2")
        )) assertNull(request.decode(invalid.toByteArray()))
    }

    @Test
    fun grantsAreReadOnlyWhenRequestedAndIgnoreUnknownActions() {
        val asking = ProbeRequest(id, stateFor = Transport.USB, includeActions = true)
        val grants = fixture("state_actions_ack")
        assertEquals(fixture("state_actions").filterNot(Char::isWhitespace), asking.encode().decodeToString())
        fun read(text: String) = asking.decode(text.toByteArray())?.snapshot?.allowed
        assertEquals(setOf(RemoteAction.INCREMENT, RemoteAction.RUN_MACRO_1), read(grants))
        assertEquals(emptySet<RemoteAction>(), read(grants.replace(Regex("\\[[^]]*]"), "[]")))
        assertEquals(setOf(RemoteAction.RUN_MACRO_1), read(grants.replace("counter.increment", "future.action")))
        assertNull(request.decode(grants.toByteArray()))
        assertNull(asking.decode(ack.toByteArray()))
        for (list in listOf("null", "\"counter.increment\"", "[1]", "[null]", "[\"\"]", "[\"Counter.reset\"]",
            "[\"counter.reset\",\"counter.reset\"]", "[\"macro.slot1\",\"counter.reset\"]", "[[\"counter.reset\"]]"))
            assertNull(list, asking.decode(grants.replace(Regex("\\[[^]]*]"), list).toByteArray()))
        assertThrows(IllegalArgumentException::class.java) { ProbeRequest(id, includeActions = true) }
    }

    @Test
    fun snapshotsUseFreshIdsAndCannotMoveBackwardsWithinOneSocket() {
        val sync = HostStateSync(Transport.USB)
        var lastRequest = ""
        fun sample(seconds: Long) = sync.refresh {
            val encoded = it.encode().decodeToString()
            assertNotEquals(lastRequest, encoded)
            lastRequest = encoded
            ProbeReply(snapshot = HostSnapshot(Transport.USB, seconds))
        }
        assertEquals(42L, sample(42).uptimeSeconds)
        assertEquals(42L, sample(42).uptimeSeconds)
        assertEquals(47L, sample(47).uptimeSeconds)
        assertThrows(ProtocolException::class.java) { sample(1) }
        assertThrows(ProtocolException::class.java) { sync.refresh { null } }
        assertThrows(ProtocolException::class.java) { sync.refresh { ProbeReply() } }
        val fresh = HostStateSync(Transport.USB)
        assertEquals(0L, fresh.refresh { ProbeReply(snapshot = HostSnapshot(Transport.USB, 0)) }.uptimeSeconds)
    }

    @Test
    fun profileStateRequiresOptInAndAnExplicitNullableLabel() {
        val profileId = UUID.fromString("abbbf18d-c313-4c48-95d2-0964ba9a8392")
        val withProfile = ProbeRequest(profileId, stateFor = Transport.USB, includeActions = true, includeProfile = true)
        val legacy = ProbeRequest(profileId, stateFor = Transport.USB, includeActions = true)
        val reply = fixture("state_profile_ack")
        assertEquals(fixture("state_profile").filterNot(Char::isWhitespace), withProfile.encode().decodeToString())
        assertEquals(HostSnapshot(Transport.USB, 42, emptySet(), "Escrita"), withProfile.decode(reply.toByteArray())?.snapshot)
        assertEquals(HostSnapshot(Transport.USB, 42, emptySet()),
            withProfile.decode(reply.replace("\"Escrita\"", "null").toByteArray())?.snapshot)
        assertNull(legacy.decode(reply.toByteArray()))
        assertNull(withProfile.decode(reply.replace("\"profile\"", "\"process\"").toByteArray()))
        assertNull(withProfile.decode(reply.replace("\"Escrita\"", "\"C:/users/private\"").toByteArray()))
        assertNull(withProfile.decode(reply.replace("\"Escrita\"", "\"Escrita \"").toByteArray()))
        assertNull(withProfile.decode(reply.replace("\"Escrita\"", "25").toByteArray()))
    }
}
