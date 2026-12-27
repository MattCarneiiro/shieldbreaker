package io.github.mattcarneiiro.shieldbreaker

import com.google.gson.Strictness
import com.google.gson.stream.JsonReader
import com.google.gson.stream.JsonToken
import java.io.IOException
import java.io.StringReader
import java.nio.ByteBuffer
import java.util.UUID

internal enum class GitStatusCode(val wire: String) {
    OK("ok"), NO_PROJECT("no_project"), NOT_REPOSITORY("not_repository"),
    GIT_UNAVAILABLE("git_unavailable"), FAILED("failed")
}

internal data class GitSummary(val project: String, val branch: String?, val initial: Boolean,
                               val staged: Int, val modified: Int, val untracked: Int, val conflicts: Int)
internal data class GitStatusReply(val status: GitStatusCode, val summary: GitSummary? = null)

internal class GitStatusRequest(private val id: UUID = UUID.randomUUID()) {
    fun encode(): ByteArray = """{"version":1,"type":"git_status","requestId":"$id"}""".toByteArray()

    fun decode(bytes: ByteArray): GitStatusReply? {
        if (bytes.size !in 1..ProbeRequest.MAX_BYTES) return null
        return try {
            val text = Charsets.UTF_8.newDecoder().decode(ByteBuffer.wrap(bytes)).toString()
            if (text.startsWith('\uFEFF')) return null
            JsonReader(StringReader(text)).use { read(it) }
        } catch (_: IOException) {
            null
        } catch (_: NumberFormatException) {
            null
        }
    }

    private fun read(reader: JsonReader): GitStatusReply? {
        reader.strictness = Strictness.STRICT
        if (reader.peek() != JsonToken.BEGIN_OBJECT) return null
        val seen = mutableSetOf<String>()
        val counts = mutableMapOf<String, Int>()
        var status: GitStatusCode? = null
        var project: String? = null
        var branch: String? = null
        var initial: Boolean? = null
        reader.beginObject()
        while (reader.hasNext()) {
            val key = reader.nextName()
            if (!seen.add(key)) return null
            when (key) {
                "version" -> if (reader.peek() != JsonToken.NUMBER || reader.nextString() != "1") return null
                "type" -> if (reader.string() != "git_status_ack") return null
                "requestId" -> if (reader.string() != id.toString()) return null
                "status" -> {
                    val value = reader.string() ?: return null
                    status = GitStatusCode.entries.find { it.wire == value } ?: return null
                }
                "project" -> project = reader.string()?.takeIf(::validProjectName) ?: return null
                "branch" -> if (reader.peek() == JsonToken.NULL) reader.nextNull()
                    else branch = reader.string()?.takeIf { it.length in 1..128 && it.none(Char::isISOControl) } ?: return null
                "initial" -> {
                    if (reader.peek() != JsonToken.BOOLEAN) return null
                    initial = reader.nextBoolean()
                }
                "staged", "modified", "untracked", "conflicts" -> {
                    if (reader.peek() != JsonToken.NUMBER) return null
                    val token = reader.nextString()
                    val count = token.toIntOrNull()?.takeIf { it >= 0 && it.toString() == token } ?: return null
                    counts[key] = count
                }
                else -> return null
            }
        }
        reader.endObject()
        if (reader.peek() != JsonToken.END_DOCUMENT) return null
        val result = status ?: return null
        if (result != GitStatusCode.OK) return if (seen.size == 4) GitStatusReply(result) else null
        if (seen.size != 11 || initial == true && branch == null) return null
        return GitStatusReply(result, GitSummary(project ?: return null, branch, initial ?: return null,
            counts.getValue("staged"), counts.getValue("modified"), counts.getValue("untracked"), counts.getValue("conflicts")))
    }

    private fun JsonReader.string() = if (peek() == JsonToken.STRING) nextString() else null
}
