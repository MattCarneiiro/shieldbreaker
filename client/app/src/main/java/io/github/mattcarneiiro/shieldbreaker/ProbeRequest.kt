package io.github.mattcarneiiro.shieldbreaker

import com.google.gson.Strictness
import com.google.gson.stream.JsonReader
import com.google.gson.stream.JsonToken
import java.io.IOException
import java.io.StringReader
import java.nio.ByteBuffer
import java.util.UUID

internal data class ProbeReply(val deviceNumber: Int? = null, val snapshot: HostSnapshot? = null,
                               val feedback: ActionFeedback? = null)

/** The ordinary hello request never carries an installation identifier. */
internal class ProbeRequest(
    private val id: UUID = UUID.randomUUID(),
    private val installationId: UUID? = null,
    private val heartbeat: Boolean = false,
    private val stateFor: Transport? = null,
    val action: RemoteAction? = null
) {
    init {
        require(!heartbeat || installationId == null)
        require(stateFor == null || (!heartbeat && installationId == null))
        require(action == null || (!heartbeat && installationId == null && stateFor == null))
    }

    private val type = when {
        action != null -> "execute"
        stateFor != null -> "state"
        heartbeat -> "heartbeat"
        installationId != null -> "identify"
        else -> "hello"
    }

    fun encode(): ByteArray = if (action != null) {
        val feedback = if (action.reportsCounter) "counter" else "shortcut"
        """{"version":1,"type":"execute","requestId":"$id","actionId":"${action.id}","feedback":"$feedback"}""".toByteArray()
    } else if (installationId == null) {
        """{"version":1,"type":"$type","requestId":"$id"}""".toByteArray()
    } else {
        """{"version":1,"type":"identify","requestId":"$id","installationId":"$installationId"}""".toByteArray()
    }

    fun decode(bytes: ByteArray): ProbeReply? {
        if (bytes.size !in 1..MAX_BYTES) return null
        val expected = type + "_ack"
        var number: Int? = null
        var uptime: Long? = null
        var status: ActionStatus? = null
        var counter: Long? = null
        return try {
            val text = Charsets.UTF_8.newDecoder().decode(ByteBuffer.wrap(bytes)).toString()
            if (text.startsWith('\uFEFF')) return null
            JsonReader(StringReader(text)).use { reader ->
                reader.strictness = Strictness.STRICT
                if (reader.peek() != JsonToken.BEGIN_OBJECT) return null
                reader.beginObject()
                val seen = mutableSetOf<String>()
                while (reader.hasNext()) {
                    val key = reader.nextName()
                    if (!seen.add(key)) return null
                    val valid = when (key) {
                        "version" -> reader.peek() == JsonToken.NUMBER && reader.nextString() == "1"
                        "type" -> reader.peek() == JsonToken.STRING && reader.nextString() == expected
                        "requestId" -> reader.peek() == JsonToken.STRING && reader.nextString() == id.toString()
                        "actionId" -> action != null && reader.peek() == JsonToken.STRING && reader.nextString() == action.id
                        "status" -> {
                            if (action == null || reader.peek() != JsonToken.STRING) return null
                            val value = reader.nextString()
                            status = ActionStatus.entries.firstOrNull { it.wireName == value } ?: return null
                            true
                        }
                        "counterValue" -> {
                            if (action?.reportsCounter != true || reader.peek() != JsonToken.NUMBER) return null
                            val token = reader.nextString()
                            val value = token.toLongOrNull() ?: return null
                            if (value.toString() != token || value < 0L) return null
                            if ((action == RemoteAction.RESET) != (value == 0L)) return null
                            counter = value
                            true
                        }
                        "transport" -> stateFor != null && reader.peek() == JsonToken.STRING &&
                            reader.nextString() == stateFor.wireName
                        "uptimeSeconds" -> {
                            if (stateFor == null || reader.peek() != JsonToken.NUMBER) return null
                            val token = reader.nextString()
                            val seconds = token.toLongOrNull() ?: return null
                            if (seconds !in 0..MAX_UPTIME || seconds.toString() != token) return null
                            uptime = seconds
                            true
                        }
                        "deviceNumber" -> {
                            if (installationId == null || reader.peek() != JsonToken.NUMBER) return null
                            number = reader.nextString().toIntOrNull()
                            number in 1..64
                        }
                        else -> false
                    }
                    if (!valid) return null
                }
                reader.endObject()
                val fieldCount = when {
                    action?.reportsCounter == true && status == ActionStatus.EXECUTED -> 6
                    stateFor != null || action != null -> 5
                    installationId != null -> 4
                    else -> 3
                }
                if (seen.size != fieldCount || reader.peek() != JsonToken.END_DOCUMENT) return null
                val feedback = if (action == null) null else {
                    val outcome = status ?: return null
                    if (action.reportsCounter && outcome == ActionStatus.FAILED) return null
                    if ((action.reportsCounter && outcome == ActionStatus.EXECUTED) != (counter != null)) return null
                    ActionFeedback(outcome, counter)
                }
                ProbeReply(number, stateFor?.let { HostSnapshot(it, uptime ?: return null) }, feedback)
            }
        } catch (_: IOException) {
            null // Invalid UTF-8, malformed JSON or incomplete input.
        } catch (_: NumberFormatException) {
            null // Invalid Unicode escape.
        }
    }

    companion object {
        const val MAX_BYTES = 1024
        private const val MAX_UPTIME = 922337203685L // TimeSpan.MaxValue in whole seconds.
    }
}
