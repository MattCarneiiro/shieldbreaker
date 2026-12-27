package io.github.mattcarneiiro.shieldbreaker

import java.util.UUID
import org.junit.Assert.*
import org.junit.Test

class ProjectRequestTest {
    private val id = UUID.fromString("abbbf18d-c313-4c48-95d2-0964ba9a8392")
    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()

    @Test fun selectionUsesOnlyTheNameAndAcknowledgementMatchesTheRequest() {
        val request = ProjectRequest(ProjectCommand.Select("ShieldBreaker"), id)
        val ack = fixture("projects_ack")
        assertEquals(fixture("projects").filterNot(Char::isWhitespace), request.encode().decodeToString())
        assertEquals(ProjectReply(listOf("ShieldBreaker", "Notes"), "ShieldBreaker", ProjectStatus.SELECTED),
            request.decode(ack.toByteArray()))
        assertNull(ProjectRequest(ProjectCommand.Select("Notes"), id).decode(ack.toByteArray()))
        assertNull(ProjectRequest(ProjectCommand.Select("ShieldBreaker")).decode(ack.toByteArray()))
        assertNull(ProjectRequest(ProjectCommand.ListAvailable, id).decode(ack.toByteArray()))
        assertTrue(ProjectRequest(ProjectCommand.Clear, id).encode().decodeToString().endsWith("\"project\":null}"))
        assertFalse(ProjectRequest(ProjectCommand.ListAvailable, id).encode().decodeToString().contains("\"project\""))
    }

    @Test fun rejectsPathsDuplicatesAndInconsistentSelection() {
        val request = ProjectRequest(ProjectCommand.Select("ShieldBreaker"), id)
        val ack = fixture("projects_ack")
        for (bad in listOf(
            ack.replace("Notes", "C:/private"),
            ack.replace("Notes", "ShieldBreaker"),
            ack.replace("Notes", "Not  registered"),
            ack.replace("{", "{\"path\":\"secret\","),
            ack.replace("{", "{\"selected\":null,"),
            ack.replace("\"selected\": \"ShieldBreaker\"", "\"selected\": \"Missing\""),
            ack.replace("\"status\": \"selected\"", "\"status\": \"unavailable\"")
        )) assertNull(request.decode(bad.toByteArray()))
    }
}
