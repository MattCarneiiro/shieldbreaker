package io.github.mattcarneiiro.shieldbreaker

import com.google.gson.Strictness
import com.google.gson.stream.JsonReader
import com.google.gson.stream.JsonToken
import java.io.IOException
import java.io.StringReader
import java.nio.ByteBuffer
import java.util.UUID

internal data class ProbeReply(val deviceNumber: Int? = null)

/** The ordinary hello request never carries an installation identifier. */
internal class ProbeRequest(
    private val id: UUID = UUID.randomUUID(),
    private val installationId: UUID? = null,
    private val heartbeat: Boolean = false
) {
    init { require(!heartbeat || installationId == null) }

    private val type = when {
        heartbeat -> "heartbeat"
        installationId != null -> "identify"
        else -> "hello"
    }

    fun encode(): ByteArray = if (installationId == null) {
        """{"version":1,"type":"$type","requestId":"$id"}""".toByteArray()
    } else {
        """{"version":1,"type":"identify","requestId":"$id","installationId":"$installationId"}""".toByteArray()
    }

    fun decode(bytes: ByteArray): ProbeReply? {
        if (bytes.size !in 1..MAX_BYTES) return null
        val expected = type + "_ack"
        var number: Int? = null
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
                val fieldCount = if (installationId == null) 3 else 4
                if (seen.size != fieldCount || reader.peek() != JsonToken.END_DOCUMENT) return null
                ProbeReply(number)
            }
        } catch (_: IOException) {
            null // Invalid UTF-8, malformed JSON or incomplete input.
        } catch (_: NumberFormatException) {
            null // Invalid Unicode escape.
        }
    }

    companion object {
        const val MAX_BYTES = 1024
    }
}
