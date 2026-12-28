package io.github.mattcarneiiro.shieldbreaker

import java.util.UUID
import org.junit.Assert.*
import org.junit.Test

class GitStatusRequestTest {
    private val id = UUID.fromString("abbbf18d-c313-4c48-95d2-0964ba9a8392")
    private val request = GitStatusRequest(id)
    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()

    @Test fun readsOnlyTheBoundedSummaryForTheMatchingRequest() {
        val ack = fixture("git_status_ack")
        assertEquals(fixture("git_status").filterNot(Char::isWhitespace), request.encode().decodeToString())
        assertEquals(GitStatusReply(GitStatusCode.OK, GitSummary("ShieldBreaker", "feature/example", false, 1, 2, 3, 0)),
            request.decode(ack.toByteArray()))
        assertNull(GitStatusRequest().decode(ack.toByteArray()))
        assertNull(request.decode(ack.replace("{", "{\"path\":\"C:/private\",").toByteArray()))
        assertNull(request.decode(ack.replace("\"staged\": 1", "\"staged\": 1e0").toByteArray()))
        assertNull(request.decode(ack.replace("\"modified\": 2", "\"modified\": -2").toByteArray()))
        assertNull(request.decode(ack.replace("\"staged\": 1,", "").toByteArray()))
        assertNull(request.decode(ack.replace("\"status\": \"ok\"", "\"status\": \"failed\"").toByteArray()))
        val detached = ack.replace("\"feature/example\"", "null")
        assertEquals(GitSummary("ShieldBreaker", null, false, 1, 2, 3, 0),
            request.decode(detached.toByteArray())?.summary)
        assertNull(request.decode(detached.replace("false", "true").toByteArray()))
    }

    @Test fun failureRepliesContainNoProjectContent() {
        for (status in GitStatusCode.entries.filter { it != GitStatusCode.OK }) {
            val json = """{"version":1,"type":"git_status_ack","requestId":"$id","status":"${status.wire}"}"""
            assertEquals(GitStatusReply(status), request.decode(json.toByteArray()))
        }
    }
}
