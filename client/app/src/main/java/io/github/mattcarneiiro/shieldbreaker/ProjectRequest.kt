package io.github.mattcarneiiro.shieldbreaker

import com.google.gson.JsonNull
import com.google.gson.JsonObject
import com.google.gson.Strictness
import com.google.gson.stream.JsonReader
import com.google.gson.stream.JsonToken
import java.io.IOException
import java.io.StringReader
import java.nio.ByteBuffer
import java.util.UUID
import java.util.concurrent.atomic.AtomicReference

internal sealed interface ProjectCommand {
    data object ListAvailable : ProjectCommand
    data object Clear : ProjectCommand
    data object GitStatus : ProjectCommand
    data class Select(val name: String) : ProjectCommand
}

internal enum class ProjectStatus(val wireName: String) {
    LISTED("listed"), SELECTED("selected"), CLEARED("cleared"), UNAVAILABLE("unavailable")
}

internal data class ProjectReply(val names: List<String>, val selected: String?, val status: ProjectStatus)

internal fun validProjectName(name: String) = name.length in 1..32 && name.first().isLetterOrDigit() &&
    !name.endsWith(' ') && "  " !in name && name.all { it.isLetterOrDigit() || it in " .-_" }

/** One queue per socket. Closing a connection discards its queued project request. */
internal class ProjectRequests {
    private val queued = AtomicReference<ProjectCommand?>()
    fun submit(command: ProjectCommand) = queued.compareAndSet(null, command)
    fun take(): ProjectCommand? = queued.getAndSet(null)
}

internal class ProjectRequest(private val command: ProjectCommand, private val id: UUID = UUID.randomUUID()) {
    init { require(command != ProjectCommand.GitStatus) }

    fun encode(): ByteArray = JsonObject().apply {
        addProperty("version", 1)
        addProperty("type", "projects")
        addProperty("requestId", id.toString())
        when (command) {
            ProjectCommand.ListAvailable -> Unit
            ProjectCommand.Clear -> add("project", JsonNull.INSTANCE)
            is ProjectCommand.Select -> addProperty("project", command.name)
            ProjectCommand.GitStatus -> error("Git status uses a separate request")
        }
    }.toString().toByteArray()

    fun decode(bytes: ByteArray): ProjectReply? {
        if (bytes.size !in 1..ProbeRequest.MAX_BYTES) return null
        return try {
            val text = Charsets.UTF_8.newDecoder().decode(ByteBuffer.wrap(bytes)).toString()
            if (text.startsWith('\uFEFF')) return null
            JsonReader(StringReader(text)).use { reader -> read(reader) }
        } catch (_: IOException) {
            null
        } catch (_: NumberFormatException) {
            null
        }
    }

    private fun read(reader: JsonReader): ProjectReply? {
        reader.strictness = Strictness.STRICT
        if (reader.peek() != JsonToken.BEGIN_OBJECT) return null
        val seen = mutableSetOf<String>()
        var names: List<String>? = null
        var selected: String? = null
        var status: ProjectStatus? = null
        reader.beginObject()
        while (reader.hasNext()) {
            val key = reader.nextName()
            if (!seen.add(key)) return null
            when (key) {
                "version" -> if (reader.peek() != JsonToken.NUMBER || reader.nextString() != "1") return null
                "type" -> if (reader.stringOrNull() != "projects_ack") return null
                "requestId" -> if (reader.stringOrNull() != id.toString()) return null
                "projects" -> names = readNames(reader) ?: return null
                "selected" -> if (reader.peek() == JsonToken.NULL) reader.nextNull()
                    else selected = reader.stringOrNull() ?: return null
                "status" -> {
                    val wire = reader.stringOrNull() ?: return null
                    status = ProjectStatus.entries.find { it.wireName == wire } ?: return null
                }
                else -> return null
            }
        }
        reader.endObject()
        if (seen.size != 6 || reader.peek() != JsonToken.END_DOCUMENT) return null
        val available = names ?: return null
        if (selected != null && selected !in available) return null
        val result = status ?: return null
        val matches = when (command) {
            ProjectCommand.ListAvailable -> result == ProjectStatus.LISTED
            ProjectCommand.Clear -> result == ProjectStatus.CLEARED && selected == null
            is ProjectCommand.Select -> when (result) {
                ProjectStatus.SELECTED -> command.name == selected
                ProjectStatus.UNAVAILABLE -> command.name !in available
                else -> false
            }
            ProjectCommand.GitStatus -> false
        }
        return if (matches) ProjectReply(available, selected, result) else null
    }

    private fun readNames(reader: JsonReader): List<String>? {
        if (reader.peek() != JsonToken.BEGIN_ARRAY) return null
        val names = mutableListOf<String>()
        reader.beginArray()
        while (reader.hasNext()) {
            val name = reader.stringOrNull() ?: return null
            if (!validProjectName(name) || names.size == 8 || name in names) return null
            names.add(name)
        }
        reader.endArray()
        return names
    }

    private fun JsonReader.stringOrNull() = if (peek() == JsonToken.STRING) nextString() else null
}
